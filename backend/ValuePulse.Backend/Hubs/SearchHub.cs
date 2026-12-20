using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Search;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.API.Hubs.Model;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Hubs
{
    [Authorize]
    public partial class SearchHub : Hub
    {
        private readonly AiOrchestratorService _aiRouter;
        private readonly InternalSearchService _internalSearch;
        private readonly ExternalSearchService _externalSearch;
        private readonly SearchResultsHydrator _hydrator;
        private readonly ISessionManager _sessionManager;
        private readonly AgentOrchestrator _agentOrchestrator;
        private readonly SqlAgent _sqlAgent;
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoGraphService;
        private readonly ICurrentUserContext _currentUser;
        private readonly IServiceScopeFactory _scopes;
        private readonly PulseSupervisor _supervisor;
        private readonly AnswerComposer _composer;
        private readonly ValuePulse.Backend.API.Services.Connectors.ConnectorAgent _connectorAgent;

        /// <summary>Silent UI trigger: product chat requests KPI intro without running the agent.</summary>
        internal const string SilentProductIntroQuery = "GIVE_ME_KPIS_OR_AN_INTRODUCTION_FOR_THIS_PRODUCT";

        public SearchHub(
            AiOrchestratorService aiRouter,
            InternalSearchService internalSearch,
            ExternalSearchService externalSearch,
            SearchResultsHydrator hydrator,
            ISessionManager sessionManager,
            AgentOrchestrator agentOrchestrator,
            SqlAgent sqlAgent,
            AppDbContext context,
            ArangoGraphService arangoGraphService,
            ICurrentUserContext currentUser,
            IServiceScopeFactory scopes,
            PulseSupervisor supervisor,
            ValuePulse.Backend.API.Services.Connectors.ConnectorAgent connectorAgent,
            AnswerComposer composer)
        {
            _composer = composer;
            _connectorAgent = connectorAgent;
            _scopes = scopes;
            _supervisor = supervisor;
            _aiRouter = aiRouter;
            _internalSearch = internalSearch;
            _externalSearch = externalSearch;
            _hydrator = hydrator;
            _sessionManager = sessionManager;
            _agentOrchestrator = agentOrchestrator;
            _sqlAgent = sqlAgent;
            _context = context;
            _arangoGraphService = arangoGraphService;
            _currentUser = currentUser;
        }

        private bool Can(string perm) => ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(Context.User!, "pulseiq", perm);

        public async Task<Conversation> PerformSearch(HubSearchRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Query))
            {
                return CreateErrorResponse("Please enter a valid search query.");
            }
            // the question is in the audit log (first 200 characters), with the mode and the source it was asked on
            try
            {
                var q = request.Query.Length > 200 ? request.Query[..200] + "…" : request.Query;
                await Context.GetHttpContext()!.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog>()
                    .WriteAsync(_currentUser.CompanyId, "Chat", request.ThreadId ?? request.SessionId ?? "-", _currentUser.UserId, "chat.ask", true, request.Mode.ToString().ToLowerInvariant(),
                        detail: request.Source != null ? $"[{request.Source.From} {request.Source.Entity}] {q}" : q, collapse: false);
            }
            catch { /* auditing never blocks a question */ }
            // PulseIQ itself; web search and personal apps each have their own permission; product data stays per product
            if (!Can("pulseiqAccess"))
                return Refused(CreateErrorResponse("You don't have access to PulseIQ yet. Ask an admin to add it to your role or team."));
            if (request.Mode == SearchMode.Web && !Can("pulseiqWeb"))
                request.Mode = SearchMode.Enterprise;
            if (!Can("pulseiqConnectors")) request.Connectors = null;

            // "Certified sources only": web pages, documents, apps and routed answers can't be certified, so under the mode
            // (company On, or the chat's own toggle under "Let people choose") only a question pinned to one data product
            // goes on, and the orchestrator's gate then checks that product.
            var companyMode = Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.NormalizeMode(
                await ValuePulse.Backend.API.Controllers.CertifiedSourcesController.CompanyModeAsync(
                    Context.GetHttpContext()!.RequestServices, Context.User?.FindFirst("company_id")?.Value));
            if (Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.Effective(companyMode, request.CertifiedOnly ?? false)
                && (request.Mode != SearchMode.Source || !string.IsNullOrEmpty(request.Work)))
                return AgentHub.CertifiedRefusalConversation(request.Query,
                    "Web pages, documents and apps aren't certified sources. Ask this about a certified data product instead.");

            try
            {
                // a chat shared with this person continues in their own copy
                if (!string.IsNullOrEmpty(request.ThreadId)) request.ThreadId = await OwnThreadAsync(request.ThreadId);
                // Work: a researched deck or report instead of a chat answer
                if (!string.IsNullOrEmpty(request.Work))
                    return await ExecuteWorkAsync(request);
                // a question about the work of people and agents is answered from the work tracker
                if (request.Source == null && request.Mode is SearchMode.Auto or SearchMode.Enterprise && await WorkTrackerAnswerAsync(request) is { } tracked)
                    return await KeepAsync(request, tracked, "work-tracker");
                // "what breaks if I remove <column> from <table>?" is answered from the schema impact list, as this person
                if (request.Source == null && request.Mode is SearchMode.Auto or SearchMode.Enterprise && await SchemaImpactAnswerAsync(request) is { } impact)
                    return await KeepAsync(request, impact, "schema-impact");
                // a question that needs two products joined by a shared object is answered across them, as this person
                if (request.Source == null && request.Mode is SearchMode.Auto or SearchMode.Enterprise && await SharedObjectAnswerAsync(request) is { } shared)
                    return await KeepAsync(request, shared, "shared-object");
                switch (request.Mode)
                {
                    case SearchMode.Auto:
                        return await ExecuteAuto(request);

                    case SearchMode.Web:
                        return await KeepAsync(request, await ExecuteWebSearch(request), PulseSupervisor.Web);

                    case SearchMode.Enterprise:
                        return await KeepAsync(request, await ExecuteEnterpriseSearch(request), PulseSupervisor.Enterprise);

                    case SearchMode.Source:
                        return await ExecutePinnedSourceAsync(request);

                    default:
                        return CreateErrorResponse("Invalid Search Mode selected.");
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return CreateErrorResponse($"An unexpected error occurred: {ex.Message}");
            }
        }

        /// <summary>
        /// The answer carries only the question: the cards are read when shown, as whoever is looking, so a saved or
        /// shared chat never holds work items its reader may not see.
        /// </summary>
        private async Task<Conversation?> WorkTrackerAnswerAsync(HubSearchRequest request)
        {
            var session = PulseSupervisor.SessionFor(request.SessionId);
            // "only mine" / "by person" after a work answer: the earlier question with that added, so its filters stay
            var question = ValuePulse.Backend.API.Services.WorkTracker.WorkTrackerService.Compose(session.LastWork, request.Query) ?? request.Query;
            if (ValuePulse.Backend.API.Services.WorkTracker.WorkTrackerService.Parse(question) == null) { session.LastWork = null; return null; }
            using var scope = _scopes.CreateScope();
            var work = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.WorkTracker.WorkTrackerService>();
            var actor = await work.ActorAsync(Context.User!, _currentUser.CompanyId, _currentUser.UserId, false, Context.ConnectionAborted);
            if (!await work.IsWorkQuestionAsync(actor, question, Context.ConnectionAborted)) { session.LastWork = null; return null; }
            session.LastWork = question;
            await SendReasoningStep("Looking at the work tracker...");
            return new Conversation { Type = "response", Chunks = new List<FormatCompoundBaseDto> { new FormatWorkDto { Data = question.Trim() } } };
        }

        private async Task<Conversation?> SchemaImpactAnswerAsync(HubSearchRequest request)
        {
            if (ValuePulse.Backend.API.Services.SchemaDrift.SchemaImpactQuestion.Parse(request.Query) == null) return null;
            using var scope = _scopes.CreateScope();
            var q = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.SchemaDrift.SchemaImpactQuestion>();
            var md = await q.AnswerAsync(_currentUser.CompanyId, _currentUser.UserId, Context.User!, request.Query, Context.ConnectionAborted);
            if (md == null) return null;
            await SendReasoningStep("Checking what rests on that column...");
            return new Conversation { Type = "response", Chunks = new List<FormatCompoundBaseDto> { new FormatMarkdownDto { Data = md } } };
        }

        private async Task<Conversation?> SharedObjectAnswerAsync(HubSearchRequest request)
        {
            // the request's own scope: the per-product access checks read the signed-in user from it
            var answer = Context.GetHttpContext()!.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.SharedObjects.SharedObjectAnswer>();
            var md = await answer.AnswerAsync(Context.User!, request.Query, Context.ConnectionAborted);
            if (md == null) return null;
            await SendReasoningStep("Asking each product as you and joining the results on the shared key...");
            return new Conversation { Type = "response", Chunks = new List<FormatCompoundBaseDto> { new FormatMarkdownDto { Data = md } } };
        }

        private async Task<Conversation> ExecuteWebSearch(HubSearchRequest request)
        {
            var started = DateTime.UtcNow;
            await SendReasoningStep("Searching the web...");

            // the search's own notes and every page it read go straight into one cited answer
            var raw = await _externalSearch.SearchRawAsync(request.Query);
            var pages = raw.Count(r => !string.IsNullOrWhiteSpace(r.Url));
            if (pages > 0)
            {
                await SendReasoningStep($"Reading {pages} sources and writing the answer...");
                if (await _composer.ComposeRawAsync(request.Query, raw, Context.ConnectionAborted) is { } direct)
                    return new Conversation
                    {
                        Type = "response",
                        Chunks = new List<FormatCompoundBaseDto>
                        {
                            new FormatHtmlDto { Data = AnswerComposer.Header(direct.Title, direct.Sources, "Searched the web", (DateTime.UtcNow - started).TotalSeconds) },
                            new FormatMarkdownDto { Data = direct.Body },
                        },
                    };
            }

            var webDocs = await _externalSearch.ExecuteWebSearchAsync(request.Query, null);
            var responseBuilder = new AgentResponseBuilder();

            if (!webDocs.Any())
            {
                responseBuilder.WithHtml("I searched the web but couldn't find relevant information.");
            }
            else if (await ComposeWebAsync(request.Query, webDocs, started) is { } composed)
            {
                // one answer with citations (the web findings are its sources)
                return composed;
            }
            else
            {
                await SendReasoningStep("Summarizing results...");
                var webSummary = await _aiRouter.SummarizeSearchResultsAsync(
                    request.Query,
                    isWebSearch: true,
                    decision: null,
                    webDocs,
                    Context.ConnectionAborted);
                if (!string.IsNullOrWhiteSpace(webSummary))
                    responseBuilder.WithMarkdown(webSummary, title: "At a glance");

                responseBuilder.WithHtml($"<p data-search-meta>{webDocs.Count} web findings</p>");
                var chunks = await _hydrator.HydrateAndFormatAsync(webDocs, request.Query);
                responseBuilder.AddChunks(chunks);
            }

            return new Conversation { Type = "response", Chunks = responseBuilder.Build() };
        }

        private async Task<Conversation> ExecuteEnterpriseSearch(HubSearchRequest request, string? notes = null)
        {
            await SendReasoningStep("Searching data products, dashboards, KPIs, tables and documents...");
            using var scope = _scopes.CreateScope();
            var b = await EnterpriseAsync(scope.ServiceProvider, _aiRouter, _internalSearch, request.Query, _currentUser.CompanyId, _currentUser.UserId, Context.User, Context.ConnectionAborted, notes);
            var builder = new AgentResponseBuilder();
            // the "no access" note (a product the question is about) reads first, above the answer
            var chunks = b.Chunks;
            if (b.LockedNote && chunks.Count > 0) { builder.AddChunks(chunks.Take(1).ToList()); chunks = chunks.Skip(1).ToList(); }
            if (!string.IsNullOrWhiteSpace(b.Summary)) builder.WithMarkdown(b.Summary, title: "At a glance");
            builder.AddChunks(chunks);
            return new Conversation { Type = "response", Chunks = builder.Build() };
        }

        /// <summary>
        /// Enterprise search: the topic words from the question, matched in every kind of source (products, dashboards,
        /// KPIs, tables and columns, concepts, saved queries, documents), answered, and shown grouped by kind. The answer
        /// is written from the full text of the top wiki pages and WorkIQ files the person can open (quotes and links),
        /// not from the result snippets; without readable documents it is the usual summary of what was found.
        /// </summary>
        /// <param name="notes">what the answer must respect (data that doesn't reach today, ...)</param>
        private static async Task<SearchBranch> EnterpriseAsync(IServiceProvider sp, AiOrchestratorService router, InternalSearchService search, string query, long companyId, long userId,
            System.Security.Claims.ClaimsPrincipal? user, CancellationToken ct, string? notes = null)
        {
            // what was decided, who owes what, what was missed: a cited answer from meetings, chat, mail, wiki pages and files
            var intent = CitedPassages.Detect(query);
            if (intent != CitedIntent.None && await CitedAsync(sp, router, search, query, intent, companyId, userId, user, ct) is { } cited) return cited;
            var decision = await router.RouteQueryAsync(query);
            // the question's own words are always searched (the router may move one of them into a context field);
            // the router's rewrite only when the question has no searchable words
            var own = $"{query} {decision.ContextEntityName}".Trim();
            var topic = InternalSearchService.SearchTerms(own).Count + InternalSearchService.TypeHints(own).Count > 0 ? own : decision.SearchQuery ?? query;
            var everything = await search.SearchEverythingAsync(topic, decision.FocusEntities, companyId, userId, ct);
            // the router's words found nothing: try the question's own words
            if (everything.Total == 0 && !string.Equals(topic, query, StringComparison.OrdinalIgnoreCase))
                everything = await search.SearchEverythingAsync(query, decision.FocusEntities, companyId, userId, ct);
            SearchBranch Nothing()
            {
                var words = string.Join(" ", InternalSearchService.SearchTerms(topic).Concat(InternalSearchService.TypeHints(topic)));
                return new SearchBranch
                {
                    // inside a combined answer this section is left out (the chip says it found nothing)
                    Empty = true,
                    Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = $"<p data-search-empty>Nothing in the data products, dashboards, KPIs, tables or documents matches <b>{System.Net.WebUtility.HtmlEncode(words)}</b>. Try other words, or ask with Auto so a data product can answer from the data.</p>" } },
                };
            }
            if (everything.Total == 0) return Nothing();
            // products the person can find in the catalog but can't ask about: their cards (and their concepts' cards)
            // never appear in the answer; when one of them is what the question is about, one note says so instead
            var allNotes = new List<string>();
            if (!string.IsNullOrWhiteSpace(notes)) allNotes.Add(notes!);
            var locked = await HideLockedProductsAsync(sp, everything, query, user, ct);
            string? lockedNote = null;
            if (locked is { } lk)
            {
                lockedNote = await NoAccessNoteAsync(sp, companyId, userId, lk.Findable ? lk.Id : null, lk.Findable ? lk.Name : null, ct);
                allNotes.Add(lk.Findable
                    ? $"The data product {lk.Name} covers this question but the person can't use its data. Never suggest querying, exploring or asking about it, its datasets or concepts, and give no example questions for it; a note above your answer already tells them how to get access."
                    : "Some company data that covers this question isn't available to the person. Never name it or suggest querying a data product for it.");
            }
            // a question that names a deprecated asset: the answer says so, with the reason and the replacement
            var deprecated = EverythingRenderer.DeprecatedNamed(everything, query);
            if (deprecated.Count > 0) allNotes.Add(EverythingRenderer.DeprecationNote(deprecated));
            var noteText = allNotes.Count > 0 ? string.Join("\n", allNotes) : null;
            if (everything.Total == 0)
                return lockedNote != null
                    ? new SearchBranch { Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = lockedNote } }, LockedNote = true }
                    : Nothing();
            string? summary = null;
            List<KnowledgeDoc>? read = null;
            try
            {
                var knowledge = await KnowledgeReader.ReadTopAsync(sp, everything, query, companyId, userId, user, 4, 6000, ct);
                if (knowledge.Count > 0)
                {
                    var others = EverythingRenderer.ForSummary(everything).Where(d => !knowledge.Any(k => string.Equals(k.Title, d.Name, StringComparison.OrdinalIgnoreCase))).ToList();
                    summary = await router.AnswerFromDocumentsAsync(query, knowledge, others, noteText, ct);
                    if (summary != null) read = knowledge;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: reading documents for the answer failed: {ex.Message}");
            }
            summary ??= await router.SummarizeSearchResultsAsync(query, isWebSearch: false, decision, EverythingRenderer.ForSummary(everything), ct, noteText);
            var chunks = new List<FormatCompoundBaseDto>();
            if (lockedNote != null) chunks.Add(new FormatHtmlDto { Data = lockedNote });
            if (deprecated.Count > 0) chunks.Add(new FormatHtmlDto { Data = EverythingRenderer.DeprecationWarning(deprecated) });
            // an answer written from documents shows only the documents it used (compact linked cards), not every match
            chunks.Add(new FormatHtmlDto { Data = read != null ? EverythingRenderer.RenderSources(read, summary) : EverythingRenderer.Render(everything) });
            return new SearchBranch { Summary = summary, Chunks = chunks, FromDocuments = read != null, LockedNote = lockedNote != null };
        }

        /// <summary>
        /// The cited answer: passages are read only from sources the asker may open (each by its own page's rule), the
        /// model sees numbered passages only, and every statement kept carries a citation that opens its source at the
        /// right place. Null when the model could not write it, so the usual enterprise answer follows.
        /// </summary>
        private static async Task<SearchBranch?> CitedAsync(IServiceProvider sp, AiOrchestratorService router, InternalSearchService search, string query, CitedIntent intent,
            long companyId, long userId, System.Security.Claims.ClaimsPrincipal? user, CancellationToken ct)
        {
            try
            {
                var db = sp.GetRequiredService<AppDbContext>();
                var workIq = CitedPassages.MayReadWorkIq(user);
                var reader = new CitedPassages(db, sp.GetRequiredService<ValuePulse.Backend.API.Services.Collab.CollabRecordingService>(),
                    sp.GetRequiredService<ValuePulse.Backend.API.Services.Collab.CollabChatService>(), sp.GetRequiredService<ValuePulse.Backend.API.Services.Wiki.WikiService>());
                var set = await reader.ReadAsync(query, intent, companyId, userId, workIq, ct);
                var terms = CitedPassages.Topic(query);
                if (terms.Count > 0)
                {
                    var everything = await search.SearchEverythingAsync(string.Join(" ", terms), null, companyId, userId, ct);
                    CitedPassages.Add(set, await CitedPassages.FromSearchAsync(sp, everything, terms, companyId, userId, workIq, ct));
                }
                CitedAnswer answer;
                if (set.Items.Count == 0) answer = new CitedAnswer();
                else
                {
                    var name = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "the asker";
                    var json = await router.ComposeCitedAsync(CitedComposer.BuildPrompt(query, name, DateTime.UtcNow, set.Items, set.ChatOnly.Values.ToList()), ct);
                    if (json == null) return null;
                    answer = CitedComposer.Check(json, set.Items);
                }
                // the chat-only note only for a meeting the answer actually cites
                var chatOnly = set.ChatOnly.Where(kv => answer.Sources.Any(s => s.MeetingKey == kv.Key)).Select(kv => kv.Value).ToList();
                var html = CitedComposer.Render(answer, set.Dropped, chatOnly);
                return new SearchBranch { Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = html } }, FromDocuments = true };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: the cited answer failed, using the usual answer: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Removes from the results every data product the person can't ask PulseIQ about (its card and its business
        /// concepts' cards) and returns the one the question is most about (its words match the removed cards' text,
        /// at least two of the question's words), with whether the person may find it in the catalog. Null when none fits.
        /// </summary>
        private static async Task<(long Id, string Name, bool Findable)?> HideLockedProductsAsync(IServiceProvider sp, EverythingResults everything, string query,
            System.Security.Claims.ClaimsPrincipal? user, CancellationToken ct)
        {
            if (user == null) return null;
            try
            {
                using var quiet = ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog.Quiet(); // checking isn't an access
                var access = sp.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
                var tied = everything.Groups.SelectMany(g => g.Hits).Where(h => h.Kind is "product" or "concept").ToList();
                var lockedIds = new HashSet<string>();
                foreach (var id in tied.Select(h => h.Id).Distinct().Take(20))
                    if (long.TryParse(id, out var pid) && !await access.HasProductPermissionAsync(pid, "productAIChat", user, ct))
                        lockedIds.Add(id);
                if (lockedIds.Count == 0) return null;
                var removed = tied.Where(h => lockedIds.Contains(h.Id)).ToList();
                for (var i = everything.Groups.Count - 1; i >= 0; i--)
                {
                    var g = everything.Groups[i];
                    g.Hits.RemoveAll(h => (h.Kind is "product" or "concept") && lockedIds.Contains(h.Id));
                    if (g.Hits.Count == 0) everything.Groups.RemoveAt(i);
                }
                var db = sp.GetRequiredService<AppDbContext>();
                var ids = lockedIds.Select(long.Parse).ToList();
                var names = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Name }).ToListAsync(ct);
                var best = names
                    .Select(p => (p.Id, p.Name, Score: PulseFanOut.MatchScore(query, p.Name + " " + string.Join(" ", removed.Where(h => h.Id == p.Id.ToString()).Select(h => $"{h.Name} {h.Subtitle} {h.Snippet}")))))
                    .OrderByDescending(x => x.Score).FirstOrDefault();
                if (best.Name == null || best.Score < PulseFanOut.MinMatch(query)) return null;
                var findable = await access.HasProductPermissionAsync(best.Id, "productsList", user, ct) || await access.HasProductPermissionAsync(best.Id, "productDetailsRead", user, ct);
                return (best.Id, best.Name, findable);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: product access check skipped: {ex.Message}");
                return null;
            }
        }

        /// <param name="persist">false when the answer is one part of a broadcast (the merged answer is saved instead)</param>
        /// <param name="restoredQuestion">the chat's previous question, for an analyst whose context is new (page reload)</param>
        private async Task<Conversation> ExecuteSourceAgent(HubSearchRequest request, bool persist = true, string? restoredQuestion = null)
        {
            if (request.Source == null)
            {
                return CreateErrorResponse("Source details are required for Source Mode.");
            }

            // the product's analyst answers only for people allowed to use PulseIQ on it (its grants / company default)
            if (string.Equals(request.Source.From, "product", StringComparison.OrdinalIgnoreCase) && long.TryParse(request.Source.Entity, out var guardedProduct))
            {
                using var guardScope = _scopes.CreateScope();
                var guardAccess = guardScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
                if (!await guardAccess.HasProductPermissionAsync(guardedProduct, "productAIChat", Context.User!))
                {
                    // a clear "no access" state, never figures: the product's name and a request link only when the
                    // person may find it in the catalog; otherwise a generic note that names nothing
                    var findable = await guardAccess.HasProductPermissionAsync(guardedProduct, "productDetailsRead", Context.User!)
                                   || await guardAccess.HasProductPermissionAsync(guardedProduct, "productsList", Context.User!);
                    var name = findable ? await _context.Products.AsNoTracking().Where(p => p.Id == guardedProduct && p.CompanyId == _currentUser.CompanyId).Select(p => p.Name).FirstOrDefaultAsync() : null;
                    var note = await NoAccessNoteAsync(guardScope.ServiceProvider, _currentUser.CompanyId, _currentUser.UserId, findable && name != null ? guardedProduct : null, name, Context.ConnectionAborted);
                    return Refused(new Conversation
                    {
                        Type = "response",
                        Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = note } },
                    });
                }
            }
            else if (string.Equals(request.Source.From, "repository", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(request.Source.Entity))
            {
                using var guardScope = _scopes.CreateScope();
                var tables = guardScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>();
                if (await tables.DenyReasonAsync(request.Source.Entity, "repositoryQuery", Context.User!) is { } why) return Refused(CreateErrorResponse(why));
            }

            long introProductId = 0;
            var silentIntro = IsSilentProductIntroductionRequest(request)
                && long.TryParse(request.Source.Entity, out introProductId);

            var agentRequest = new UserMessageRequest
            {
                SessionId = request.SessionId,
                Message = silentIntro ? string.Empty : request.Query,
                TenantId = _currentUser.CompanyId,
                UserId = _currentUser.UserId,
                ParentContextId = request.ParentContextId,
                RequestType = "Chat",
                Sources = new List<SourceRequest> { request.Source }
            };

            if (silentIntro)
            {
                // The welcome card needs only the product's KPIs (about 1 s). The chat context (every table's meaning,
                // ontology, connection: 3-4 s) is built in the background, so it is ready by the first question.
                await Groups.AddToGroupAsync(Context.ConnectionId, request.SessionId);
                var intro = await BuildProductIntroductionConversationAsync(
                    _context, _arangoGraphService, _sessionManager, Context.ConnectionId, introProductId);
                var connectionId = Context.ConnectionId;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var scope = _scopes.CreateScope();
                        var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
                        var warm = await sessions.GetActiveContextForRequestAsync(agentRequest, connectionId);
                        warm.ReportProgressAsync = (step, status, payload) => Task.CompletedTask;
                        await sessions.FinalizeRequestAsync(warm, new OrchestrationResult { Success = true, Output = intro }, agentRequest);
                    }
                    catch (Exception ex)
                    {
                        // the first question builds it instead
                        Console.Error.WriteLine($"Warming the chat context for product {introProductId} failed: {ex.Message}");
                    }
                });
                return intro;
            }

            var context = await _sessionManager.GetActiveContextForRequestAsync(agentRequest, Context.ConnectionId);
            // a thread reopened from the PulseIQ sidebar (or the chat's thread in Auto mode) continues there
            if (!string.IsNullOrEmpty(request.ThreadId) && string.IsNullOrEmpty(context.ThreadId))
                context.ThreadId = request.ThreadId;
            var skipPersist = context.SkipPersist;
            if (!persist) context.SkipPersist = true;

            await Groups.AddToGroupAsync(Context.ConnectionId, context.SessionId);

            
            if (!silentIntro)
            {
                context.ReportProgressAsync = async (step, status, payload) =>
                {
                    if (payload is ReasoningEvent structuredThought)
                    {
                        if (string.IsNullOrEmpty(structuredThought.Reference))
                            structuredThought.Reference = context.SessionId;

                        await Clients.Group(context.SessionId).SendAsync("ReceiveReasoningStep", structuredThought);
                        return;
                    }

                    var thought = new ReasoningEvent
                    {
                        Type = "thought",
                        Reference = context.SessionId,
                        Steps = new List<ReasoningStep>
                {
                    new ReasoningStep
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Title = step,
                        Flag = "system_status",
                        Status = status ?? "working",
                        Created = DateTime.UtcNow,
                        Items = new List<ReasoningItem>()
                    }
                }
                    };

                    await Clients.Group(context.SessionId).SendAsync("ReceiveReasoningStep", thought);
                };
            }
            else
            {
                // NO-OP for silent intros. Prevents FinalizeRequestAsync from pushing events.
                context.ReportProgressAsync = (step, status, payload) => Task.CompletedTask;
            }


            // Fast lane: cached KPI from product intro (same connection as CacheInitialKpisAsync).
            // deep research is a planned, multi-step analysis: never the single-KPI fast lane
            // (and not under "Certified sources only": the pre-computed KPI may not be certified)
            var certifiedMode = Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.NormalizeMode(
                await ValuePulse.Backend.API.Controllers.CertifiedSourcesController.CompanyModeAsync(
                    Context.GetHttpContext()!.RequestServices, Context.User?.FindFirst("company_id")?.Value));
            var certifiedMaybe = certifiedMode == Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.On
                || (certifiedMode == Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.Choose && request.CertifiedOnly != false);
            var cachedKpi = request.Research || certifiedMaybe ? null : await _sessionManager.GetCachedKpiAsync(Context.ConnectionId, request.Query);
            if (cachedKpi != null)
            {
                var kpiContext = await _sessionManager.GetActiveContextForRequestAsync(agentRequest, Context.ConnectionId);
                await Groups.AddToGroupAsync(Context.ConnectionId, kpiContext.SessionId);

                kpiContext.ReportProgressAsync = async (step, status, payload) =>
                {
                    if (payload is ReasoningEvent structuredThought)
                    {
                        if (string.IsNullOrEmpty(structuredThought.Reference))
                            structuredThought.Reference = kpiContext.SessionId;

                        await Clients.Group(kpiContext.SessionId).SendAsync("ReceiveReasoningStep", structuredThought);
                        return;
                    }

                    var thought = new ReasoningEvent
                    {
                        Type = "thought",
                        Reference = kpiContext.SessionId,
                        Steps = new List<ReasoningStep>
                        {
                            new ReasoningStep
                            {
                                Id = Guid.NewGuid().ToString("N"),
                                Title = step,
                                Flag = "system_status",
                                Status = status ?? "working",
                                Created = DateTime.UtcNow,
                                Items = new List<ReasoningItem>()
                            }
                        }
                    };

                    await Clients.Group(kpiContext.SessionId).SendAsync("ReceiveReasoningStep", thought);
                };

                kpiContext.Message = request.Query;
                kpiContext.ConversationHistory.Add(new ChatMessage
                {
                    Role = "user",
                    Content = $"Run KPI: {cachedKpi.Title}. Context: {cachedKpi.Description}"
                });
                kpiContext.PendingActionContext = null;

                await kpiContext.ReportProgressAsync("Understanding your question...", "working", null);
                await KpiFastLaneProgressHelper.ReportPreSqlOrchestrationParityAsync(kpiContext, cancellationToken: Context.ConnectionAborted);

                var agentOutput = await _sqlAgent.ExecuteDirectSqlAsync(cachedKpi.Title, cachedKpi.Sql, kpiContext);

                await _agentOrchestrator.TryAttachLineageAsync(kpiContext, agentOutput,
                    string.IsNullOrWhiteSpace(cachedKpi.TableId) ? null : cachedKpi.TableId);

                var finalResult = await _agentOrchestrator.FinalizeOutput(agentOutput, kpiContext);

                await UpdateHistoryInContext(kpiContext, finalResult);
                await _sessionManager.FinalizeRequestAsync(kpiContext, finalResult, agentRequest);

                return finalResult.Output as Conversation;
            }

            context.Message = request.Query;
            // "and by month" after a reload must still follow the question before it
            if (restoredQuestion != null && !context.ConversationHistory.Any(h => h.Role == "user"))
                context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = restoredQuestion });
            if (!context.ConversationHistory.Any() || context.ConversationHistory.Last().Content != request.Query)
            {
                context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Query });
            }
            // the Deep research switch in the chat input (product chats)
            context.Mode = request.Research ? "research" : null;
            // applies to this question only; the company default wins over what the client sent
            context.CertifiedOnly = Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.Effective(certifiedMode, request.CertifiedOnly ?? context.CertifiedOnly);

            var result = await _agentOrchestrator.ProcessAsync(context);
            context.SkipPersist = skipPersist;
            if (persist && result.Output is Conversation saved && !string.IsNullOrEmpty(context.ThreadId))
                saved.ThreadId = context.ThreadId;

            await _sessionManager.FinalizeRequestAsync(context, result, agentRequest);

            if (result.Success && result.Output is Conversation conversation)
            {
                var assistantResponse = conversation.Modalities
                   .FirstOrDefault(m => m.Type == "html")?.Data?.ToString() ?? "Done.";
                context.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
            }

            return result.Output as Conversation;
        }

        // ------------------------------------------------------------------ Auto mode (the supervisor)

        private async Task<Conversation> ExecuteAuto(HubSearchRequest request)
        {
            var ct = Context.ConnectionAborted;
            var session = PulseSupervisor.SessionFor(request.SessionId);
            if (!string.IsNullOrEmpty(request.ThreadId) && session.ThreadId == null) session.ThreadId = request.ThreadId;
            await LoadThreadTurnsAsync(session);

            await SendReasoningStep("Choosing where to look...");
            // the person's connected apps; picking apps in the chat sends the question straight to them
            var apps = Can("pulseiqConnectors") ? await _connectorAgent.ConnectedAsync(request.Connectors, ct) : new List<UserConnectorDB>();
            // a skipped-source chip ("Also search the web: <question>"): just that source, with the original question.
            // The chat shows (and saves) what was clicked; every agent, the web above all, gets only the question.
            var shown = request.Query;
            var rerun = PulseFanOut.ParseRerun(request.Query);
            if (rerun != null) request.Query = rerun.Value.Question;
            var signals = PulseFanOut.Read(request.Query);
            PulseFanOut.Decision? fan = null;
            string? coverageNote = null, productCoverageNote = null;
            var followUp = rerun == null && PulseFanOut.LooksLikeFollowUp(request.Query, session.Turns.Count);
            // a follow-up ("and what about Denver?") to a question about now is about now too: it gets the same coverage
            // check and note, so the product answers for the data's whole period instead of its last recorded day
            var timeBound = signals.TimeBound || (followUp && session.Turns.TakeLast(3).Any(t => PulseFanOut.Read(t.Question).TimeBound));
            // the data product the question is about when the person can't use it (no figures, a plain note instead)
            (long Id, string? Name)? lockedBest = null;
            PulseSupervisor.Plan plan;
            if (request.Connectors?.Count > 0 && apps.Count > 0)
                plan = new PulseSupervisor.Plan { Targets = new() { PulseSupervisor.Connectors }, Reason = "you chose " + string.Join(", ", apps.Select(a => a.Name)), Title = PulseSupervisor.Clip(request.Query, 60) };
            else
            {
                // only products the person may ask PulseIQ about are offered to the router
                using var accessScope = _scopes.CreateScope();
                var access = accessScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
                var user = Context.User!;
                plan = await _supervisor.PlanAsync(request.Query, session, ct, apps.Select(a => a.Account != null ? $"{a.Name} ({a.Account})" : a.Name).ToList(),
                    await DecisionCatalogAsync(ct), id => access.HasProductPermissionAsync(id, "productAIChat", user, ct), allowGeneral: true);
                // DecisionIQ only for an optimised plan, a scenario or a what-if ("the Q4 fuel savings plan" is a document)
                if (rerun == null && !followUp && plan.Targets.Contains(PulseSupervisor.Decisions) && !PulseFanOut.WantsDecisions(request.Query, plan.Targets.Count == 1))
                {
                    plan.Targets.Remove(PulseSupervisor.Decisions);
                    if (plan.Targets.Count == 0) plan.Targets.Add(PulseSupervisor.Enterprise);
                }
                // a data question whose best product is one this person can't use
                if (rerun == null && plan.ProductId == null && !PulseFanOut.IsGeneral(request.Query) && !signals.SmallTalk && !plan.Targets.Contains(PulseSupervisor.General))
                    lockedBest = await LockedBestProductAsync(request.Query, access, user, ct);
                if (rerun is { } r)
                {
                    plan.Targets = r.Target == PulseSupervisor.Product && plan.ProductId == null ? new() : new() { r.Target };
                    if (r.Target != PulseSupervisor.Product) { plan.ProductId = null; plan.ProductName = null; }
                    plan.Reason = "you asked for this source too";
                }
                else
                {
                    // time-aware fan-out: a question about now is checked against how far the product's data reaches
                    PulseFanOut.Coverage? coverage = null;
                    if (timeBound && plan.ProductId is long cp)
                    {
                        await SendReasoningStep($"Checking how recent {plan.ProductName}'s data is...");
                        using var covScope = _scopes.CreateScope();
                        coverage = await covScope.ServiceProvider.GetRequiredService<ProductCoverageService>().GetAsync(cp, ct);
                    }
                    fan = PulseFanOut.Decide(request.Query, plan.Targets, plan.ProductId != null, coverage, DateTime.UtcNow,
                        Can("pulseiqWeb"), apps.Count > 0, followUp, usableProducts: plan.UsableProducts);
                    // the only product that fits can't be used: no "Also check company data" chip (it would find nothing)
                    if (lockedBest != null) fan.Skipped.RemoveAll(sk => sk.Target == PulseSupervisor.Product);
                    foreach (var sk in fan.Skipped) Console.WriteLine($"PulseIQ fan-out skipped {sk.Target}: {sk.Reason}");
                    plan.Targets = fan.Targets;
                    if (!plan.Targets.Contains(PulseSupervisor.Product)) { plan.ProductId = null; plan.ProductName = null; }
                    if (plan.ProductId != null) coverageNote = PulseFanOut.CoverageNote(plan.ProductName, coverage, DateTime.UtcNow, timeBound);
                    if (coverageNote != null) productCoverageNote = PulseFanOut.ProductNoteOutOfCoverageFor(coverage);
                    if (fan.OutOfCoverage && plan.Targets.Contains(PulseSupervisor.Web))
                        plan.Reason = "your data doesn't reach today, so the web answers what's happening now";
                }
            }
            // no web search permission: the web never answers (company search instead)
            if (!Can("pulseiqWeb") && plan.Targets.Contains(PulseSupervisor.Web))
            {
                plan.Targets.Remove(PulseSupervisor.Web);
                if (plan.Targets.Count == 0 && rerun == null) plan.Targets.Add(PulseSupervisor.Enterprise);
            }

            // what was decided, owed or missed in this company's meetings, chat, mail, wiki or files: the cited answer
            // (enterprise search reads those sources), not a connected app's or the web's guess at the same question
            if (rerun == null && !(request.Connectors?.Count > 0) && CitedPassages.TakesCitedAnswer(request.Query, plan.Targets))
            {
                plan.Targets = new() { PulseSupervisor.Enterprise };
                plan.Reason = "it asks what was decided, owed or missed in your meetings, chat, mail and documents";
                fan?.Skipped.RemoveAll(sk => sk.Target == PulseSupervisor.Enterprise); // it is searched now, not "not searched"
            }

            if (plan.Targets.Count == 0)
            {
                // a chip asked for a source this person can't use or that has nothing for the question
                var none = new Conversation
                {
                    Type = "response",
                    Chunks = new AgentResponseBuilder().WithMarkdown(rerun?.Target == PulseSupervisor.Product
                        ? "No data product you can use covers this question."
                        : "That source isn't available to you for this question.").Build(),
                };
                session.Turns.Add((shown, "none"));
                await SaveTurnAsync(session, shown, none, plan.Title);
                return none;
            }

            // the web and search get a follow-up as a standalone question ("and what about Denver?" → "flight disruptions
            // today in Denver"), written from the earlier questions only: never a company figure
            var searchQuery = request.Query;
            string? searchedFor = null, webQuestion = null;
            if (followUp && plan.Targets.Any(t => t is PulseSupervisor.Web or PulseSupervisor.Enterprise))
            {
                searchQuery = await _supervisor.StandaloneAsync(request.Query, session.Turns.Select(t => t.Question).ToList(), ct);
                if (!string.Equals(searchQuery, request.Query, StringComparison.Ordinal))
                {
                    searchedFor = searchQuery;
                    await SendReasoningStep($"Searching for: {searchQuery}");
                }
            }
            // the web gets a public question: "Is our on-time rate better than the U.S. average?" means nothing to the
            // web ("which company is 'our'?"), so it is asked for the outside benchmark only, never a company figure
            var webQuery = searchQuery;
            if (plan.Targets.Contains(PulseSupervisor.Web) && PulseFanOut.NeedsWebRewrite(searchQuery))
            {
                webQuery = await _supervisor.WebQuestionAsync(searchQuery, plan.ProductName, ct);
                if (!string.Equals(webQuery, searchQuery, StringComparison.Ordinal))
                {
                    webQuestion = webQuery;
                    await SendReasoningStep($"Searching the web for: {webQuery}");
                }
            }
            // what every company source must respect: data that doesn't reach today, a product the person can't use
            var notes = new List<string>();
            if (coverageNote != null)
                notes.Add($"{coverageNote} Every company source (dashboards, KPIs, reports, files) reads the same recorded data: never suggest one of them for live, current or up-to-date figures.");
            if (lockedBest != null)
                notes.Add("A data product covers this question but this person can't use its data: never tell them to query or explore a data product for it; say some company data isn't available to them.");
            var searchNotes = notes.Count > 0 ? string.Join("\n", notes) : null;
            var searchRequest = new HubSearchRequest { SessionId = request.SessionId, Query = searchQuery, Mode = request.Mode, ThreadId = request.ThreadId, Research = request.Research, CertifiedOnly = request.CertifiedOnly, Connectors = request.Connectors };

            var labels = plan.Targets.Select(t => PulseSupervisor.Label(t, plan.ProductName)).ToList();
            await SendReasoningStep(plan.Broadcast
                ? $"Asking {string.Join(" + ", labels)} at the same time{(string.IsNullOrWhiteSpace(plan.Reason) ? "" : $": {plan.Reason}")}"
                : $"Routing to {labels[0]}{(string.IsNullOrWhiteSpace(plan.Reason) ? "" : $": {plan.Reason}")}");

            var route = new ConversationRoute
            {
                Targets = plan.Targets.ToList(),
                Reason = plan.Reason,
                Product = plan.ProductId is long pid ? new RouteProduct { Id = pid.ToString(), Name = plan.ProductName } : null,
                Skipped = fan?.Skipped.Count > 0
                    ? fan.Skipped.Where(sk => sk.Target != PulseSupervisor.Web || Can("pulseiqWeb"))
                        .Select(sk => new RouteSkipped { Target = sk.Target, Reason = sk.Reason, Prompt = PulseFanOut.RerunPrompt(sk.Target, request.Query) }).ToList()
                    : null,
            };
            route.SearchedFor = searchedFor;
            route.WebQuestion = webQuestion;
            var routeText = PulseSupervisor.HistoryRoute(plan.Targets, plan.ProductId?.ToString(), plan.ProductName);

            Conversation answer;
            if (!plan.Broadcast && plan.Targets[0] == PulseSupervisor.Product)
            {
                // the product's own analyst; it saves the turn to the chat's thread itself
                var last = session.Turns.LastOrDefault();
                var restored = followUp && plan.ProductId is long productId
                    ? ValuePulse.Backend.API.Service.FollowUpContext.RestoredQuestion(last.Question, last.Route, productId, plan.ProductName)
                    : null;
                answer = await ExecuteSourceAgent(ProductRequest(request, plan, session.ThreadId, productCoverageNote), restoredQuestion: restored)
                         ?? CreateErrorResponse("The data product did not answer.");
                lock (_steps) route.Steps = _steps.ToList();
                answer.Route = route;
                // its data doesn't reach the asked day: say so above its figures
                var extra = coverageNote != null ? new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = CoverageHtml(coverageNote) } } : null;
                if (extra != null) { answer.Chunks ??= new(); answer.Chunks.InsertRange(0, extra); }
                if (!string.IsNullOrEmpty(answer.ThreadId))
                {
                    session.ThreadId = answer.ThreadId;
                    await StampRouteAsync(answer.ThreadId, route, extra);
                }
                session.Turns.Add((shown, routeText));
                await AuditSourcesAsync(request, route, session.ThreadId, plan.Title ?? shown, fan);
                return answer;
            }

            if (!plan.Broadcast && plan.Targets[0] == PulseSupervisor.General)
                answer = await ExecuteGeneralAsync(request.Query, session, ct);
            else if (!plan.Broadcast && plan.Targets[0] == PulseSupervisor.Connectors)
                answer = await ExecuteConnectorsAsync(request.Query, session, apps, ct);
            else if (!plan.Broadcast && plan.Targets[0] == PulseSupervisor.Decisions)
                answer = new Conversation { Type = "response", Chunks = (await DecisionsAnswerAsync(request.Query, session.Turns.Select(t => t.Question).ToList(), ct)).Chunks };
            else if (!plan.Broadcast)
                answer = plan.Targets[0] == PulseSupervisor.Web
                    ? await ExecuteWebSearch(new HubSearchRequest { SessionId = searchRequest.SessionId, Query = webQuery, Mode = searchRequest.Mode, ThreadId = searchRequest.ThreadId, Research = searchRequest.Research, CertifiedOnly = searchRequest.CertifiedOnly, Connectors = searchRequest.Connectors })
                    : await ExecuteEnterpriseSearch(searchRequest, searchNotes);
            else
            {
                var b = await BroadcastAsync(request, plan, fan?.WebFirst == true, coverageNote, ct, searchQuery, searchNotes, webQuery, productCoverageNote);
                answer = b.Answer;
                if (b.Empty.Count > 0) route.Empty = b.Empty;
                // one headline for the whole combined answer (the product's chart title stays in "Your data")
                route.Headline = b.Headline ?? plan.Title;
                // a source that ran out of time can be asked again on its own
                foreach (var late in b.TimedOut)
                {
                    route.Skipped ??= new();
                    route.Skipped.Add(new RouteSkipped { Target = late, Reason = "took too long this time", Prompt = PulseFanOut.RerunPrompt(late, request.Query) });
                }
            }

            // a product the person can see in the catalog but whose data they can't use yet: say so, and how to get it
            var locked = await LockedProductsNamedAsync(request.Query, ct);
            // (enterprise search may already have put the note above its part: never twice)
            var hasNote = answer.Chunks?.Any(c => c is FormatHtmlDto h && (h.Data ?? "").Contains("data-access-needed") && !(h.Data ?? "").Contains("data-coverage-note")) == true;
            if (lockedBest is { } lb && locked.All(l => l.Id != lb.Id) && !hasNote)
            {
                // the question is about a product they can't use: its name and Request data access only when they may
                // find it in the catalog; otherwise the generic note that names nothing
                answer.Chunks ??= new List<FormatCompoundBaseDto>();
                using var noteScope = _scopes.CreateScope();
                var note = await NoAccessNoteAsync(noteScope.ServiceProvider, _currentUser.CompanyId, _currentUser.UserId, lb.Name != null ? lb.Id : null, lb.Name, ct);
                answer.Chunks.Insert(0, new FormatHtmlDto { Data = note });
            }
            if (locked.Count > 0 && !hasNote)
            {
                answer.Chunks ??= new List<FormatCompoundBaseDto>();
                // a product they already asked for gets the "waiting for <owner>" note, not a second Request access
                using var lockedScope = _scopes.CreateScope();
                var parts = new List<string>();
                foreach (var p in locked)
                {
                    var waiting = await NoAccessNoteAsync(lockedScope.ServiceProvider, _currentUser.CompanyId, _currentUser.UserId, p.Id, p.Name, ct);
                    parts.Add(waiting.Contains("/access/requests\"") ? waiting
                        : $"<div data-access-needed><i class=\"vp:i-[hugeicons--lock-key]\"></i><div><b>You can see {System.Net.WebUtility.HtmlEncode(p.Name)}, but not its data yet</b>"
                          + "<small>Its owner decides who can ask questions about its data. Request access, and once it's approved PulseIQ can answer from it.</small></div>"
                          + $"<a class=\"vp:btn vp:btn-sm vp:btn-primary\" href=\"/access/requests?new={p.Id}\">Request access</a></div>");
                }
                var html = string.Join("", parts);
                answer.Chunks.Insert(Math.Min(1, answer.Chunks.Count), new FormatHtmlDto { Data = html });
            }

            lock (_steps) route.Steps = _steps.ToList();
            answer.Route = route;
            session.Turns.Add((shown, routeText));
            await SaveTurnAsync(session, shown, answer, plan.Title);
            await AuditSourcesAsync(request, route, session.ThreadId, plan.Title ?? shown, fan);
            return answer;
        }

        /// <summary>A creative / general request: the model's own answer, no sources.</summary>
        private async Task<Conversation> ExecuteGeneralAsync(string query, PulseSupervisor.AutoSession session, CancellationToken ct)
        {
            await SendReasoningStep("Answering from general knowledge (no company data or web needed)...");
            var text = await _supervisor.GeneralAnswerAsync(query, session.Turns.Select(t => t.Question).ToList(), ct);
            return new Conversation
            {
                Type = "response",
                Chunks = new AgentResponseBuilder().WithMarkdown(text ?? "I couldn't come up with an answer this time. Try asking again.").Build(),
            };
        }

        /// <summary>
        /// The product a data question is really about, when this person can't ask PulseIQ about it (best word match among
        /// the company's products, and better than any product they can use). Name only when they may find it in the catalog.
        /// </summary>
        private async Task<(long Id, string? Name)?> LockedBestProductAsync(string query, ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator access,
            System.Security.Claims.ClaimsPrincipal user, CancellationToken ct)
        {
            try
            {
                using var quiet = ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog.Quiet(); // checking isn't an access
                var all = await _context.Products.AsNoTracking()
                    .Where(p => p.CompanyId == _currentUser.CompanyId && (p.Status == null || p.Status.ToLower() != "archived"))
                    .Select(p => new { p.Id, p.Name, p.Note, p.ChatContext }).Take(200).ToListAsync(ct);
                // what each product covers includes its business concepts (a "cancellations" question matches the
                // Flight and Disruptions concepts of a product whose description never says "cancellation")
                var concepts = await ConceptTextAsync(all.Select(p => p.Id).ToList());
                var usable = new List<(long, string)>();
                var locked = new List<(long, string)>();
                foreach (var p in all)
                {
                    var text = $"{p.Name} {p.ChatContext} {p.Note} {concepts.GetValueOrDefault(p.Id.ToString())}";
                    if (await access.HasProductPermissionAsync(p.Id, "productAIChat", user, ct)) usable.Add((p.Id, text));
                    else locked.Add((p.Id, text));
                }
                if (PulseFanOut.BestLockedProduct(query, usable, locked) is not long id) return null;
                var findable = await access.HasProductPermissionAsync(id, "productDetailsRead", user, ct) || await access.HasProductPermissionAsync(id, "productsList", user, ct);
                return (id, findable ? all.First(p => p.Id == id).Name : null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: locked-product check skipped: {ex.Message}");
                return null;
            }
        }

        /// <summary>Per product id: its ontology concepts' labels, keywords and synonyms (one text; empty when unavailable).</summary>
        private async Task<Dictionary<string, string>> ConceptTextAsync(List<long> productIds)
        {
            try
            {
                if (productIds.Count == 0) return new();
                var rows = await _arangoGraphService.QueryAsync<ConceptText>(
                    @"FOR o IN OntologyConcept FILTER TO_STRING(o.productId) IN @ids
                        COLLECT p = TO_STRING(o.productId) INTO g = CONCAT_SEPARATOR(' ', o.label, o.keywords, o.synonyms, LEFT(o.description, 300))
                        RETURN { P: p, T: LEFT(CONCAT_SEPARATOR(' ', g), 6000) }",
                    new Dictionary<string, object> { ["ids"] = productIds.Select(i => i.ToString()).ToList() });
                return rows.Where(r => r.P != null).GroupBy(r => r.P!).ToDictionary(g => g.Key, g => string.Join(" ", g.Select(r => r.T)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: product concepts unavailable for the access check: {ex.Message}");
                return new();
            }
        }

        private sealed class ConceptText
        {
            public string? P { get; set; }
            public string? T { get; set; }
        }

        /// <summary>
        /// The "you don't have access" state: for a product the person can find, its name and Request data access; for
        /// one they can't, only "Some company data isn't available to you" (no name, title, snippet or number).
        /// </summary>
        /// <param name="pendingFor">set when the person already asked for this product's data and the request is still
        /// pending: who decides it (the product's owner; empty when unknown). The note then says it's waiting and links to
        /// their requests instead of offering a second request (the same state as GET /access/data/state).</param>
        public static string NoAccessHtml(long? productId, string? productName, string? pendingFor = null) => productId is long id && !string.IsNullOrWhiteSpace(productName)
            ? pendingFor != null
                ? $"<div data-access-needed><i class=\"vp:i-[hugeicons--lock-key]\"></i><div><b>You don't have access to {System.Net.WebUtility.HtmlEncode(productName)}'s data yet</b>"
                  + $"<small>Your access request is waiting for {(string.IsNullOrWhiteSpace(pendingFor) ? "the data product's owner" : System.Net.WebUtility.HtmlEncode(pendingFor))}. Once it's approved PulseIQ can answer from it.</small></div>"
                  + "<a class=\"vp:btn vp:btn-sm vp:btn-ghost\" href=\"/access/requests\">View my requests</a></div>"
                : $"<div data-access-needed><i class=\"vp:i-[hugeicons--lock-key]\"></i><div><b>You don't have access to {System.Net.WebUtility.HtmlEncode(productName)}'s data</b>"
              + "<small>Its owner decides who can ask questions about its data. Request access, and once it's approved PulseIQ can answer from it.</small></div>"
              + $"<a class=\"vp:btn vp:btn-sm vp:btn-primary\" href=\"/access/requests?new={id}\">Request data access</a></div>"
            : "<div data-access-needed><i class=\"vp:i-[hugeicons--lock-key]\"></i><div><b>Some company data isn't available to you</b>"
              + "<small>PulseIQ answers only from the data you have access to. Ask your admin if you need more.</small></div></div>";

        /// <summary>
        /// The no-access note for a product, aware of the person's own pending request for it (DataAccessRequests.StateAsync's
        /// rule: their newest pending "access" workflow for the product), so it never offers Request data access twice.
        /// </summary>
        private static async Task<string> NoAccessNoteAsync(IServiceProvider sp, long companyId, long userId, long? productId, string? productName, CancellationToken ct)
        {
            if (productId is not long id || string.IsNullOrWhiteSpace(productName)) return NoAccessHtml(productId, productName);
            try
            {
                var db = sp.GetRequiredService<AppDbContext>();
                var pending = await db.Workflows.AsNoTracking()
                    .AnyAsync(w => w.CompanyId == companyId && w.Type == "access" && w.OwnerId == userId && w.ProductId == id && w.Status == "pending", ct);
                if (!pending) return NoAccessHtml(id, productName);
                var owner = await db.Products.AsNoTracking().Where(p => p.Id == id && p.CompanyId == companyId)
                    .Select(p => p.Owner != null ? p.Owner.Name : null).FirstOrDefaultAsync(ct);
                return NoAccessHtml(id, productName, owner ?? "");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: pending-request check skipped: {ex.Message}");
                return NoAccessHtml(id, productName);
            }
        }

        /// <summary>An @product question about now: the product answers alone, with a plain note when its data doesn't reach today.</summary>
        private async Task<Conversation> ExecutePinnedSourceAsync(HubSearchRequest request)
        {
            var answer = await ExecuteSourceAgent(request);
            try
            {
                if (answer == null || answer.Type != "response" || request.Source?.From?.ToLowerInvariant() != "product"
                    || !long.TryParse(request.Source.Entity, out var productId) || IsSilentProductIntroductionRequest(request)
                    || !PulseFanOut.Read(request.Query).TimeBound || answer.Chunks?.Any(c => c is FormatHtmlDto h && (h.Data ?? "").Contains("data-access-needed")) == true)
                    return answer!;
                using var scope = _scopes.CreateScope();
                var coverage = await scope.ServiceProvider.GetRequiredService<ProductCoverageService>().GetAsync(productId, Context.ConnectionAborted);
                var name = await _context.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.Name).FirstOrDefaultAsync();
                if (PulseFanOut.CoverageNote(name, coverage, DateTime.UtcNow, true) is not { } note) return answer;
                var lead = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = CoverageHtml(note) } };
                answer.Chunks ??= new();
                answer.Chunks.InsertRange(0, lead);
                if (!string.IsNullOrEmpty(answer.ThreadId)) await StampRouteAsync(answer.ThreadId, null, lead);
            }
            catch (Exception ex) { Console.Error.WriteLine($"PulseIQ coverage note failed: {ex.Message}"); }
            return answer!;
        }

        /// <summary>The note that the product's data doesn't reach the asked period (above its figures).</summary>
        public static string CoverageHtml(string note) =>
            $"<div data-access-needed data-coverage-note><i class=\"vp:i-[hugeicons--calendar-03]\"></i><div><b>Not today's data</b><small>{System.Net.WebUtility.HtmlEncode(note)}</small></div></div>";

        /// <summary>
        /// The audit log records which sources answered, which were skipped (and why) and which found nothing, on the
        /// chat's thread, named by its title (the audit page shows the name, not an id).
        /// </summary>
        private async Task AuditSourcesAsync(HubSearchRequest request, ConversationRoute route, string? threadId = null, string? threadName = null, PulseFanOut.Decision? fan = null)
        {
            try
            {
                var detail = SourcesAuditDetail(route, threadName);
                await Context.GetHttpContext()!.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog>()
                    .WriteAsync(_currentUser.CompanyId, "Chat", threadId ?? request.ThreadId ?? request.SessionId ?? "-", _currentUser.UserId, "chat.sources", true, "auto",
                        detail: detail, collapse: false);
            }
            catch { /* auditing never blocks an answer */ }
        }

        /// <summary>
        /// The chat.sources detail: {"_name": thread title, "asked": "...", "skipped": "...", "foundNothing": "..."}. The
        /// leading _name is what the audit page shows as the resource.
        /// </summary>
        public static string SourcesAuditDetail(ConversationRoute route, string? threadName)
        {
            // a skipped product has no id or name (none was chosen): just "Data product", never "(product )"
            static string L(string t, ConversationRoute r) => t == PulseSupervisor.Product && !string.IsNullOrWhiteSpace(r.Product?.Id)
                ? $"{PulseSupervisor.Label(t, r.Product?.Name)} (product {r.Product?.Id})"
                : PulseSupervisor.Label(t);
            var d = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(threadName)) d["_name"] = PulseSupervisor.Clip(threadName, 120);
            d["asked"] = string.Join(", ", route.Targets.Select(t => L(t, route)));
            if (route.Skipped?.Count > 0) d["skipped"] = string.Join("; ", route.Skipped.Select(s => $"{L(s.Target, route)}: {s.Reason}"));
            if (route.Empty?.Count > 0) d["foundNothing"] = string.Join(", ", route.Empty.Select(t => L(t, route)));
            if (!string.IsNullOrWhiteSpace(route.Reason)) d["why"] = PulseSupervisor.Clip(route.Reason, 160);
            return System.Text.Json.JsonSerializer.Serialize(d, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }

        /// <summary>Products named in the question that the person can see (catalog) but can't ask about (no AI chat on their data).</summary>
        private async Task<List<(long Id, string Name)>> LockedProductsNamedAsync(string query, CancellationToken ct)
        {
            try
            {
                var q = (query ?? "").ToLowerInvariant();
                var named = (await _context.Products.AsNoTracking()
                        .Where(p => p.CompanyId == _currentUser.CompanyId && (p.Status == null || p.Status.ToLower() != "archived"))
                        .Select(p => new { p.Id, p.Name }).ToListAsync(ct))
                    .Where(p => !string.IsNullOrWhiteSpace(p.Name) && p.Name.Length >= 4 && q.Contains(p.Name.ToLowerInvariant()))
                    .OrderByDescending(p => p.Name.Length).Take(3).ToList();
                if (named.Count == 0) return new();
                using var scope = _scopes.CreateScope();
                var access = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
                var result = new List<(long, string)>();
                foreach (var p in named)
                    if (await access.HasProductPermissionAsync(p.Id, "productDetailsRead", Context.User!, ct) && !await access.HasProductPermissionAsync(p.Id, "productAIChat", Context.User!, ct))
                        result.Add((p.Id, p.Name));
                return result;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: access hint skipped: {ex.Message}");
                return new();
            }
        }

        /// <summary>DecisionIQ scenarios the caller can open, one line each, for the supervisor (empty when there are none).</summary>
        private async Task<List<string>> DecisionCatalogAsync(CancellationToken ct)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var agent = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqAgent>();
                var access = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
                var user = Context.User!;
                return await agent.CatalogAsync(id => access.HasProductPermissionAsync(id, "productOntologyRead", user, ct), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"PulseIQ: DecisionIQ catalog unavailable: {ex.Message}");
                return new List<string>();
            }
        }

        /// <summary>DecisionIQ answers: scenario runs explained from their stored results; what-ifs open in DecisionIQ to review and run.</summary>
        private async Task<(List<FormatCompoundBaseDto> Chunks, string Summary)> DecisionsAnswerAsync(string query, List<string> history, CancellationToken ct)
        {
            var started = DateTime.UtcNow;
            using var scope = _scopes.CreateScope();
            var agent = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqAgent>();
            var access = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
            var user = Context.User!;
            var a = await agent.AnswerAsync(query, history, id => access.HasProductPermissionAsync(id, "productOntologyRead", user, ct), m => SendReasoningStep(m), ct);
            var chunks = new List<FormatCompoundBaseDto>
            {
                new FormatHtmlDto { Data = AnswerComposer.Header(a.Title, new List<AnswerSource>(), "DecisionIQ" + (a.Used.Count > 0 ? " · " + string.Join(", ", a.Used) : ""), (DateTime.UtcNow - started).TotalSeconds) },
                new FormatMarkdownDto { Data = AnswerComposer.Render(a.Markdown, new List<AnswerSource>()) },
            };
            if (a.WhatIf is { } wi)
                chunks.Add(new FormatHtmlDto
                {
                    Data = $"<div data-whatif><i class=\"vp:i-[hugeicons--test-tube-01]\"></i><div><b>What-if ready to review</b><small>{System.Net.WebUtility.HtmlEncode(wi.Changes)} · nothing runs until you press Run in DecisionIQ</small></div>"
                        + $"<a class=\"vp:btn vp:btn-sm vp:btn-primary\" href=\"{System.Net.WebUtility.HtmlEncode(wi.Url)}\">{System.Net.WebUtility.HtmlEncode(wi.Label)}</a></div>",
                });
            if (a.Links.Count > 0)
                chunks.Add(new FormatButtonsDto
                {
                    Justify = "left",
                    Data = a.Links.DistinctBy(l => l.Label).Select(l => new FormatButtonsDto.ButtonItem { Html = l.Label, Action = new ResponseActionDto { Type = "navigate", Value = l.Url, Reference = l.Url } }).ToList(),
                });
            if (a.Next.Count > 0)
                chunks.Add(new FormatButtonsDto
                {
                    Justify = "left",
                    Data = a.Next.Select(q => new FormatButtonsDto.ButtonItem { Html = q, Action = new ResponseActionDto { Type = "followup", Prompt = q, Reference = q } }).ToList(),
                });
            return (chunks, a.Markdown);
        }

        /// <summary>The person's connected apps answer (Gmail, Drive, Calendar, Microsoft 365, MCP servers).</summary>
        private async Task<Conversation> ExecuteConnectorsAsync(string query, PulseSupervisor.AutoSession session, List<UserConnectorDB> apps, CancellationToken ct)
        {
            var started = DateTime.UtcNow;
            var a = await _connectorAgent.AnswerAsync(query, session.Turns.Select(t => t.Question).ToList(), apps, s => SendReasoningStep(s), ct);
            return new Conversation { Type = "response", Chunks = ConnectorChunks(a, started) };
        }

        /// <summary>a connectors answer in the shared look: header (title, apps read, sources), body with citation pills</summary>
        private static List<FormatCompoundBaseDto> ConnectorChunks(ValuePulse.Backend.API.Services.Connectors.ConnectorAnswer a, DateTime started)
        {
            var sources = a.Sources.DistinctBy(s => s.Url).Take(20).Select((s, i) =>
            {
                var host = Uri.TryCreate(s.Url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "";
                return new AnswerSource { N = i + 1, Url = s.Url, Host = host, Site = AnswerComposer.NiceSite(host), Title = s.Title };
            }).ToList();
            // the model sometimes ends with its own {"sources": [...]} block: the header already lists sources
            var md = ValuePulse.Backend.API.Services.Connectors.ConnectorAgent.StripJsonTail(a.Markdown);
            string? title = null;
            var first = Regex.Match(md, @"^#\s+(.+)$", RegexOptions.Multiline);
            if (first.Success && first.Index < 5) { title = first.Groups[1].Value.Trim(); md = md[(first.Index + first.Length)..].Trim(); }
            var wrote = a.Wrote.Distinct().ToList();
            var apps = a.Used.Select(u => u.Split(" · ")[0]).Distinct().Where(x => !wrote.Contains(x)).ToList();
            var kind = wrote.Count > 0 ? "Updated " + string.Join(", ", wrote) + (apps.Count > 0 ? " · read " + string.Join(", ", apps) : "")
                : apps.Count > 0 ? "Read " + string.Join(", ", apps) : "Your apps";
            var chunks = new List<FormatCompoundBaseDto>
            {
                new FormatHtmlDto { Data = AnswerComposer.Header(title, sources, kind, (DateTime.UtcNow - started).TotalSeconds) },
                new FormatMarkdownDto { Data = AnswerComposer.Render(md, sources) },
            };
            // the messages, emails, files and meetings themselves, as cards; then what to ask next
            if (a.Items.Count > 0) chunks.Add(new FormatHtmlDto { Data = ValuePulse.Backend.API.Services.Connectors.ConnectorAgent.ItemsHtml(a.Items, DateTime.UtcNow) });
            if (a.Next.Count > 0)
                chunks.Add(new FormatButtonsDto
                {
                    Justify = "left",
                    Data = a.Next.Select(q => new FormatButtonsDto.ButtonItem { Html = q, Action = new ResponseActionDto { Type = "followup", Prompt = q, Reference = q } }).ToList(),
                });
            return chunks;
        }

        /// <param name="note">what the analyst must know about the other sources (appended to its question; broadcasts only)</param>
        private static HubSearchRequest ProductRequest(HubSearchRequest request, PulseSupervisor.Plan plan, string? threadId, string? note = null) => new()
        {
            // one analyst context per product inside this chat (its own SQL history and follow-ups)
            SessionId = $"{request.SessionId}~p{plan.ProductId}",
            Query = string.IsNullOrWhiteSpace(note) ? request.Query : $"{request.Query}\n\n({note})",
            Mode = SearchMode.Source,
            Source = new SourceRequest { From = "product", Entity = plan.ProductId.ToString() },
            Research = request.Research,
            CertifiedOnly = request.CertifiedOnly,
            ThreadId = threadId,
        };

        /// <summary>
        /// The sources run in parallel (search agents in their own scopes); each one's finish is streamed as a step, so
        /// nobody waits in silence for the slowest. The answer reads in sections: your data, your files and knowledge,
        /// the web (the web first for a question about the world now), then "Putting it together". Empty sections are
        /// left out; a source that runs past its time limit is reported so it can be asked again on its own.
        /// </summary>
        /// <param name="searchQuery">what the web and enterprise search get: a follow-up as a standalone question</param>
        /// <param name="searchNotes">what enterprise search's answer must respect (coverage, a product the person can't use)</param>
        private async Task<(Conversation Answer, List<string> Empty, List<string> TimedOut, string? Headline)> BroadcastAsync(HubSearchRequest request, PulseSupervisor.Plan plan, bool webFirst, string? coverageNote,
            CancellationToken ct, string? searchQuery = null, string? searchNotes = null, string? webQuery = null, string? productCoverageNote = null)
        {
            searchQuery ??= request.Query;
            webQuery ??= searchQuery;
            // the web answers the outside part (benchmarks, industry figures): the product's analyst answers only with
            // the company's own figures and never says "the data has no U.S. benchmark"
            var productNote = plan.Targets.Contains(PulseSupervisor.Web) ? PulseFanOut.ProductNoteWithWeb : null;
            // a question about now whose data stops earlier: the analyst answers for the whole period the data covers
            // (never filters to today's date, which has no rows, and never calls a recorded day "today")
            if (coverageNote != null)
                productNote = $"{productCoverageNote ?? PulseFanOut.ProductNoteOutOfCoverage} {productNote}".Trim();
            var companyId = _currentUser.CompanyId;
            var userId = _currentUser.UserId;
            async Task<(string Target, string Label, string Summary, List<FormatCompoundBaseDto> Chunks, string? Note, bool TimedOut)> Run(string target)
            {
                var label = PulseSupervisor.Label(target, plan.ProductName);
                try
                {
                    if (target == PulseSupervisor.Connectors)
                    {
                        using var scope = _scopes.CreateScope();
                        var agent = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Connectors.ConnectorAgent>();
                        var apps = await agent.ConnectedAsync(request.Connectors, ct);
                        var startedApps = DateTime.UtcNow;
                        var a = await agent.AnswerAsync(request.Query, new List<string>(), apps, s => SendReasoningStep(s), ct);
                        return (target, label, a.Markdown, ConnectorChunks(a, startedApps), null, false);
                    }
                    if (target == PulseSupervisor.Decisions)
                    {
                        var d = await DecisionsAnswerAsync(request.Query, new List<string>(), ct);
                        return (target, label, d.Summary, d.Chunks, null, false);
                    }
                    if (target == PulseSupervisor.Product)
                    {
                        // a follow-up ("and what about Denver?") reaches the analyst as the standalone question too
                        var asked = string.Equals(searchQuery, request.Query, StringComparison.Ordinal) ? request : new HubSearchRequest { SessionId = request.SessionId, Query = searchQuery, Research = request.Research, CertifiedOnly = request.CertifiedOnly, Connectors = request.Connectors };
                        var c = await ExecuteSourceAgent(ProductRequest(asked, plan, null, productNote), persist: false);
                        var chunks = c?.Chunks ?? new List<FormatCompoundBaseDto>();
                        return (target, label, PulseSupervisor.TextOf(chunks), chunks, null, false);
                    }
                    // the web gets the person's question only: never company data from the other sources
                    var b = await SearchBranchAsync(target == PulseSupervisor.Web, target == PulseSupervisor.Web ? webQuery : searchQuery, companyId, userId, ct, target == PulseSupervisor.Web ? null : searchNotes);
                    // nothing matched: no "Nothing ... matches" section inside the combined answer, the chip says it instead
                    if (b.Empty) return (target, label, "", new List<FormatCompoundBaseDto>(), $"{label} found nothing for this question.", false);
                    // an answer written from documents reads as that answer (quotes, then the documents it used), not as
                    // bare result cards: the section shows the text, then the compact sources
                    if (b.FromDocuments && !string.IsNullOrWhiteSpace(b.Summary))
                    {
                        var withText = new List<FormatCompoundBaseDto>(b.Chunks);
                        withText.Insert(b.LockedNote ? 1 : 0, new FormatMarkdownDto { Data = b.Summary });
                        return (target, label, b.Summary, withText, null, false);
                    }
                    return (target, label, b.Summary ?? PulseSupervisor.TextOf(b.Chunks), b.Chunks,
                        b.Chunks.Count == 0 ? $"{label} found nothing for this question." : null, false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.Error.WriteLine($"PulseIQ broadcast: {target} failed: {ex.Message}");
                    return (target, label, "", new List<FormatCompoundBaseDto>(), $"{label} could not answer.", false);
                }
            }
            async Task<(string Target, string Label, string Summary, List<FormatCompoundBaseDto> Chunks, string? Note, bool TimedOut)> WithLimit(string target)
            {
                // the data product may run a long analysis (deep research); searches answer in seconds
                var limit = target == PulseSupervisor.Product ? TimeSpan.FromSeconds(request.Research ? 420 : 240) : TimeSpan.FromSeconds(100);
                var work = Run(target);
                var finished = await Task.WhenAny(work, Task.Delay(limit, ct));
                if (finished == work) return await work;
                var label = PulseSupervisor.Label(target, plan.ProductName);
                return (target, label, "", new List<FormatCompoundBaseDto>(), $"{label} took too long.", true);
            }

            var pending = plan.Targets.Select(WithLimit).ToList();
            var results = new List<(string Target, string Label, string Summary, List<FormatCompoundBaseDto> Chunks, string? Note, bool TimedOut)>();
            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending);
                pending.Remove(done);
                var r = await done;
                results.Add(r);
                await SendReasoningStep(r.Chunks.Count > 0
                    ? $"{PulseFanOut.SectionTitle(PulseFanOut.Section(r.Target))}: {r.Label} answered" + (pending.Count > 0 ? $" ({pending.Count} still working)" : "")
                    : r.TimedOut ? $"{r.Label} took too long; you can ask it again on its own" : $"{r.Label} found nothing");
            }

            await SendReasoningStep("Putting it together...");
            var answered = results.Where(r => r.Chunks.Count > 0).ToList();
            var synthesis = answered.Count > 1 || coverageNote != null
                ? await _supervisor.SynthesizeWithTitleAsync(request.Query,
                    PulseFanOut.Order(answered.Select(r => r.Target), webFirst)
                        .Select(t => answered.First(r => r.Target == t))
                        .Select(r => (PulseFanOut.SectionTitle(PulseFanOut.Section(r.Target)) + " · " + r.Label, r.Summary)).ToList(),
                    ct, coverageNote, webFirst)
                : (null, null);
            // "[Web]" / "[Acme Air Operations 360]" become source pills that link to their section
            var merged = PulseFanOut.SourcePills(synthesis.Body,
                answered.GroupBy(r => r.Label).ToDictionary(g => g.Key, g => g.First().Target));

            var builder = new AgentResponseBuilder();
            if (coverageNote != null) builder.WithHtml(CoverageHtml(coverageNote));
            foreach (var section in PulseFanOut.Sections(results.Select(r => (r.Target, r.Chunks.Count > 0)), webFirst))
            {
                var inSection = PulseFanOut.Order(answered.Where(r => PulseFanOut.Section(r.Target) == section).Select(r => r.Target), webFirst)
                    .Select(t => answered.First(r => r.Target == t)).ToList();
                var headTarget = section == PulseFanOut.DataSection ? PulseSupervisor.Product : section == PulseFanOut.KnowledgeSection ? PulseSupervisor.Enterprise : PulseSupervisor.Web;
                var title = PulseFanOut.SectionTitle(section) + (inSection.Count == 1 && section == PulseFanOut.DataSection ? $" · {inSection[0].Label}" : "");
                builder.WithHtml($"<h4 data-answer-part data-target=\"{headTarget}\" data-section=\"{section}\">{System.Net.WebUtility.HtmlEncode(title)}</h4>");
                foreach (var r in inSection)
                {
                    if (inSection.Count > 1) builder.WithHtml($"<p data-answer-from><b>From {System.Net.WebUtility.HtmlEncode(r.Label)}</b></p>");
                    builder.AddChunks(r.Chunks);
                }
            }
            if (!string.IsNullOrWhiteSpace(merged))
            {
                builder.WithHtml("<h4 data-answer-part data-target=\"synthesis\" data-section=\"together\">Putting it together</h4>");
                builder.WithMarkdown(merged);
            }
            if (answered.Count == 0)
                builder.WithHtml($"<p data-search-empty>{System.Net.WebUtility.HtmlEncode("None of the sources found anything for this question.")}</p>");
            return (new Conversation { Type = "response", Chunks = builder.Build() },
                results.Where(r => r.Chunks.Count == 0 && !r.TimedOut).Select(r => r.Target).ToList(),
                results.Where(r => r.TimedOut).Select(r => r.Target).ToList(),
                synthesis.Title);
        }

        /// <summary>The web findings as one composed answer: title, date and sources, citations, story thumbnails.</summary>
        private async Task<Conversation?> ComposeWebAsync(string query, List<ValuePulse.Backend.Connectors.VectorDB.UniversalSearchDocument> docs, DateTime started)
        {
            await SendReasoningStep($"Reading {docs.Sum(d => d.AdditionalPayload.TryGetValue("source_urls", out var u) && u is System.Text.Json.JsonElement a && a.ValueKind == System.Text.Json.JsonValueKind.Array ? a.GetArrayLength() : 0)} sources and writing the answer...");
            var c = await _composer.ComposeWebAsync(query, docs, Context.ConnectionAborted);
            if (c == null) return null;
            var chunks = new List<FormatCompoundBaseDto>
            {
                new FormatHtmlDto { Data = AnswerComposer.Header(c.Value.Title, c.Value.Sources, "Searched the web", (DateTime.UtcNow - started).TotalSeconds) },
                new FormatMarkdownDto { Data = c.Value.Body },
            };
            return new Conversation { Type = "response", Chunks = chunks };
        }

        private sealed class SearchBranch
        {
            /// <summary>nothing matched: the chunks are only the "Nothing ... matches" note</summary>
            public bool Empty { get; set; }
            /// <summary>the answer was written from documents (its chunks are the compact sources it used)</summary>
            public bool FromDocuments { get; set; }
            /// <summary>its chunks start with the "no access" note for a data product the question is about</summary>
            public bool LockedNote { get; set; }
            public string? Summary { get; set; }
            public List<FormatCompoundBaseDto> Chunks { get; set; } = new();
        }

        private async Task<SearchBranch> SearchBranchAsync(bool web, string query, long companyId, long userId, CancellationToken ct, string? notes = null)
        {
            using var scope = _scopes.CreateScope();
            var sp = scope.ServiceProvider;
            var router = sp.GetRequiredService<AiOrchestratorService>();
            RouterDecision? decision = null;
            List<ValuePulse.Backend.Connectors.VectorDB.UniversalSearchDocument> docs;
            if (web)
            {
                var started = DateTime.UtcNow;
                var raw = await sp.GetRequiredService<ExternalSearchService>().SearchRawAsync(query);
                if (raw.Any(r => !string.IsNullOrWhiteSpace(r.Url)) && await sp.GetRequiredService<AnswerComposer>().ComposeRawAsync(query, raw, ct) is { } d)
                    return new SearchBranch
                    {
                        Summary = Regex.Replace(d.Body, "<[^>]+>", ""),
                        Chunks = new List<FormatCompoundBaseDto>
                        {
                            new FormatHtmlDto { Data = AnswerComposer.Header(d.Title, d.Sources, "Searched the web", (DateTime.UtcNow - started).TotalSeconds) },
                            new FormatMarkdownDto { Data = d.Body },
                        },
                    };
                docs = await sp.GetRequiredService<ExternalSearchService>().ExecuteWebSearchAsync(query, null);
                if (docs.Count > 0 && await sp.GetRequiredService<AnswerComposer>().ComposeWebAsync(query, docs, ct) is { } c)
                    return new SearchBranch
                    {
                        Summary = Regex.Replace(c.Body, "<[^>]+>", ""),
                        Chunks = new List<FormatCompoundBaseDto>
                        {
                            new FormatHtmlDto { Data = AnswerComposer.Header(c.Title, c.Sources, "Searched the web", (DateTime.UtcNow - started).TotalSeconds) },
                            new FormatMarkdownDto { Data = c.Body },
                        },
                    };
            }
            else
                return await EnterpriseAsync(sp, router, sp.GetRequiredService<InternalSearchService>(), query, companyId, userId, Context.User, ct, notes);
            if (docs == null || docs.Count == 0) return new SearchBranch();
            var summary = await router.SummarizeSearchResultsAsync(query, web, decision, docs, ct);
            var chunks = await sp.GetRequiredService<SearchResultsHydrator>().HydrateAndFormatAsync(docs, decision?.SearchQuery ?? query);
            return new SearchBranch { Summary = summary, Chunks = chunks ?? new List<FormatCompoundBaseDto>() };
        }

        /// <summary>Enterprise / web answers asked from the PulseIQ page are saved to the user's threads too.</summary>
        private async Task<Conversation> KeepAsync(HubSearchRequest request, Conversation answer, string target)
        {
            if (!request.Keep || answer == null || answer.Type == "error") return answer;
            var session = PulseSupervisor.SessionFor(request.SessionId);
            if (!string.IsNullOrEmpty(request.ThreadId) && session.ThreadId == null) session.ThreadId = request.ThreadId;
            session.Turns.Add((request.Query, target));
            await SaveTurnAsync(session, request.Query, answer, PulseSupervisor.Clip(request.Query, 60));
            return answer;
        }

        /// <summary>Appends the question and answer to the chat's thread (a new thread on the first turn).</summary>
        private async Task SaveTurnAsync(PulseSupervisor.AutoSession session, string question, Conversation answer, string? title)
        {
            if (answer == null || answer.Type == "error") return;
            try
            {
                var now = DateTime.UtcNow;
                var prompt = new Conversation
                {
                    Type = "prompt",
                    Created = now,
                    Chunks = new List<FormatCompoundBaseDto> { new FormatMarkdownDto { Data = question } },
                };
                answer.Created ??= now;
                ThreadVertex? existing = null;
                if (!string.IsNullOrEmpty(session.ThreadId))
                {
                    existing = await _arangoGraphService.GetVertexByKeyAsync<ThreadVertex>("Threads", session.ThreadId);
                    if (existing != null && (existing.CompanyId != _currentUser.CompanyId || existing.OwnerId != _currentUser.UserId))
                        existing = null;
                }
                if (existing != null)
                {
                    existing.Conversations ??= new List<Conversation>();
                    existing.Conversations.Add(prompt);
                    existing.Conversations.Add(answer);
                    existing.Updated = now;
                    await _arangoGraphService.UpdateVertexAsync("Threads", session.ThreadId, existing);
                }
                else
                {
                    var key = Guid.NewGuid().ToString();
                    await _arangoGraphService.UpsertVertexAsync("Threads", key, new ThreadVertex
                    {
                        Key = key,
                        Name = string.IsNullOrWhiteSpace(title) ? PulseSupervisor.Clip(question, 60) : title.Trim(),
                        Note = "",
                        Created = now,
                        Updated = now,
                        OwnerId = _currentUser.UserId,
                        CompanyId = _currentUser.CompanyId,
                        Conversations = new List<Conversation> { prompt, answer },
                    });
                    session.ThreadId = key;
                }
                answer.ThreadId = session.ThreadId;
            }
            catch (Exception ex)
            {
                // the answer is shown even if saving fails
                Console.Error.WriteLine($"Saving the PulseIQ thread failed: {ex.Message}");
            }
        }

        /// <summary>The product's analyst saved its answer before the route was known: add it, so a reopened chat keeps its route.</summary>
        private async Task StampRouteAsync(string threadId, ConversationRoute? route, List<FormatCompoundBaseDto>? leading = null)
        {
            try
            {
                var thread = await _arangoGraphService.GetVertexByKeyAsync<ThreadVertex>("Threads", threadId);
                var last = thread?.Conversations?.LastOrDefault(c => c.Type == "response");
                if (thread == null || last == null || thread.CompanyId != _currentUser.CompanyId) return;
                if (route != null) last.Route = route;
                // notes shown above the answer (the data doesn't reach the asked day) are kept with it
                if (leading?.Count > 0) { last.Chunks ??= new(); last.Chunks.InsertRange(0, leading); }
                await _arangoGraphService.UpdateVertexAsync("Threads", threadId, thread);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Saving the PulseIQ route failed: {ex.Message}");
            }
        }

        /// <summary>
        /// The thread to continue: the person's own one as is; a chat shared with them is copied into a thread of
        /// their own first (the owner's thread never changes); null when they can't see it.
        /// </summary>
        private async Task<string?> OwnThreadAsync(string threadId)
        {
            try
            {
                var thread = await _arangoGraphService.GetVertexByKeyAsync<ThreadVertex>("Threads", threadId);
                if (thread == null || !thread.CanView(_currentUser.UserId, _currentUser.CompanyId)) return null;
                if (thread.OwnerId == _currentUser.UserId) return threadId;
                var key = Guid.NewGuid().ToString();
                var now = DateTime.UtcNow;
                await _arangoGraphService.UpsertVertexAsync("Threads", key, new ThreadVertex
                {
                    Key = key,
                    Name = thread.Name,
                    Note = thread.Note ?? "",
                    Created = now,
                    Updated = now,
                    OwnerId = _currentUser.UserId,
                    CompanyId = _currentUser.CompanyId,
                    Conversations = thread.Conversations?.ToList() ?? new List<Conversation>(),
                    CopiedFrom = threadId,
                });
                return key;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Continuing a shared PulseIQ chat failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>A reopened thread: its earlier questions (and where they went) so follow-ups keep their route.</summary>
        private async Task LoadThreadTurnsAsync(PulseSupervisor.AutoSession session)
        {
            if (session.HistoryLoaded || string.IsNullOrEmpty(session.ThreadId)) return;
            session.HistoryLoaded = true;
            try
            {
                var thread = await _arangoGraphService.GetVertexByKeyAsync<ThreadVertex>("Threads", session.ThreadId);
                if (thread?.Conversations == null || thread.CompanyId != _currentUser.CompanyId) return;
                string? q = null;
                foreach (var c in thread.Conversations)
                {
                    if (c.Type == "prompt") q = c.Html ?? PulseSupervisor.TextOf(c.Chunks);
                    else if (c.Type == "response" && q != null)
                    {
                        var r = c.Route?.Targets?.Count > 0
                            ? PulseSupervisor.HistoryRoute(c.Route.Targets, c.Route.Product?.Id, c.Route.Product?.Name)
                            : ValuePulse.Backend.API.Service.FollowUpContext.UnroutedTurn;
                        session.Turns.Add((q, r));
                        q = null;
                    }
                }
            }
            catch { /* history is a hint only */ }
        }

        private static Task UpdateHistoryInContext(OrchestrationContext context, OrchestrationResult result)
        {
            if (result.Success && result.Output is Conversation conversation)
            {
                var assistantResponse = conversation.Modalities
                    .FirstOrDefault(m => m.Type == "html")?.Data?.ToString()
                    ?? "I have completed your request.";

                context.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
            }

            return Task.CompletedTask;
        }

        public static bool IsSilentProductIntroductionRequest(HubSearchRequest request)
        {
            if (request == null || request.Mode != SearchMode.Source || request.Source == null)
                return false;
            if (!string.Equals(request.Source.From, "product", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.IsNullOrWhiteSpace(request.Query))
                return false;
            if (!string.Equals(request.Query.Trim(), SilentProductIntroQuery, StringComparison.Ordinal))
                return false;
            return long.TryParse(request.Source.Entity, out _);
        }

        /// <summary>
        /// Same KPI + introduction payload as AgentHub <c>SendKpiCardsAsync</c>, as a <see cref="Conversation"/>.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (DateTime At, List<KPIVertex> Kpis)> KpiPool = new();

        internal static async Task<Conversation> BuildProductIntroductionConversationAsync(
            AppDbContext context,
            ArangoGraphService arangoGraphService,
            ISessionManager sessionManager,
            string connectionId,
            long productId)
        {
            var product = await context.Products
                .Include(p => p.Connection)
                .Include(p => p.Company)
                .FirstOrDefaultAsync(p => p.Id == productId);

            if (product == null)
            {
                return new Conversation
                {
                    Type = "error",
                    Chunks = new AgentResponseBuilder().WithHtml("Product not found.").Build()
                };
            }

            // the product's KPI pool changes rarely: keep it 10 minutes (the 3 shown are still picked fresh each time)
            var kpis = KpiPool.TryGetValue(productId, out var pooled) && pooled.At > DateTime.UtcNow.AddMinutes(-10)
                ? pooled.Kpis
                : (KpiPool[productId] = (DateTime.UtcNow, await CollectKpisForProductAsync(context, arangoGraphService, product))).Kpis;
            return await ComposeIntroductionConversationAsync(sessionManager, connectionId, kpis, product, arangoGraphService);
        }

        private static async Task<List<KPIVertex>> CollectKpisForProductAsync(
            AppDbContext context,
            ArangoGraphService arango,
            ProductDB product)
        {
            var kit = product.Kit?.ToLower() ?? "";
            if (kit == "asset")
            {
                var repo = RepoDetailBuilder(product);
                if (repo?.Type?.ToLower() != "table")
                    return new List<KPIVertex>();

                var tableId = repo.Id.Split('/')[1];
                return (await arango.GetTopKpisByAnyIdAsync(tableId, repo.Type, 20))?.ToList() ?? new List<KPIVertex>();
            }

            if (kit == "360")
            {
                var assetIds = product.Assets;
                if (assetIds == null || !assetIds.Any())
                    return new List<KPIVertex>();

                var assets = await context.Products
                    .Where(p => assetIds.Contains(p.Id))
                    .Include(p => p.Connection)
                    .ToListAsync();

                var repos = assets.Select(RepoDetailBuilder).ToList();

                var repoTasks = repos
                    .Where(r => r != null && r.Type?.ToLower() == "table")
                    .Select(async r =>
                    {
                        var tableVertex = await arango.GetTableByIdAsync(r.Id);
                        var tableId = r.Id.Split('/')[1];
                        var kpis = await arango.GetTopKpisByAnyIdAsync(tableId, r.Type, 10);
                        foreach (var kpi in kpis)
                        {
                            var tableName = tableVertex?.FullName?.Replace("'", "") ?? string.Empty;
                            kpi.Summary = $"For table {tableName}";
                        }

                        return kpis;
                    });

                var repoKpiResults = await Task.WhenAll(repoTasks);

                // the whole pool: the introduction picks 3 at random each time
                return repoKpiResults
                    .SelectMany(x => x)
                    .DistinctBy(k => k.Id)
                    .ToList();
            }

            return new List<KPIVertex>();
        }

        private static RepositoryDetails? RepoDetailBuilder(ProductDB p)
        {
            if (string.IsNullOrEmpty(p.RepositoryId)) return null;
            var repoId = "Table/" + p.RepositoryId;
            return new RepositoryDetails { Id = repoId, Type = "table" };
        }

        private static async Task<Conversation> ComposeIntroductionConversationAsync(
            ISessionManager sessionManager,
            string connectionId,
            IEnumerable<KPIVertex> kpis,
            ProductDB? product,
            ArangoGraphService arangoGraphService)
        {
            var responseBuilder = new AgentResponseBuilder();
            var selectedKpis = kpis?
                .Where(kpi => kpi != null)
                .DistinctBy(kpi => kpi.Id)
                .OrderBy(_ => Guid.NewGuid())
                .Take(3)
                .ToList() ?? new List<KPIVertex>();

            if (selectedKpis.Any())
            {
                await sessionManager.CacheInitialKpisAsync(connectionId, selectedKpis.Select(k => new CachedKpi
                {
                    Title = k.Title,
                    Description = k.Description,
                    Sql = k.Sql,
                    TableId = k.TableId
                }));
            }

            if (product != null)
            {
                var (introSymbol, introColor) = await ResolveIntroductionVisualsAsync(product, arangoGraphService);
                responseBuilder.WithIntroduction(
                    title: SanitizeText(product.Name),
                    sub: BuildIntroductionSubtitle(product),
                    symbol: introSymbol,
                    color: introColor);
            }

            if (selectedKpis.Any())
            {
                responseBuilder.AddChunks(new[]
                {
                    new FormatCardsDto
                    {
                        Title = "Suggested questions",
                        Symbol = "vp:i-[mdi--menu]",
                        Color = "oklch(0.82 0.189 84.429)",
                        Data = selectedKpis.Select(kpi =>
                        {
                            var safeTitle = WebUtility.HtmlEncode(kpi.Title ?? string.Empty);
                            var safeDescription = WebUtility.HtmlEncode(kpi.Description ?? string.Empty);

                            return new FormatCardsDto.CardItem
                            {
                                Html = $"<b>{safeTitle}</b><br><p style=\"font-size: 0.875em; margin-top: 8px; opacity:80%;\">{safeDescription}</p>",
                                Symbol = string.IsNullOrWhiteSpace(kpi.Icon) ? "vp:i-[mdi--chart-box-outline]" : kpi.Icon,
                                Color = string.IsNullOrWhiteSpace(kpi.Color) ? "oklch(0.7 0.165 254.624)" : kpi.Color,
                                Style = "light",
                                Action = new ResponseActionDto
                                {
                                    Type = "follow",
                                    Prompt = kpi.Title,
                                    Reference = kpi.Id
                                }
                            };
                        }).ToList()
                    }
                });
            }
            else
            {
                var infoCard = new FormatCardsDto.CardItem
                {
                    Html = "There are no precomputed KPIs for this product or its repositories. You can ask me questions instead.",
                    Symbol = "vp:i-[mdi--information-outline]",
                    Color = "oklch(0.72 0.12 221.723)",
                    Style = "light",
                    Action = new ResponseActionDto
                    {
                        Type = "follow",
                        Prompt = "What can you do?",
                        Reference = Guid.NewGuid().ToString()
                    }
                };

                responseBuilder.AddChunks(new[]
                {
                    new FormatCardsDto
                    {
                        Title = "Suggested questions",
                        Symbol = "vp:i-[mdi--menu]",
                        Color = "oklch(0.82 0.189 84.429)",
                        Data = new List<FormatCardsDto.CardItem> { infoCard }
                    }
                });
            }

            return new Conversation
            {
                Type = "response",
                Chunks = responseBuilder.Build()
            };
        }

        private static async Task<(string Symbol, string Color)> ResolveIntroductionVisualsAsync(ProductDB product, ArangoGraphService arango)
        {
            var dept = ResolveDepartment(product);

            if (string.Equals(product.Kit, "asset", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(product.RepositoryId))
            {
                var tableVertexId = product.RepositoryId.StartsWith("Table/", StringComparison.OrdinalIgnoreCase)
                    ? product.RepositoryId
                    : "Table/" + product.RepositoryId;
                var table = await arango.GetTableByIdAsync(tableVertexId);

                string? symbol = null;
                string? color = null;
                if (table != null)
                {
                    if (!string.IsNullOrWhiteSpace(table.Icon))
                        symbol = table.Icon;
                    if (!string.IsNullOrWhiteSpace(table.Color))
                        color = table.Color;
                }

                if (string.IsNullOrEmpty(symbol) && !string.IsNullOrWhiteSpace(dept?.Symbol))
                    symbol = dept.Symbol;
                if (string.IsNullOrEmpty(color) && !string.IsNullOrWhiteSpace(dept?.Color))
                    color = dept.Color;

                if (string.IsNullOrEmpty(symbol))
                    symbol = "vp:i-[mdi--basket-unfill]";
                if (string.IsNullOrEmpty(color))
                    color = "oklch(0.76 0.177 163.223)";

                return (symbol, color);
            }

            string? sym = !string.IsNullOrWhiteSpace(dept?.Symbol) ? dept.Symbol : null;
            string? col = !string.IsNullOrWhiteSpace(dept?.Color) ? dept.Color : null;

            if (string.IsNullOrEmpty(sym))
            {
                sym = product.Kit?.ToLower() == "360"
                    ? "vp:i-[mdi--view-grid-outline]"
                    : "vp:i-[mdi--basket-unfill]";
            }

            if (string.IsNullOrEmpty(col))
            {
                col = product.Kit?.ToLower() == "360"
                    ? "oklch(0.72 0.163 215.221)"
                    : "oklch(0.76 0.177 163.223)";
            }

            return (sym, col);
        }

        private static Department? ResolveDepartment(ProductDB product)
        {
            if (string.IsNullOrEmpty(product.Department)) return null;
            return product.Company?.Departments?.FirstOrDefault(d => d.Id == product.Department);
        }

        private static string BuildIntroductionSubtitle(ProductDB product)
        {
            var productContext = SanitizeText(product.ChatContext);
            if (!string.IsNullOrWhiteSpace(productContext))
                return productContext;

            var productNote = SanitizeText(product.Note);
            if (!string.IsNullOrWhiteSpace(productNote))
                return productNote;

            return product.Kit?.ToLower() == "360"
                ? "Ask questions across your connected assets, explore cross-domain KPIs, and investigate performance from one place."
                : "Ask questions about this product, explore the connected dataset, and investigate the KPIs suggested below.";
        }

        private static string SanitizeText(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            return input.Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        /// <summary>Work mode: each reasoning step also updates the panel's progress (the data product's analysis steps)</summary>
        private Func<string, Task>? _onStep;

        // the hub's own steps of this answer (kept with the saved route, so a reopened chat shows "Searching for: …")
        private readonly List<string> _steps = new();

        private async Task SendReasoningStep(string message)
        {
            lock (_steps) { if (_steps.Count < 24 && !_steps.Contains(message)) _steps.Add(message); }
            if (_onStep != null) { try { await _onStep(message); } catch { /* progress only */ } }
            var thought = new ReasoningEvent
            {
                Type = "thought",
                Steps = new List<ReasoningStep>
                {
                    new ReasoningStep
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Title = message,
                        Flag = "system_status",
                        Status = "working",
                        Created = DateTime.UtcNow,
                        Items = new List<ReasoningItem>()
                    }
                }
            };

            await Clients.Caller.SendAsync("ReceiveReasoningStep", thought);
        }

        private static Conversation Refused(Conversation answer)
        {
            answer.AuditResult = "denied";
            return answer;
        }

        private Conversation CreateErrorResponse(string message)
        {
            return new Conversation
            {
                Type = "error",
                Chunks = new AgentResponseBuilder().WithHtml(message).Build()
            };
        }
    }

    public enum SearchMode
    {
        Source = 0,      
        Enterprise = 1, 
        Web = 2,
        /// <summary>PulseIQ's supervisor picks the agents (data product, enterprise, web) per question</summary>
        Auto = 3
    }

    public class HubSearchRequest
    {
        /// <summary>The chat's "Certified sources only" toggle (the company default can force it on or off).</summary>
        public bool? CertifiedOnly { get; set; }
        public string SessionId { get; set; }
        public string Query { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public SearchMode Mode { get; set; }

        
        public SourceRequest Source { get; set; }

        public string ParentContextId { get; set; }

        /// <summary>Deep research (product chats): a planned, multi-step analysis with a cited report.</summary>
        public bool Research { get; set; }

        /// <summary>the saved thread to continue (reopened from the PulseIQ sidebar)</summary>
        public string ThreadId { get; set; }

        /// <summary>save enterprise / web answers to the user's threads (the PulseIQ page)</summary>
        public bool Keep { get; set; }

        /// <summary>connected apps picked in the chat (the question goes to them)</summary>
        public List<long> Connectors { get; set; }

        /// <summary>Work mode: auto | slides | document | pdf (a deliverable instead of an answer)</summary>
        public string Work { get; set; }
    }
}
