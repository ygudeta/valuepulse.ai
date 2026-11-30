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
                return CreateErrorResponse("You don't have access to PulseIQ yet. Ask an admin to add it to your role or team.");
            if (request.Mode == SearchMode.Web && !Can("pulseiqWeb"))
                request.Mode = SearchMode.Enterprise;
            if (!Can("pulseiqConnectors")) request.Connectors = null;

            try
            {
                // a chat shared with this person continues in their own copy
                if (!string.IsNullOrEmpty(request.ThreadId)) request.ThreadId = await OwnThreadAsync(request.ThreadId);
                // Work: a researched deck or report instead of a chat answer
                if (!string.IsNullOrEmpty(request.Work))
                    return await ExecuteWorkAsync(request);
                switch (request.Mode)
                {
                    case SearchMode.Auto:
                        return await ExecuteAuto(request);

                    case SearchMode.Web:
                        return await KeepAsync(request, await ExecuteWebSearch(request), PulseSupervisor.Web);

                    case SearchMode.Enterprise:
                        return await KeepAsync(request, await ExecuteEnterpriseSearch(request), PulseSupervisor.Enterprise);

                    case SearchMode.Source:
                        return await ExecuteSourceAgent(request);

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

        private async Task<Conversation> ExecuteEnterpriseSearch(HubSearchRequest request)
        {
            await SendReasoningStep("Searching data products, dashboards, KPIs, tables and documents...");
            var b = await EnterpriseAsync(_aiRouter, _internalSearch, request.Query, _currentUser.CompanyId, _currentUser.UserId, Context.ConnectionAborted);
            var builder = new AgentResponseBuilder();
            if (!string.IsNullOrWhiteSpace(b.Summary)) builder.WithMarkdown(b.Summary, title: "At a glance");
            builder.AddChunks(b.Chunks);
            return new Conversation { Type = "response", Chunks = builder.Build() };
        }

        /// <summary>
        /// Enterprise search: the topic words from the question, matched in every kind of source (products, dashboards,
        /// KPIs, tables and columns, concepts, saved queries, documents), summarized, and shown grouped by kind.
        /// </summary>
        private static async Task<SearchBranch> EnterpriseAsync(AiOrchestratorService router, InternalSearchService search, string query, long companyId, long userId, CancellationToken ct)
        {
            var decision = await router.RouteQueryAsync(query);
            // the question's own words are always searched (the router may move one of them into a context field);
            // the router's rewrite only when the question has no searchable words
            var own = $"{query} {decision.ContextEntityName}".Trim();
            var topic = InternalSearchService.SearchTerms(own).Count + InternalSearchService.TypeHints(own).Count > 0 ? own : decision.SearchQuery ?? query;
            var everything = await search.SearchEverythingAsync(topic, decision.FocusEntities, companyId, userId, ct);
            // the router's words found nothing: try the question's own words
            if (everything.Total == 0 && !string.Equals(topic, query, StringComparison.OrdinalIgnoreCase))
                everything = await search.SearchEverythingAsync(query, decision.FocusEntities, companyId, userId, ct);
            if (everything.Total == 0)
            {
                var words = string.Join(" ", InternalSearchService.SearchTerms(topic).Concat(InternalSearchService.TypeHints(topic)));
                return new SearchBranch
                {
                    Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = $"<p data-search-empty>Nothing in the data products, dashboards, KPIs, tables or documents matches <b>{System.Net.WebUtility.HtmlEncode(words)}</b>. Try other words, or ask with Auto so a data product can answer from the data.</p>" } },
                };
            }
            var summary = await router.SummarizeSearchResultsAsync(query, isWebSearch: false, decision, EverythingRenderer.ForSummary(everything), ct);
            return new SearchBranch { Summary = summary, Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = EverythingRenderer.Render(everything) } } };
        }

        /// <param name="persist">false when the answer is one part of a broadcast (the merged answer is saved instead)</param>
        private async Task<Conversation> ExecuteSourceAgent(HubSearchRequest request, bool persist = true)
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
                    return CreateErrorResponse("You don't have access to PulseIQ on this data product. Ask its owner for access.");
            }
            else if (string.Equals(request.Source.From, "repository", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(request.Source.Entity))
            {
                using var guardScope = _scopes.CreateScope();
                var tables = guardScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>();
                if (await tables.DenyReasonAsync(request.Source.Entity, "repositoryQuery", Context.User!) is { } why) return CreateErrorResponse(why);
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
            var cachedKpi = request.Research ? null : await _sessionManager.GetCachedKpiAsync(Context.ConnectionId, request.Query);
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
            if (!context.ConversationHistory.Any() || context.ConversationHistory.Last().Content != request.Query)
            {
                context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Query });
            }
            // the Deep research switch in the chat input (product chats)
            context.Mode = request.Research ? "research" : null;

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
                    await DecisionCatalogAsync(ct), id => access.HasProductPermissionAsync(id, "productAIChat", user, ct));
            }
            // no web search permission: the web never answers (company search instead)
            if (!Can("pulseiqWeb") && plan.Targets.Contains(PulseSupervisor.Web))
            {
                plan.Targets.Remove(PulseSupervisor.Web);
                if (plan.Targets.Count == 0) plan.Targets.Add(PulseSupervisor.Enterprise);
            }
            var labels = plan.Targets.Select(t => PulseSupervisor.Label(t, plan.ProductName)).ToList();
            await SendReasoningStep(plan.Broadcast
                ? $"Asking {string.Join(" + ", labels)} at the same time{(string.IsNullOrWhiteSpace(plan.Reason) ? "" : $": {plan.Reason}")}"
                : $"Routing to {labels[0]}{(string.IsNullOrWhiteSpace(plan.Reason) ? "" : $": {plan.Reason}")}");

            var route = new ConversationRoute
            {
                Targets = plan.Targets.ToList(),
                Reason = plan.Reason,
                Product = plan.ProductId is long pid ? new RouteProduct { Id = pid.ToString(), Name = plan.ProductName } : null,
            };
            var routeText = PulseSupervisor.HistoryRoute(plan.Targets, plan.ProductId?.ToString(), plan.ProductName);

            Conversation answer;
            if (!plan.Broadcast && plan.Targets[0] == PulseSupervisor.Product)
            {
                // the product's own analyst; it saves the turn to the chat's thread itself
                answer = await ExecuteSourceAgent(ProductRequest(request, plan, session.ThreadId)) ?? CreateErrorResponse("The data product did not answer.");
                answer.Route = route;
                if (!string.IsNullOrEmpty(answer.ThreadId))
                {
                    session.ThreadId = answer.ThreadId;
                    await StampRouteAsync(answer.ThreadId, route);
                }
                session.Turns.Add((request.Query, routeText));
                return answer;
            }

            if (!plan.Broadcast && plan.Targets[0] == PulseSupervisor.Connectors)
                answer = await ExecuteConnectorsAsync(request.Query, session, apps, ct);
            else if (!plan.Broadcast && plan.Targets[0] == PulseSupervisor.Decisions)
                answer = new Conversation { Type = "response", Chunks = (await DecisionsAnswerAsync(request.Query, session.Turns.Select(t => t.Question).ToList(), ct)).Chunks };
            else if (!plan.Broadcast)
                answer = plan.Targets[0] == PulseSupervisor.Web ? await ExecuteWebSearch(request) : await ExecuteEnterpriseSearch(request);
            else
                answer = await BroadcastAsync(request, plan, ct);

            // a product the person can see in the catalog but whose data they can't use yet: say so, and how to get it
            var locked = await LockedProductsNamedAsync(request.Query, ct);
            if (locked.Count > 0)
            {
                answer.Chunks ??= new List<FormatCompoundBaseDto>();
                var html = string.Join("", locked.Select(p =>
                    $"<div data-access-needed><i class=\"vp:i-[hugeicons--lock-key]\"></i><div><b>You can see {System.Net.WebUtility.HtmlEncode(p.Name)}, but not its data yet</b>"
                    + "<small>Its owner decides who can ask questions about its data. Request access, and once it's approved PulseIQ can answer from it.</small></div>"
                    + $"<a class=\"vp:btn vp:btn-sm vp:btn-primary\" href=\"/access/requests?new={p.Id}\">Request access</a></div>"));
                answer.Chunks.Insert(Math.Min(1, answer.Chunks.Count), new FormatHtmlDto { Data = html });
            }

            answer.Route = route;
            session.Turns.Add((request.Query, routeText));
            await SaveTurnAsync(session, request.Query, answer, plan.Title);
            return answer;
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

        private static HubSearchRequest ProductRequest(HubSearchRequest request, PulseSupervisor.Plan plan, string? threadId) => new()
        {
            // one analyst context per product inside this chat (its own SQL history and follow-ups)
            SessionId = $"{request.SessionId}~p{plan.ProductId}",
            Query = request.Query,
            Mode = SearchMode.Source,
            Source = new SourceRequest { From = "product", Entity = plan.ProductId.ToString() },
            Research = request.Research,
            ThreadId = threadId,
        };

        /// <summary>The agents run in parallel (search agents in their own scopes); their answers are merged into one.</summary>
        private async Task<Conversation> BroadcastAsync(HubSearchRequest request, PulseSupervisor.Plan plan, CancellationToken ct)
        {
            var companyId = _currentUser.CompanyId;
            var userId = _currentUser.UserId;
            var branches = plan.Targets.Select(async target =>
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
                        return (Target: target, Label: label, Summary: a.Markdown, Chunks: ConnectorChunks(a, startedApps), Note: (string?)null);
                    }
                    if (target == PulseSupervisor.Decisions)
                    {
                        var d = await DecisionsAnswerAsync(request.Query, new List<string>(), ct);
                        return (Target: target, Label: label, Summary: d.Summary, Chunks: d.Chunks, Note: (string?)null);
                    }
                    if (target == PulseSupervisor.Product)
                    {
                        var c = await ExecuteSourceAgent(ProductRequest(request, plan, null), persist: false);
                        var chunks = c?.Chunks ?? new List<FormatCompoundBaseDto>();
                        return (Target: target, Label: label, Summary: PulseSupervisor.TextOf(chunks), Chunks: chunks, Note: (string?)null);
                    }
                    var b = await SearchBranchAsync(target == PulseSupervisor.Web, request.Query, companyId, userId, ct);
                    return (Target: target, Label: label, Summary: b.Summary ?? PulseSupervisor.TextOf(b.Chunks), Chunks: b.Chunks,
                        Note: b.Chunks.Count == 0 ? $"{label} found nothing for this question." : null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.Error.WriteLine($"PulseIQ broadcast: {target} failed: {ex.Message}");
                    return (Target: target, Label: label, Summary: "", Chunks: new List<FormatCompoundBaseDto>(), Note: (string?)$"{label} could not answer ({ex.Message}).");
                }
            }).ToList();
            var results = await Task.WhenAll(branches);

            await SendReasoningStep("Combining the answers...");
            var merged = await _supervisor.SynthesizeAsync(request.Query,
                results.Select(r => (r.Label, string.IsNullOrWhiteSpace(r.Summary) ? (r.Note ?? "") : r.Summary)).ToList(), ct);

            var builder = new AgentResponseBuilder();
            if (!string.IsNullOrWhiteSpace(merged)) builder.WithMarkdown(merged, title: "At a glance");
            foreach (var r in results)
            {
                builder.WithHtml($"<h4 data-answer-part data-target=\"{r.Target}\">From {System.Net.WebUtility.HtmlEncode(r.Label)}</h4>"
                    + (r.Note != null ? $"<p data-search-empty>{System.Net.WebUtility.HtmlEncode(r.Note)}</p>" : ""));
                if (r.Chunks.Count > 0) builder.AddChunks(r.Chunks);
            }
            return new Conversation { Type = "response", Chunks = builder.Build() };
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
            public string? Summary { get; set; }
            public List<FormatCompoundBaseDto> Chunks { get; set; } = new();
        }

        private async Task<SearchBranch> SearchBranchAsync(bool web, string query, long companyId, long userId, CancellationToken ct)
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
                return await EnterpriseAsync(router, sp.GetRequiredService<InternalSearchService>(), query, companyId, userId, ct);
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
        private async Task StampRouteAsync(string threadId, ConversationRoute route)
        {
            try
            {
                var thread = await _arangoGraphService.GetVertexByKeyAsync<ThreadVertex>("Threads", threadId);
                var last = thread?.Conversations?.LastOrDefault(c => c.Type == "response");
                if (thread == null || last == null || thread.CompanyId != _currentUser.CompanyId) return;
                last.Route = route;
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
                            : "earlier answer";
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

        private async Task SendReasoningStep(string message)
        {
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
