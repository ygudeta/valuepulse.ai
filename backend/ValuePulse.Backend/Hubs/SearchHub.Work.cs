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
        private async Task<Conversation> ExecuteWorkAsync(HubSearchRequest request)
        {
            var ct = Context.ConnectionAborted;
            var started = DateTime.UtcNow;
            var session = PulseSupervisor.SessionFor(request.SessionId);
            if (!string.IsNullOrEmpty(request.ThreadId) && session.ThreadId == null) session.ThreadId = request.ThreadId;
            await LoadThreadTurnsAsync(session);

            using var scope = _scopes.CreateScope();
            var work = scope.ServiceProvider.GetRequiredService<WorkAgent>();
            await SendReasoningStep("Planning the storyline and the research...");
            var apps = await _connectorAgent.ConnectedAsync(null, ct);
            var planTask = work.PlanAsync(request.Query, request.Work == "auto" ? null : request.Work, session.Turns.Select(t => t.Question).ToList(), ct);
            var routeTask = _supervisor.PlanAsync(request.Query, session, ct, apps.Select(a => a.Account != null ? $"{a.Name} ({a.Account})" : a.Name).ToList());
            await Task.WhenAll(planTask, routeTask);
            var plan = planTask.Result;
            var route = routeTask.Result;
            var deck = plan.Kind == "deck";

            var targets = route.Targets.ToHashSet();
            if (plan.NeedsWeb) targets.Add(PulseSupervisor.Web);
            var researched = targets.Select(t => t == PulseSupervisor.Web ? "the web" : PulseSupervisor.Label(t, route.ProductName)).ToList();
            await SendReasoningStep($"Researching {string.Join(", ", researched)} for a {(deck ? "deck" : plan.Format == "pdf" ? "PDF report" : "report")}: {plan.Title}");

            // ---- research, all at once
            var web = targets.Contains(PulseSupervisor.Web)
                ? plan.Questions.Select(async q =>
                {
                    await SendReasoningStep("Searching the web: " + q);
                    using var s = _scopes.CreateScope();
                    return (Question: q, Results: await s.ServiceProvider.GetRequiredService<ExternalSearchService>().SearchRawAsync(q));
                }).ToList()
                : new();
            Task<string?> product = targets.Contains(PulseSupervisor.Product) && route.ProductId != null
                ? Task.Run(async () =>
                {
                    var c = await ExecuteSourceAgent(ProductRequest(new HubSearchRequest { SessionId = request.SessionId, Query = request.Query, Research = true }, route, null), persist: false);
                    return (string?)PulseSupervisor.TextOf(c?.Chunks);
                })
                : Task.FromResult<string?>(null);
            Task<string?> enterprise = targets.Contains(PulseSupervisor.Enterprise)
                ? Task.Run(async () =>
                {
                    var b = await SearchBranchAsync(false, request.Query, _currentUser.CompanyId, _currentUser.UserId, ct);
                    return (string?)(b.Summary ?? PulseSupervisor.TextOf(b.Chunks));
                })
                : Task.FromResult<string?>(null);
            Task<ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer?> fromApps = targets.Contains(PulseSupervisor.Connectors) && apps.Count > 0
                ? Task.Run(async () =>
                {
                    using var s = _scopes.CreateScope();
                    var agent = s.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Connectors.ConnectorAgent>();
                    return (ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer?)await agent.AnswerAsync(request.Query, new List<string>(), apps, m => SendReasoningStep(m), ct);
                })
                : Task.FromResult<ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer?>(null);

            var webResults = await Task.WhenAll(web);
            string? productText = null, enterpriseText = null;
            ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer? appsAnswer = null;
            try { productText = await product; } catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: product research failed: " + ex.Message); }
            try { enterpriseText = await enterprise; } catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: enterprise search failed: " + ex.Message); }
            try { appsAnswer = await fromApps; } catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine("Work: apps failed: " + ex.Message); }

            // ---- the notes the writer works from; every page gets one number
            var sources = new List<WorkSource>();
            int Number(string url, string? title)
            {
                var hit = sources.FirstOrDefault(s => s.Url == url);
                if (hit != null) return hit.N;
                var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "";
                var src = new WorkSource { N = sources.Count + 1, Url = url, Title = string.IsNullOrWhiteSpace(title) ? host : title.Trim(), Site = host.Length > 0 ? AnswerComposer.NiceSite(host) : "" };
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
            if (notes.Length == 0)
                notes.AppendLine("(The research found nothing. Write what can be said in general terms, and say clearly that current facts could not be confirmed.)");

            await SendReasoningStep($"Read {sources.Count} sources. Writing the {(deck ? "slides" : "report")}...");
            var doc = await work.WriteAsync(request.Query, plan, notes.ToString(), sources, ct);
            if (doc == null) return await KeepAsync(request, CreateErrorResponse("I researched this but couldn't write the document. Try again in a moment."), "work");
            doc.Researched = researched;
            doc.Seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds);
            await SendReasoningStep(deck ? $"Designing {doc.Slides.Count + (doc.Sources.Count > 0 ? 1 : 0)} slides..." : "Laying out the pages...");

            var pagesText = deck
                ? $"a {doc.Slides.Count + (doc.Sources.Count > 0 ? 1 : 0)}-slide deck"
                : $"a {Words(doc):N0}-word {(doc.Format == "pdf" ? "PDF report" : "report")}";
            var intro = new StringBuilder($"I created **{doc.Title}**, {pagesText} researched from {Join(researched)}");
            intro.Append(doc.Sources.Count > 0 ? $" with {doc.Sources.Count} cited sources." : ".");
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
