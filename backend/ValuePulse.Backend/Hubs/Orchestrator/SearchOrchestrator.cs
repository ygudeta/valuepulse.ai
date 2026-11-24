using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Valuepulse.Backend.Agents.Session;
using ValuePulse.Backend.Models.API.Search;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.API.Service;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using global::ValuePulse.Backend.API.Hubs.Mapper;
using global::ValuePulse.Backend.API.Service;
using global::ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Hubs.Orchestrator
{

    public class SearchOrchestrator
    {
        private readonly AiOrchestratorService _aiRouter;
        private readonly InternalSearchService _internalSearch;
        private readonly ExternalSearchService _externalSearch;
        private readonly SearchResultsHydrator _hydrator;
        private readonly AgentOrchestrator _agentOrchestrator;
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoGraphService;
        private readonly ISessionManager _sessionManager;

        public SearchOrchestrator(
            AiOrchestratorService aiRouter,
            InternalSearchService internalSearch,
            ExternalSearchService externalSearch,
            SearchResultsHydrator hydrator,
            AgentOrchestrator agentOrchestrator,
            AppDbContext context,
            ArangoGraphService arangoGraphService,
            ISessionManager sessionManager)
        {
            _aiRouter = aiRouter;
            _internalSearch = internalSearch;
            _externalSearch = externalSearch;
            _hydrator = hydrator;
            _agentOrchestrator = agentOrchestrator;
            _context = context;
            _arangoGraphService = arangoGraphService;
            _sessionManager = sessionManager;
        }

        public async Task<Conversation> ProcessSearchAsync(HubSearchRequest request, OrchestrationContext context, string connectionId)
        {
            if (request.Mode == SearchMode.Web)
            {
                await context.ReportProgressAsync("Reasoning", "working", "Understanding your question...");
                var webDocs = await _externalSearch.ExecuteWebSearchAsync(request.Query, null);
                var builder = new AgentResponseBuilder();

                if (!webDocs.Any()) builder.WithHtml("I searched the web but couldn't find relevant information.");
                else
                {
                    await context.ReportProgressAsync("Reasoning", "working", "Summarizing results...");
                    var webSummary = await _aiRouter.SummarizeSearchResultsAsync(
                        request.Query,
                        isWebSearch: true,
                        decision: null,
                        webDocs,
                        CancellationToken.None);
                    if (!string.IsNullOrWhiteSpace(webSummary))
                        builder.WithMarkdown(webSummary, title: "At a glance");
                    builder.WithHtml($"I found <b>{webDocs.Count}</b> external insights.").AddChunks(await _hydrator.HydrateAndFormatAsync(webDocs));
                }

                return new Conversation { Type = "response", Chunks = builder.Build() };
            }

            if (request.Mode == SearchMode.Enterprise)
            {
                await context.ReportProgressAsync("Reasoning", "working", "Identifying relevant data...");
                var decision = await _aiRouter.RouteQueryAsync(request.Query);
                decision.Intent = SearchIntent.ContextualSearch;
                var rawDocs = await _internalSearch.ExecuteInternalSearchAsync(decision, context.TenantId, context.UserId);
                var builder = new AgentResponseBuilder();

                if (rawDocs == null || !rawDocs.Any()) builder.WithHtml($"I couldn't find any internal results matching <b>'{decision.SearchQuery}'</b>.");
                else
                {
                    await context.ReportProgressAsync("Reasoning", "working", "Summarizing results...");
                    var enterpriseSummary = await _aiRouter.SummarizeSearchResultsAsync(
                        request.Query,
                        isWebSearch: false,
                        decision,
                        rawDocs,
                        CancellationToken.None);
                    if (!string.IsNullOrWhiteSpace(enterpriseSummary))
                        builder.WithMarkdown(enterpriseSummary, title: "At a glance");
                    builder.WithHtml($"I found <b>{rawDocs.Count}</b> results.").AddChunks(await _hydrator.HydrateAndFormatAsync(rawDocs));
                }

                return new Conversation { Type = "response", Chunks = builder.Build() };
            }

            if (request.Mode == SearchMode.Source)
            {
                if (SearchHub.IsSilentProductIntroductionRequest(request)
                    && request.Source != null
                    && long.TryParse(request.Source.Entity, out var productId))
                {
                    return await SearchHub.BuildProductIntroductionConversationAsync(
                        _context, _arangoGraphService, _sessionManager, connectionId, productId);
                }

                context.Mode = request.Research ? "research" : null;
                var result = await _agentOrchestrator.ProcessAsync(context);
                return result.Output as Conversation;
            }

            throw new System.Exception("Invalid Search Mode.");
        }
    }

}
