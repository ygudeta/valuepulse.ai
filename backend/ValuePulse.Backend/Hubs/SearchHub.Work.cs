using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.Search;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.API.Hubs
{
    public partial class SearchHub
    {
        /// <summary>
        /// Work mode: plan the deliverable, research it everywhere it needs (several web searches in parallel, the data
        /// product's deep research, enterprise search, the person's apps), then write it as a deck or report that the
        /// chat previews and the person downloads or saves to WorkIQ.
        /// </summary>
        /// <summary>
        /// A Work run in progress or just finished, by chat session. Runs take minutes; when the connection drops (a
        /// reconnect gets a new connection id) or the page reloads, the page asks <see cref="WorkStatus"/> to re-attach:
        /// it joins the run's progress group again and gets the answer once it is there.
        /// </summary>
        private sealed class WorkJob
        {
            public long CompanyId { get; init; }
            public long UserId { get; init; }
            public DateTime Started { get; init; } = DateTime.UtcNow;
            public string? Progress { get; set; }
            public Conversation? Answer { get; set; }
            public string? ThreadId { get; set; }
            public DateTime? Finished { get; set; }
        }
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, WorkJob> WorkJobs = new();
        private static string WorkGroup(string? session) => "work:" + session;

        /// <summary>
        /// Re-attach to this person's Work run for a chat session: null when there is none (never started here, or
        /// over 30 minutes old), else whether it is still running, its latest progress, and its answer once done.
        /// </summary>
        public async Task<object?> WorkStatus(string sessionId)
        {
            foreach (var old in WorkJobs.Where(x => (x.Value.Finished ?? x.Value.Started.AddMinutes(25)) < DateTime.UtcNow.AddMinutes(-30)).Select(x => x.Key).ToList())
                WorkJobs.TryRemove(old, out _);
            if (string.IsNullOrEmpty(sessionId) || !WorkJobs.TryGetValue(sessionId, out var job)
                || job.CompanyId != _currentUser.CompanyId || job.UserId != _currentUser.UserId)
                return null;
            if (job.Finished == null) await Groups.AddToGroupAsync(Context.ConnectionId, WorkGroup(sessionId));
            return new
            {
                running = job.Finished == null,
                progress = job.Progress,
                threadId = job.ThreadId,
                answer = job.Answer,
            };
        }

        /// <summary>The chat's earlier ontology-traced answers (for this product when known): question, reading, headline, facts.</summary>
        private async Task<string?> TracedAnswersAsync(string? threadId, long? productId)
        {
            if (string.IsNullOrEmpty(threadId)) return null;
            try
            {
                var thread = await _arangoGraphService.GetVertexByKeyAsync<ThreadVertex>("Threads", threadId);
                if (thread?.Conversations == null || thread.CompanyId != _currentUser.CompanyId) return null;
                var sb = new StringBuilder();
                foreach (var inv in thread.Conversations.Where(c => c.Type == "response").SelectMany(c => c.Chunks ?? new()).OfType<FormatInvestigationDto>()
                    .Where(i => productId == null || i.ProductId == productId.ToString()).TakeLast(4))
                {
                    var d = inv.Data;
                    if (d == null || string.IsNullOrWhiteSpace(d.Headline)) continue;
                    sb.AppendLine($"Q: {d.Question}");
                    if (!string.IsNullOrWhiteSpace(d.Reading)) sb.AppendLine($"Read as: {d.Reading}");
                    sb.AppendLine($"A: {d.Headline}");
                    foreach (var h in d.Highlights ?? new()) sb.AppendLine("- " + h);
                    // the counted figures per entity, with their limits, so the file uses the same numbers and nouns as the chat
                    foreach (var st in d.Steps ?? new())
                    {
                        if (st.Count is not long n) continue;
                        sb.AppendLine($"Counted: {(st.Caveat != null ? "up to " : "")}{n:N0} {st.EntityName}{(st.Filters?.Count > 0 ? $" ({string.Join("; ", st.Filters)})" : "")}"
                                      + (st.Coverage != null ? $" [{st.Coverage}]" : ""));
                        foreach (var b in st.Breakdowns ?? new())
                            sb.AppendLine($"  by {b.Attribute}: {string.Join(", ", (b.Values ?? new()).Take(12).Select(v => $"{v.Value} = {v.Count:N0}"))}");
                    }
                    sb.AppendLine();
                }
                return sb.Length > 6000 ? sb.ToString()[..6000] : sb.ToString();
            }
            catch { return null; /* a hint only */ }
        }

        private async Task<Conversation> ExecuteWorkAsync(HubSearchRequest request)
        {
            var job = new WorkJob { CompanyId = _currentUser.CompanyId, UserId = _currentUser.UserId };
            if (!string.IsNullOrEmpty(request.SessionId)) WorkJobs[request.SessionId] = job;
            try { await Groups.AddToGroupAsync(Context.ConnectionId, WorkGroup(request.SessionId)); } catch { /* progress only */ }
            Conversation? answer = null;
            try
            {
                answer = await RunWorkAsync(request, job);
                return answer;
            }
            finally
            {
                job.Answer = answer ?? CreateErrorResponse("The work stopped before it finished. Try again in a moment.");
                job.ThreadId = PulseSupervisor.SessionFor(request.SessionId).ThreadId ?? request.ThreadId;
                job.Finished = DateTime.UtcNow;
            }
        }

        private async Task<Conversation> RunWorkAsync(HubSearchRequest request, WorkJob job)
        {
            // not the connection's token: a network blip (SignalR reconnects with a new connection) used to cancel a
            // minutes-long document silently. The work finishes and is kept in the thread; it has its own deadline.
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            var ct = deadline.Token;
            var started = DateTime.UtcNow;
            var session = PulseSupervisor.SessionFor(request.SessionId);
            if (!string.IsNullOrEmpty(request.ThreadId) && session.ThreadId == null) session.ThreadId = request.ThreadId;
            await LoadThreadTurnsAsync(session);

            using var scope = _scopes.CreateScope();
            var work = scope.ServiceProvider.GetRequiredService<WorkAgent>();
            // the panel beside the chat shows the work as it happens: plan, research (questions, sources, tables), write, build
            var guess = WorkAgent.FormatOf(request.Query, request.Work == "auto" ? null : request.Work);
            var progress = new WorkProgress { Session = request.SessionId, Phase = "plan", Kind = guess?.Kind, Format = guess?.Format };
            var gate = new SemaphoreSlim(1, 1);
            async Task Progress(Action<WorkProgress>? change = null)
            {
                await gate.WaitAsync();
                try
                {
                    change?.Invoke(progress);
                    progress.Seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds);
                    // to the run's group, not the caller: a page that reconnected (new connection id) re-joins it via WorkStatus
                    job.Progress = System.Text.Json.JsonSerializer.Serialize(progress, WorkAgent.Json);
                    await Clients.Group(WorkGroup(request.SessionId)).SendAsync("ReceiveWorkProgress", job.Progress);
                }
                catch { /* progress is a courtesy; the work goes on */ }
                finally { gate.Release(); }
            }
            await Progress();
            // the data product's own steps (queries, checks) show under its line in the panel
            _onStep = m => progress.Questions.Any(q => q.Data && !q.Done)
                ? Progress(p => { var q = p.Questions.First(x => x.Data); q.Step = m.Length > 140 ? m[..140] + "…" : m; })
                : Task.CompletedTask;
            await SendReasoningStep("Planning the storyline and the research...");
            var apps = await _connectorAgent.ConnectedAsync(null, ct);
            var planTask = work.PlanAsync(request.Query, request.Work == "auto" ? null : request.Work, session.Turns.Select(t => t.Question).ToList(), ct);
            // only products the person may ask PulseIQ about are offered (a file never carries data they can't read)
            using var accessScope = _scopes.CreateScope();
            var access = accessScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
            var asker = Context.User!;
            var routeTask = _supervisor.PlanAsync(request.Query, session, ct, apps.Select(a => a.Account != null ? $"{a.Name} ({a.Account})" : a.Name).ToList(),
                canUse: id => access.HasProductPermissionAsync(id, "productAIChat", asker, ct));
            // (Work mode doesn't route to DecisionIQ yet: its research branches are product / enterprise / web / apps)
            await Task.WhenAll(planTask, routeTask);
            var plan = planTask.Result;
            var route = routeTask.Result;
            // a data product the person named with @ (Ask WorkIQ): that one is researched, whatever the router guessed
            if (request.Source?.From == "product" && long.TryParse(request.Source.Entity, out var mentioned))
            {
                var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
                var name = await db.Products.Where(x => x.Id == mentioned && x.CompanyId == _currentUser.CompanyId).Select(x => x.Name).FirstOrDefaultAsync(ct);
                if (name != null)
                {
                    route.ProductId = mentioned;
                    route.ProductName = name;
                    if (!route.Targets.Contains(PulseSupervisor.Product)) route.Targets.Add(PulseSupervisor.Product);
                }
            }
            var deck = plan.Kind == "deck";

            var targets = route.Targets.ToHashSet();
            // @product: the document is about that product's data; the web joins only when the question asks for it
            var pinned = request.Source?.From == "product" && route.ProductId != null;
            var asksWeb = Regex.IsMatch(request.Query ?? "", @"\b(web|internet|online|news|industry|benchmarks?|competitors?|market|public sources?)\b", RegexOptions.IgnoreCase);
            if (pinned && !asksWeb) targets.Remove(PulseSupervisor.Web);
            else if (plan.NeedsWeb) targets.Add(PulseSupervisor.Web);
            var researched = targets.Select(t => t == PulseSupervisor.Web ? "the web" : PulseSupervisor.Label(t, route.ProductName)).ToList();
            await SendReasoningStep($"Researching {string.Join(", ", researched)} for {(deck ? "a deck" : plan.Kind == "workbook" ? "an Excel workbook" : plan.Format == "pdf" ? "a PDF report" : "a report")}: {plan.Title}");
            await Progress(p =>
            {
                p.Phase = "research"; p.Kind = plan.Kind; p.Format = plan.Format; p.Title = plan.Title; p.Researched = researched;
                p.Questions = targets.Contains(PulseSupervisor.Web) ? plan.Questions.Select(q => new WorkProgressQuestion { Text = q }).ToList() : new();
                if (targets.Contains(PulseSupervisor.Product)) p.Questions.Add(new WorkProgressQuestion { Text = $"Deep research in {route.ProductName}", Data = true });
                p.Questions.Add(new WorkProgressQuestion { Text = "Company sources: 360 products, dashboards, KPIs, tables and WorkIQ documents", Company = true });
            });

            // ---- the company's own sources, always: the catalog (360 data products, dashboards, KPIs, tables) and WorkIQ documents
            var appBase = (scope.ServiceProvider.GetRequiredService<IConfiguration>()["Authentication:Bff:DefaultReturnUrl"] ?? "").TrimEnd('/');
            var companyTask = Task.Run(async () =>
            {
                using var s = _scopes.CreateScope();
                var search = s.ServiceProvider.GetRequiredService<InternalSearchService>();
                var topic = $"{plan.Title} {request.Query}";
                var hits = new List<EverythingHit>();
                var files = new List<ValuePulse.Backend.Connectors.VectorDB.UniversalSearchDocument>();
                try
                {
                    var everything = await search.SearchEverythingAsync(topic, null, _currentUser.CompanyId, _currentUser.UserId, ct);
                    hits = everything.Groups.SelectMany(g => g.Hits).Where(h => h.Kind != "file").OrderByDescending(h => h.Score).Take(10).ToList();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: catalog search failed: " + ex.Message); }
                try
                {
                    files = (await search.ExecuteInternalSearchAsync(new RouterDecision
                    {
                        SearchQuery = topic, Intent = SearchIntent.ContextualSearch,
                        FocusEntities = new() { "Document", "Spreadsheet", "Presentation", "PDF", "Wiki" },
                    }, _currentUser.CompanyId, _currentUser.UserId, passagesPerFile: 3)).Take(5).ToList();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: WorkIQ search failed: " + ex.Message); }
                await Progress(p =>
                {
                    var item = p.Questions.FirstOrDefault(x => x.Company);
                    if (item != null) { item.Done = true; item.Found = hits.Count + files.Count; }
                    foreach (var h in hits.Take(6)) p.Sources.Add(new WorkSource { N = p.Sources.Count + 1, Title = h.Name, Site = "ValuePulse", Url = appBase });
                    foreach (var f in files) p.Sources.Add(new WorkSource { N = p.Sources.Count + 1, Title = f.Name, Site = "WorkIQ", Url = appBase });
                });
                return (Hits: hits, Files: files);
            });

            // ---- research, all at once
            var web = targets.Contains(PulseSupervisor.Web)
                ? plan.Questions.Select(async q =>
                {
                    await SendReasoningStep("Searching the web: " + q);
                    using var s = _scopes.CreateScope();
                    var found = await s.ServiceProvider.GetRequiredService<ExternalSearchService>().SearchRawAsync(q);
                    await Progress(p =>
                    {
                        var item = p.Questions.FirstOrDefault(x => x.Text == q);
                        if (item != null) { item.Done = true; item.Found = found.Count(r => !string.IsNullOrWhiteSpace(r.Url)); }
                        foreach (var r in found.Where(r => !string.IsNullOrWhiteSpace(r.Url)).Take(8))
                        {
                            if (p.Sources.Any(x => x.Url == r.Url) || p.Sources.Count >= 40) continue;
                            var host = Uri.TryCreate(r.Url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "";
                            p.Sources.Add(new WorkSource { N = p.Sources.Count + 1, Url = r.Url, Title = string.IsNullOrWhiteSpace(r.Title) ? host : r.Title, Site = host.Length > 0 ? AnswerComposer.NiceSite(host) : "" });
                        }
                    });
                    return (Question: q, Results: found);
                }).ToList()
                : new();
            // the data product's analysis: its text for the writer, its query results as tables (a workbook's data tabs)
            var productTables = new List<WorkDataTable>();
            var lineage = new List<WorkLineage>();
            var productPlan = route;
            Task<string?> product = Task.Run(async () =>
                {
                    if (!(targets.Contains(PulseSupervisor.Product) && route.ProductId != null))
                    {
                        var (hits, _) = await companyTask;
                        var ph = hits.FirstOrDefault(h => h.Kind == "product" && h.Badge == "360") ?? hits.FirstOrDefault(h => h.Kind == "product");
                        if (ph == null || !long.TryParse(ph.Id, out var pid)) return null;
                        productPlan = new PulseSupervisor.Plan { Targets = new() { PulseSupervisor.Product }, ProductId = pid, ProductName = ph.Name };
                        lock (researched) researched.Add(ph.Name);
                        await Progress(p => p.Questions.Add(new WorkProgressQuestion { Text = $"Deep research in {ph.Name}", Data = true }));
                    }
                    var c = await ExecuteSourceAgent(ProductRequest(new HubSearchRequest { SessionId = request.SessionId, Query = request.Query, Research = true }, productPlan, null), persist: false);
                    productTables.AddRange(TablesOf(c?.Chunks));
                    lock (lineage)
                    {
                        if (productPlan.ProductId is long ppid) lineage.Add(new WorkLineage { Kind = "product", Id = ppid.ToString(), Name = productPlan.ProductName });
                        lineage.AddRange(LineageOf(c?.Chunks));
                    }
                    await Progress(p =>
                    {
                        var item = p.Questions.FirstOrDefault(x => x.Data);
                        if (item != null) item.Done = true;
                        p.Tables = productTables.Select(t => $"{t.Title} ({t.Rows.Count} rows)").ToList();
                    });
                    return (string?)PulseSupervisor.TextOf(c?.Chunks);
                });
            Task<string?> enterprise = Task.FromResult<string?>(null); // the company search above covers the catalog
            Task<ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer?> fromApps = targets.Contains(PulseSupervisor.Connectors) && apps.Count > 0
                ? Task.Run(async () =>
                {
                    using var s = _scopes.CreateScope();
                    var agent = s.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Connectors.ConnectorAgent>();
                    return (ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer?)await agent.AnswerAsync(request.Query, new List<string>(), apps, m => SendReasoningStep(m), ct);
                })
                : Task.FromResult<ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer?>(null);

            var webResults = await Task.WhenAll(web);
            var company = (Hits: new List<EverythingHit>(), Files: new List<ValuePulse.Backend.Connectors.VectorDB.UniversalSearchDocument>());
            try { company = await companyTask; } catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: company sources failed: " + ex.Message); }
            string? productText = null, enterpriseText = null;
            ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer? appsAnswer = null;
            try { productText = await product; }
            catch (Exception ex) when (ex is not OperationCanceledException && AgentOrchestrator.ProviderUnavailable(ex))
            {
                return await KeepAsync(request, CreateErrorResponse(AgentOrchestrator.FriendlyFailure(ex)), "work");
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: product research failed: " + ex.Message); }
            try { enterpriseText = await enterprise; } catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: enterprise search failed: " + ex.Message); }
            try { appsAnswer = await fromApps; } catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: apps failed: " + ex.Message); }

            // ---- the notes the writer works from; every page gets one number
            var sources = new List<WorkSource>();
            int Number(string url, string? title, string? site = null)
            {
                var hit = sources.FirstOrDefault(s => s.Url == url);
                if (hit != null) return hit.N;
                var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "";
                var src = new WorkSource { N = sources.Count + 1, Url = url, Title = string.IsNullOrWhiteSpace(title) ? host : title.Trim(), Site = site ?? (host.Length > 0 ? AnswerComposer.NiceSite(host) : "") };
                sources.Add(src);
                return src.N;
            }
            var notes = new StringBuilder();
            foreach (var (q, results) in webResults)
            {
                var pages = results.Where(r => !string.IsNullOrWhiteSpace(r.Url)).Take(12).ToList();
                if (pages.Count == 0 && results.All(r => string.IsNullOrWhiteSpace(r.Snippet))) continue;
                notes.AppendLine($"## Web research: {q}");
                foreach (var f in results.Where(r => string.IsNullOrWhiteSpace(r.Url))) notes.AppendLine(f.Snippet);
                notes.AppendLine("Pages read:");
                foreach (var pg in pages) notes.AppendLine($"[{Number(pg.Url, pg.Title)}] {pg.Title}{(pg.Age != null ? $" ({pg.Age})" : "")}");
                notes.AppendLine();
            }
            if (!string.IsNullOrWhiteSpace(productText))
            {
                notes.AppendLine($"## Company data: {route.ProductName} (data product analysis, authoritative for company figures)");
                notes.AppendLine(productText.Length > 15000 ? productText[..15000] : productText);
                notes.AppendLine();
            }
            if (company.Hits.Count > 0)
            {
                notes.AppendLine("## Company catalog in ValuePulse (360 data products, dashboards, KPIs, tables). Use what is relevant and cite it with its number.");
                foreach (var h in company.Hits)
                {
                    var kind = h.Kind switch { "product" => h.Badge == "360" ? "360 data product" : "data product", "dashboard" => "dashboard", "kpi" => "KPI", "table" => "table", "column" => "column", _ => h.Kind };
                    var link = appBase + (h.Route ?? h.Doc?.Route ?? (h.Kind == "product" ? $"/products/{h.Id}" : "/"));
                    var n = Number(link, $"{h.Name} ({kind})", "ValuePulse");
                    notes.AppendLine($"[{n}] {kind}: {h.Name}{(string.IsNullOrWhiteSpace(h.Subtitle) ? "" : $", {h.Subtitle}")}. {Regex.Replace(h.Snippet ?? "", "<[^>]+>", "")}");
                }
                notes.AppendLine();
            }
            if (company.Files.Count > 0)
            {
                notes.AppendLine("## WorkIQ documents (the company's own files). Use what is relevant and cite it with its number.");
                foreach (var f in company.Files)
                {
                    var text = f.AdditionalPayload != null && f.AdditionalPayload.TryGetValue("text", out var t) ? t?.ToString() ?? "" : f.Description ?? "";
                    text = Regex.Replace(text, @"\[\d+\]", "");
                    var n = Number(appBase + (f.Route ?? "/workiq"), $"{f.Name} ({f.Type})", "WorkIQ");
                    notes.AppendLine($"[{n}] {f.Type} \"{f.Name}\": {(text.Length > 1500 ? text[..1500] + "…" : text)}");
                }
                notes.AppendLine();
                lock (researched) if (!researched.Contains("WorkIQ documents")) researched.Add("WorkIQ documents");
            }
            if (company.Hits.Count > 0) lock (researched) if (!researched.Contains("the ValuePulse catalog")) researched.Add("the ValuePulse catalog");
            if (!string.IsNullOrWhiteSpace(enterpriseText))
            {
                notes.AppendLine("## Company knowledge (enterprise search: data products, dashboards, KPIs, documents)");
                notes.AppendLine(enterpriseText.Length > 8000 ? enterpriseText[..8000] : enterpriseText);
                notes.AppendLine();
            }
            if (appsAnswer != null && !string.IsNullOrWhiteSpace(appsAnswer.Markdown))
            {
                // the apps' own [k] citations become the shared numbers
                var map = appsAnswer.Sources.Select((s, i) => (K: i + 1, N: Number(s.Url, s.Title))).ToDictionary(x => x.K, x => x.N);
                notes.AppendLine("## The person's connected apps (" + string.Join(", ", apps.Select(a => a.Name)) + ")");
                notes.AppendLine(Regex.Replace(appsAnswer.Markdown, @"\[(\d{1,2})\]", m => map.TryGetValue(int.Parse(m.Groups[1].Value), out var n) ? $"[{n}]" : ""));
                notes.AppendLine();
            }
            // answers this chat already traced through the ontology (e.g. "up to 7 patients", walked from examinations to
            // patients): the file must agree with them, and say which unit it counts, instead of re-deriving a different count
            var traced = await TracedAnswersAsync(session.ThreadId ?? request.ThreadId, route.ProductId);
            if (!string.IsNullOrWhiteSpace(traced))
            {
                notes.AppendLine("## Answers already given in this chat (traced through the product's ontology; authoritative for these counts. Use the same numbers and the same unit, e.g. patients vs examinations)");
                notes.AppendLine(traced);
                notes.AppendLine();
            }
            if (notes.Length == 0)
                notes.AppendLine("(The research found nothing. Write what can be said in general terms, and say clearly that current facts could not be confirmed.)");

            var book = plan.Kind == "workbook";
            var read = new[] { sources.Count > 0 ? $"{sources.Count} sources" : null, productTables.Count > 0 ? $"{productTables.Count} data tables" : null }.Where(x => x != null).ToList();
            await SendReasoningStep($"{(read.Count > 0 ? $"Read {string.Join(" and ", read)}. " : "")}Writing the {(deck ? "slides" : book ? "workbook" : "report")}...");
            await Progress(p => { p.Phase = "write"; foreach (var q in p.Questions) q.Done = true; });
            // the document as it is written: the streamed JSON, read as a draft a few times a second
            var written = new StringBuilder();
            var lastDraft = DateTime.MinValue;
            async Task OnText(string piece)
            {
                if (piece == "\u0000RESTART") { written.Clear(); return; }
                written.Append(piece);
                if ((DateTime.UtcNow - lastDraft).TotalMilliseconds < 350) return;
                lastDraft = DateTime.UtcNow;
                var draft = WorkDraft.Of(WorkDraft.Partial(written.ToString()), plan.Kind);
                if (draft != null) await Progress(p => p.Draft = draft);
            }
            WorkDoc? doc;
            try { doc = await work.WriteAsync(request.Query, plan, notes.ToString(), sources, ct, productTables, OnText); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return await KeepAsync(request, CreateErrorResponse(AgentOrchestrator.FriendlyFailure(ex)), "work");
            }
            if (doc == null) return await KeepAsync(request, CreateErrorResponse("I researched this but couldn't write the document. Try again in a moment."), "work");
            doc.Researched = researched;
            lock (lineage) doc.Lineage = lineage.GroupBy(x => (x.Kind, x.Id)).Select(g => g.First()).ToList();
            await Progress(p =>
            {
                p.Phase = "build"; p.Title = doc.Title;
                p.Draft = WorkDraft.Of(WorkDraft.Partial(written.ToString()), plan.Kind);
                p.Outline = deck ? doc.Slides.Select(x => x.Title).Append(doc.Sources.Count > 0 ? "Sources" : null).Where(x => x != null).Select(x => x!).ToList()
                    : plan.Kind == "workbook" ? new[] { "Summary" }.Concat(doc.Sheets.Select(x => x.Name)).Concat(doc.Sources.Count > 0 ? new[] { "Sources" } : Array.Empty<string>()).ToList()
                    : new[] { doc.Title, "Executive summary" }.Concat(doc.Sections.Select(x => x.Heading)).ToList();
            });
            doc.Seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds);
            await SendReasoningStep(deck ? $"Designing {doc.Slides.Count + (doc.Sources.Count > 0 ? 1 : 0)} slides..." : book ? "Building the sheets, formulas and charts..." : "Laying out the pages...");
            if (book)
            {
                try { doc.Grid = WorkFiles.Grid(doc); }
                catch (Exception ex) { Console.Error.WriteLine("Work: workbook layout failed: " + ex); return await KeepAsync(request, CreateErrorResponse("I researched this but couldn't build the workbook. Try again in a moment."), "work"); }
            }

            var pagesText = deck
                ? $"a {doc.Slides.Count + (doc.Sources.Count > 0 ? 1 : 0)}-slide deck"
                : book ? $"an Excel workbook with {doc.Sheets.Count + 1 + (doc.Sources.Count > 0 ? 1 : 0)} tabs ({string.Join(", ", new[] { "Summary" }.Concat(doc.Sheets.Select(s => s.Name)).Concat(doc.Sources.Count > 0 ? new[] { "Sources" } : Array.Empty<string>()))})"
                : $"a {Words(doc):N0}-word {(doc.Format == "pdf" ? "PDF report" : "report")}";
            var intro = new StringBuilder($"I created **{doc.Title}**, {pagesText} researched from {Join(researched)}");
            intro.Append(doc.Sources.Count > 0 ? $" with {doc.Sources.Count} cited source{(doc.Sources.Count == 1 ? "" : "s")}." : ".");
            var gist = deck ? doc.Subtitle : FirstSentences(doc.Summary, 2);
            if (!string.IsNullOrWhiteSpace(gist)) intro.Append("\n\n" + Regex.Replace(gist, @"\s*(\[\d{1,2}\])+", ""));
            var answer = new Conversation
            {
                Type = "response",
                Chunks = new List<FormatCompoundBaseDto>
                {
                    new FormatMarkdownDto { Data = intro.ToString() },
                    new FormatDocumentDto { Title = doc.Title, Data = JsonSerializer.Serialize(doc, WorkAgent.Json) },
                },
            };
            session.Turns.Add((request.Query, "work"));
            await SaveTurnAsync(session, request.Query, answer, PulseSupervisor.Clip(doc.Title, 60));
            return answer;
        }

        /// <summary>the query results inside an answer (tables, also those inside tabs), each once</summary>
        /// <summary>The catalog tables the answer's queries ran on (its lineage chunks carry the table's catalog entry).</summary>
        private static List<WorkLineage> LineageOf(IEnumerable<FormatCompoundBaseDto>? chunks)
        {
            var list = new List<WorkLineage>();
            void Walk(IEnumerable<FormatCompoundBaseDto>? cs)
            {
                foreach (var c in cs ?? Enumerable.Empty<FormatCompoundBaseDto>())
                {
                    switch (c)
                    {
                        case FormatLineageDto l when l.Data != null:
                            try
                            {
                                var e = JsonSerializer.SerializeToElement(l.Data);
                                string? S(string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                                var id = S("id") ?? S("Id");
                                if (!string.IsNullOrWhiteSpace(id))
                                    list.Add(new WorkLineage { Kind = "table", Id = id!, Name = S("name") ?? S("Name") ?? S("path") });
                            }
                            catch { /* a lineage we can't read is left out */ }
                            Walk(l.Chunks);
                            break;
                        case FormatTabsDto t: Walk(t.Data); break;
                        case FormatTableDto tb: Walk(tb.Chunks); break;
                    }
                }
            }
            Walk(chunks);
            return list;
        }

        private static List<WorkDataTable> TablesOf(IEnumerable<FormatCompoundBaseDto>? chunks)
        {
            var list = new List<WorkDataTable>();
            void Walk(IEnumerable<FormatCompoundBaseDto>? cs, string? title)
            {
                foreach (var c in cs ?? Enumerable.Empty<FormatCompoundBaseDto>())
                {
                    if (list.Count >= 8) return;
                    switch (c)
                    {
                        case FormatTabsDto t:
                            Walk(t.Data, t.Widget?.Title ?? t.Title ?? title);
                            break;
                        case FormatTableDto tb when tb.Data?.Columns?.Count > 0 && tb.Data.Rows?.Count > 0:
                            if (!list.Any(x => x.Columns.SequenceEqual(tb.Data.Columns) && x.Rows.Count == tb.Data.Rows.Count))
                                list.Add(new WorkDataTable
                                {
                                    Id = $"T{list.Count + 1}",
                                    Title = Regex.Replace(tb.Title ?? title ?? $"Table {list.Count + 1}", @"^\[\d+\]\s*", ""),
                                    // cells and column names are plain text end to end: keep them literally (no tag stripping, no entity decoding)
                                    Columns = tb.Data.Columns.Select(x => (x ?? "").Trim()).ToList(),
                                    Rows = tb.Data.Rows.Take(500).Select(r => r.Select(v => (v ?? "").Trim()).ToList()).ToList(),
                                });
                            Walk(tb.Chunks, title);
                            break;
                    }
                }
            }
            Walk(chunks, null);
            return list;
        }

        private static string Join(List<string> items) => items.Count <= 1 ? string.Join("", items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

        private static int Words(WorkDoc d) =>
            ((d.Summary ?? "") + " " + string.Join(" ", d.Sections.Select(s => s.Heading + " " + s.Markdown))).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        private static string? FirstSentences(string? text, int n)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var parts = Regex.Split(text.Trim(), @"(?<=[.!?])\s+");
            return string.Join(" ", parts.Take(n));
        }
    }
}
