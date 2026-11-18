using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OpenSearch.Client;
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
    public class SearchHub : Hub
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
            IServiceScopeFactory scopes)
        {
            _scopes = scopes;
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

        public async Task<Conversation> PerformSearch(HubSearchRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Query))
            {
                return CreateErrorResponse("Please enter a valid search query.");
            }

            try
            {
                switch (request.Mode)
                {
                    case SearchMode.Web:
                        return await ExecuteWebSearch(request);

                    case SearchMode.Enterprise:
                        return await ExecuteEnterpriseSearch(request);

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
            await SendReasoningStep("Understanding your question...");

            var webDocs = await _externalSearch.ExecuteWebSearchAsync(request.Query, null);
            var responseBuilder = new AgentResponseBuilder();

            if (!webDocs.Any())
            {
                responseBuilder.WithHtml("I searched the web but couldn't find relevant information.");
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

                responseBuilder.WithHtml($"I found <b>{webDocs.Count}</b> external insights for <b>'{request.Query}'</b>.");
                var chunks = await _hydrator.HydrateAndFormatAsync(webDocs);
                responseBuilder.AddChunks(chunks);
            }

            return new Conversation { Type = "response", Chunks = responseBuilder.Build() };
        }

        private async Task<Conversation> ExecuteEnterpriseSearch(HubSearchRequest request)
        {
            await SendReasoningStep("Analyzing query and searching Knowledge Base...");

            var decision = await _aiRouter.RouteQueryAsync(request.Query);
            decision.Intent = SearchIntent.ContextualSearch;

            var rawDocs = await _internalSearch.ExecuteInternalSearchAsync(decision, _currentUser.CompanyId, _currentUser.UserId);

            var responseBuilder = new AgentResponseBuilder();

            if (rawDocs == null || !rawDocs.Any())
            {
                responseBuilder.WithHtml($"I couldn't find any internal results matching <b>'{decision.SearchQuery}'</b>.");
            }
            else
            {
                await SendReasoningStep("Summarizing results...");
                var enterpriseSummary = await _aiRouter.SummarizeSearchResultsAsync(
                    request.Query,
                    isWebSearch: false,
                    decision,
                    rawDocs,
                    Context.ConnectionAborted);
                if (!string.IsNullOrWhiteSpace(enterpriseSummary))
                    responseBuilder.WithMarkdown(enterpriseSummary, title: "At a glance");

                responseBuilder.WithHtml($"I found <b>{rawDocs.Count}</b> results for <b>'{decision.SearchQuery}'</b>.");
                var chunks = await _hydrator.HydrateAndFormatAsync(rawDocs);
                responseBuilder.AddChunks(chunks);
            }

            return new Conversation { Type = "response", Chunks = responseBuilder.Build() };
        }

        private async Task<Conversation> ExecuteSourceAgent(HubSearchRequest request)
        {
            if (request.Source == null)
            {
                return CreateErrorResponse("Source details are required for Source Mode.");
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

            await _sessionManager.FinalizeRequestAsync(context, result, agentRequest);

            if (result.Success && result.Output is Conversation conversation)
            {
                var assistantResponse = conversation.Modalities
                   .FirstOrDefault(m => m.Type == "html")?.Data?.ToString() ?? "Done.";
                context.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
            }

            return result.Output as Conversation;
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

        private async Task SendReasoningStep(string message)
        {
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
        Web = 2          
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
    }
}
