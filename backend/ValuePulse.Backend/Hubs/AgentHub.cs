using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Graph;
using Microsoft.Extensions.Logging;
using global::ValuePulse.Backend.Connectors.SqLGlot;
using System.Text;
using ValuePulse.Backend.Models.API.Explorer;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;
using System.Threading;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using System.Collections.Concurrent;
using ValuePulse.Backend.Repository;
using Valuepulse.Backend.Agents.Tools.Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Agents.Sql;
using System.Text.Json;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.Graph;
using System.Text.Json.Serialization; // Needed for SqlDialectMapper
using System.Security.Claims;
using ValuePulse.Backend.API.Hubs.Model;
using ValuePulse.Backend.Models.API.Settings;
using Valuepulse.Backend.Agents.Agents.Dashboard;

namespace ValuePulse.Backend.API.Hubs
{
    [Authorize]
    public class AgentHub : Hub
    {
        private readonly AgentOrchestrator _orchestrator;
        private readonly ISessionManager _sessionManager;
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoGraphService;
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly ILogger<AgentHub> _logger;
        private readonly IReadOnlyDictionary<string, ITool> _tools; // For getting the right SQL repo in the helper
        private readonly SqlAgent _sqlAgent;
        private readonly KpiSuggestionTool _kpiSuggestionTool;
        private readonly SqlAssistantTool _sqlAssistantTool;


        private static readonly ConcurrentDictionary<string, bool> _kpiSentConnections = new();

        public AgentHub(
            AgentOrchestrator orchestrator,
            ISessionManager sessionManager,
            AppDbContext context,
            ArangoGraphService arangoGraphService,
            SqlGlotClient sqlGlotClient,
            ILogger<AgentHub> logger,
            ToolRegistry toolRegistry,
            SqlAgent sqlAgent,
            KpiSuggestionTool kpiSuggestionTool,
             SqlAssistantTool sqlAssistantTool)
        {
            _orchestrator = orchestrator;
            _sessionManager = sessionManager;
            _context = context;
            _arangoGraphService = arangoGraphService;
            _sqlGlotClient = sqlGlotClient;
            _logger = logger;
            _tools = toolRegistry.GetAllTools().ToDictionary(t => t.Name);
            _sqlAgent = sqlAgent;
            _kpiSuggestionTool = kpiSuggestionTool;
            _sqlAssistantTool = sqlAssistantTool;
        }

        /// <summary>
        /// Registers this connection in the session SignalR group (same pattern as SearchHub) so
        /// <see cref="OrchestrationContext.ReportProgressAsync"/> broadcasts reach the caller.
        /// </summary>
        private async Task JoinSessionGroupAndWireProgressAsync(OrchestrationContext context)
        {
            if (string.IsNullOrWhiteSpace(context.SessionId))
                return;

            await Groups.AddToGroupAsync(Context.ConnectionId, context.SessionId);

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

        public async Task<Conversation> ProcessUserMessage(UserMessageRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId))
            {
                return new Conversation { Type = "error", Modalities = new List<Modality> { new Modality { Type = "html", Data = "Session ID is missing." } } };
            }
            request.UserId ??= ResolveCurrentUserId();

            // =========================================================================
            // 🚀 FAST-LANE: PRE-COMPUTED KPI INTERCEPT
            // =========================================================================
            var cachedKpi = await _sessionManager.GetCachedKpiAsync(Context.ConnectionId, request.Message);
            if (cachedKpi != null)
            {
                // 1. Get fully initialized context (Loads metadata, semantics, connections)
                var kpiContext = await _sessionManager.GetActiveContextForRequestAsync(request, Context.ConnectionId);

                await JoinSessionGroupAndWireProgressAsync(kpiContext);

                // 2. Prep the Chat History & Intent
                kpiContext.Message = request.Message;
                kpiContext.ConversationHistory.Add(new ChatMessage { Role = "user", Content = $"Run KPI: {cachedKpi.Title}. Context: {cachedKpi.Description}" });
                kpiContext.PendingActionContext = null;
                kpiContext.ResolvedConceptLabels = new List<string>();
                kpiContext.AnswerBasis = null;

                await kpiContext.ReportProgressAsync("Understanding your question...", "working", null);
                await KpiFastLaneProgressHelper.ReportPreSqlOrchestrationParityAsync(kpiContext, cancellationToken: Context.ConnectionAborted);

                // 3. Bypass Router -> Go Straight to Execution & Visualization (SqlAgent reports "Executing query..." once)
                var agentOutput = await _sqlAgent.ExecuteDirectSqlAsync(cachedKpi.Title, cachedKpi.Sql, kpiContext);

                await _orchestrator.TryAttachLineageAsync(kpiContext, agentOutput,
                    string.IsNullOrWhiteSpace(cachedKpi.TableId) ? null : cachedKpi.TableId);

                // 4. Transform output into UI Conversation Chunks
                var finalResult = await _orchestrator.FinalizeOutput(agentOutput, kpiContext);

                // 5. Cleanup & Save State
                await UpdateHistoryInContext(kpiContext, finalResult);
                await _sessionManager.FinalizeRequestAsync(kpiContext, finalResult, request);

                return finalResult.Output as Conversation;
            }
            // =========================================================================
            // END FAST-LANE
            // =========================================================================

            // 1. Get the current state of the conversation.
            var context = await _sessionManager.GetActiveContextForRequestAsync(request, Context.ConnectionId);

            await JoinSessionGroupAndWireProgressAsync(context);

            // 2. Update the context with the new user message. State from previous turns is already loaded.
            context.Message = request.Message;
            context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Message });
            context.PendingActionContext = null; // State is now managed by the agent blueprints, not pending actions.
            context.ResolvedConceptLabels = new List<string>();
            context.AnswerBasis = null;
            context.Mode = string.IsNullOrWhiteSpace(request.Mode) ? null : request.Mode.Trim().ToLowerInvariant();
            context.FormattedHistoryForPrompt = FormatHistoryForPrompt(context.ConversationHistory);

            // 3. Invoke the orchestrator, which will now handle the entire agentic workflow.
            var result = await _orchestrator.ProcessAsync(context);

            // 4. Update the long-term history with the final assistant response.
            await UpdateHistoryInContext(context, result);

            // 5. Save the final state of the context.
            await _sessionManager.FinalizeRequestAsync(context, result, request); 
            // 6. Return the result to the client.
            return result.Output as Conversation;
        }

        private long? ResolveCurrentUserId()
        {
            var value = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return long.TryParse(value, out var userId) ? userId : null;
        }

        /// <summary>
        /// A simplified method to log the final, user-facing assistant message to the conversation history.
        /// This keeps the history clean for future LLM prompts.
        /// </summary>
        private Task UpdateHistoryInContext(OrchestrationContext context, OrchestrationResult result)
        {
            if (result.Success && result.Output is Conversation conversation)
            {
                // Find the main text response to log as the assistant's final message.
                var assistantResponse = conversation.Modalities
                    .FirstOrDefault(m => m.Type == "html")?.Data?.ToString()
                    ?? "I have completed your request.";

                context.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = assistantResponse });
            }
            // Errors are handled by the orchestrator; no need to log a failed response to history.
            return Task.CompletedTask;
        }


        public async Task<Conversation> ApplyFilter(FilterRequest filterRequest)
        {
            var userMessageRequest = new UserMessageRequest
            {
                SessionId = filterRequest.SessionId,
                ProductId = filterRequest.ProductId,
                TenantId = filterRequest.TenantId,
                ParentContextId = filterRequest.ParentContextId, // This correctly branches the conversation.
                Message = $"Regarding the previous result, apply a filter where '{filterRequest.ColumnName}' is '{filterRequest.Value}'."
            };

            return await ProcessUserMessage(userMessageRequest);
        }

        public async Task<Conversation> RequestDrillDown(DrilldownRequest drilldownRequest)
        {
            var userMessageRequest = new UserMessageRequest
            {
                SessionId = drilldownRequest.SessionId,
                ProductId = drilldownRequest.ProductId,
                TenantId = drilldownRequest.TenantId,
                ParentContextId = drilldownRequest.ParentContextId, // Correctly branches from the chart's context.
                Message = $"Drill down into the value '{drilldownRequest.DrilldownValue}' from the chart titled '{drilldownRequest.ChartTitle}'."
            };

            var context = await _sessionManager.GetActiveContextForRequestAsync(userMessageRequest, Context.ConnectionId);
            context.DrilldownInfo = new DrilldownContext
            {
                OriginalSql = drilldownRequest.OriginalSql,
                DrilldownField = drilldownRequest.DrilldownField,
                DrilldownValue = drilldownRequest.DrilldownValue,
                ChartTitle = drilldownRequest.ChartTitle
            };

            return await ProcessUserMessageWithContext(userMessageRequest, context);
        }

        private async Task<Conversation> ProcessUserMessageWithContext(UserMessageRequest request, OrchestrationContext context)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId))
            {
                return new Conversation { Type = "error", Modalities = new List<Modality> { new Modality { Type = "html", Data = "Session ID is missing." } } };
            }
            request.UserId ??= ResolveCurrentUserId();

            await JoinSessionGroupAndWireProgressAsync(context);

            context.Message = request.Message;
            if (context.ConversationHistory.All(m => m.Content != request.Message))
                context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Message });
            context.PendingActionContext = null;
            context.FormattedHistoryForPrompt = FormatHistoryForPrompt(context.ConversationHistory);

            var result = await _orchestrator.ProcessAsync(context);
            await UpdateHistoryInContext(context, result);
            await _sessionManager.FinalizeRequestAsync(context, result, request);
            return result.Output as Conversation;
        }

        public async Task<Conversation> ExecuteKpiQuery(string title, string kpiSql, string sessionId, long productId, long tenantId)
        {
            var request = new UserMessageRequest
            {
                SessionId = sessionId,
                ProductId = productId,
                TenantId = tenantId,
                // Use the title for a cleaner history message
                Message = $"Run KPI: {title}",
                ParentContextId = null
            };

            var context = await _sessionManager.GetActiveContextForRequestAsync(request, Context.ConnectionId);
            context.Message = request.Message;
            context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Message });
            context.PendingActionContext = null;

            await JoinSessionGroupAndWireProgressAsync(context);
            await context.ReportProgressAsync("Understanding your question...", "working", null);
            await KpiFastLaneProgressHelper.ReportPreSqlOrchestrationParityAsync(context, cancellationToken: Context.ConnectionAborted);

            // 1. Get the raw output from the agent (SqlAgent reports "Executing query..." once).
            var agentOutput = await _sqlAgent.ExecuteDirectSqlAsync(title, kpiSql, context);

            await _orchestrator.TryAttachLineageAsync(context, agentOutput, explicitTableKey: null);

            // 3. Now, pass the correctly structured OrchestrationResult to the finalizer.
            var finalResult = await _orchestrator.FinalizeOutput(agentOutput, context);

            // 4. The rest of the logic remains correct.
            await UpdateHistoryInContext(context, finalResult);
            await _sessionManager.FinalizeRequestAsync(context, finalResult, request);

            Console.WriteLine("Conversation" + JsonSerializer.Serialize(finalResult.Output as Conversation));

            // finalResult.Output is now guaranteed to be a Conversation object with the Chunks property.
            return finalResult.Output as Conversation;
        }

        public async Task<Conversation> AssistWithSql(SqlAssistRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.RepoId))
            {
                return new Conversation { Type = "error", Modalities = new List<Modality> { new Modality { Type = "html", Data = "Missing SessionId or RepoId" } } };
            }

            try
            {
                // 1. Initialize Context (Fast Lane)
                var context = await _sessionManager.InitializeRepoContextAsync(
                    request.SessionId,
                    request.RepoId,
                    request.CurrentSql,
                    Context.ConnectionId,
                    request.Source
                );

                await JoinSessionGroupAndWireProgressAsync(context);
                await context.ReportProgressAsync("Analyzing SQL structure and schema...", "working", null);

                // 2. Prepare Tool Parameters
                var toolParams = new Dictionary<string, object>
        {
            { "user_request", request.UserPrompt },
            { "current_sql", request.CurrentSql ?? context.SqlState.LastExecutedSql ?? "" }
        };

                // 3. Execute Tool Directly
                var result = await _sqlAssistantTool.ExecuteAsync(toolParams, context) as Valuepulse.Backend.Agents.Agents.Sql.SqlGenerationResult;
                if (result == null) throw new Exception("AI generation returned no result.");

                // 4. Update History & Persist State
                context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.UserPrompt });
                context.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = result.Explanation });
                context.SqlState.LastExecutedSql = result.Sql;
                var dummyRequest = new UserMessageRequest { SessionId = request.SessionId };
                await _sessionManager.FinalizeRequestAsync(context, new OrchestrationResult { Output = result }, dummyRequest);

                // 5. Build the Response
                var responseChunks = new List<FormatCompoundBaseDto>();

                // CHUNK 1: HTML Explanation
                responseChunks.Add(new FormatHtmlDto
                {
                    Data = $@"<div style='background-color: #f0f9ff; padding: 12px; border-left: 4px solid #0078d4; border-radius: 4px; margin-bottom: 12px;'>
                <strong>💡 Insight:</strong>
                <p style='margin: 5px 0 0 0;'>{result.Explanation}</p>
              </div>"
                });

                // CHUNK 2: The SQL Code Block
                var formattedSql = SqlFormatterHelper.Format(result.Sql);
                responseChunks.Add(new FormatSqlDto
                {
                    Title = string.IsNullOrEmpty(request.CurrentSql) ? "Generated Query" : "Refactored Query",
                    Data = formattedSql
                });

                // *** MODIFIED CHUNK 3: The Buttons ***
                responseChunks.Add(new FormatButtonsDto
                {
                    Justify = "right",
                    Data = new List<FormatButtonsDto.ButtonItem>
            {
                // Button 1: Copy Query
                new FormatButtonsDto.ButtonItem
                {
                    Html = "Copy Query",
                    Color = "base", // Updated color
                    Action = new ResponseActionDto
                    {
                        Type = "set",  
                        Value = formattedSql
                    }
                },
                // Button 2: Run Query
                new FormatButtonsDto.ButtonItem
                {
                    Html = "Run Query",
                    Color = "primary",  
                    Action = new ResponseActionDto
                    {
                        Type = "run", 
                        Value = formattedSql
                    }
                }
            }
                });

                return new Conversation
                {
                    Type = "response",
                    Chunks = responseChunks
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in AssistWithSql");
                return new Conversation
                {
                    Type = "error",
                    Chunks = new List<FormatCompoundBaseDto>
            {
                new FormatHtmlDto { Data = $"I encountered an error processing your SQL request: {ex.Message}" }
            }
                };
            }
        }

        //public async Task<Conversation> ExecuteKpiQuery(string title, string kpiSql, string sessionId, long productId, long tenantId)
        //{
        //    var request = new UserMessageRequest
        //    {
        //        SessionId = sessionId,
        //        ProductId = productId,
        //        TenantId = tenantId,
        //        Message = $"Run KPI: {kpiSql}", // Message for logging/history purposes
        //        ParentContextId = null
        //    };

        //    var context = await _sessionManager.GetActiveContextForRequestAsync(request, Context.ConnectionId);
        //    context.Message = request.Message;
        //    context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Message });
        //    context.PendingActionContext = null;


        //    await Clients.Client(context.ConnectionId).SendAsync("ReceiveReasoningStep", "Executing pre-defined query...");
        //    var result = await _sqlAgent.ExecuteDirectSqlAsync(title, kpiSql, context);


        //    var finalResult = await _orchestrator.FinalizeOutput(result, context);


        //    await UpdateHistoryInContext(context, finalResult);
        //    await _sessionManager.FinalizeRequestAsync(context, finalResult, request);

        //    Console.WriteLine("Conversation" + JsonSerializer.Serialize(finalResult.Output as Conversation));

        //    return finalResult.Output as Conversation;
        //}


        //public override async Task OnConnectedAsync()
        //{
        //    var connectionId = Context.ConnectionId;
        //    var httpContext = Context.GetHttpContext();
        //    if (httpContext == null) return;

        //    var productIdStr = httpContext.Request.Query["productId"];

        //    if (!long.TryParse(productIdStr, out var productId))
        //    {
        //        await base.OnConnectedAsync();
        //        return;
        //    }

        //    if (_kpiSentConnections.ContainsKey(connectionId))
        //    {
        //        await base.OnConnectedAsync();
        //        return;
        //    }

        //    var product = await _context.Products
        //        .Include(p => p.Connection)
        //        .FirstOrDefaultAsync(p => p.Id == productId);

        //    if (product?.Repository != null)
        //    {
        //        await base.OnConnectedAsync();
        //        return;
        //    }

        //    var repo = await RepoDetailBuilder(product);

        //    if (repo?.Type?.ToLower() == "table")
        //    {
        //        var tableId = repo.Id.Split("/")[1];
        //        var kpis = await _arangoGraphService.GetTopKpisByAnyIdAsync(tableId, repo.Type, 20);
        //        var randomKpis = kpis.OrderBy(_ => Guid.NewGuid()).Take(5);

        //        var kpiDisplayList = randomKpis.Select(k => new KpiDisplayData
        //        {
        //            Title = k.Title,
        //            Description = k.Description,
        //            Sql = k.Sql
        //        }).ToList();

        //        await Clients.Caller.SendAsync("ReceiveInitialKpis", kpiDisplayList);
        //        _kpiSentConnections.TryAdd(connectionId, true);
        //    }

        //    await base.OnConnectedAsync();
        //}

        //public override async Task OnConnectedAsync()
        //{
        //    var connectionId = Context.ConnectionId;
        //    var httpContext = Context.GetHttpContext();
        //    if (httpContext == null) return;

        //    var productIdStr = httpContext.Request.Query["productId"];
        //    if (!long.TryParse(productIdStr, out var productId))
        //    {
        //        await base.OnConnectedAsync();
        //        return;
        //    }

        //    if (_kpiSentConnections.ContainsKey(connectionId))
        //    {
        //        await base.OnConnectedAsync();
        //        return;
        //    }

        //    Temporary debug response
        //   var debugResponse = new Conversation
        //   {
        //       Type = "response",
        //       Chunks = new List<FormatCompoundBaseDto>
        //       {
        //            new FormatMarkdownDto
        //            {
        //                Data = """
        //                ⚠️ **Connection active, but KPI generation is disabled for speed.**

        //                You are connected to you can start chatting. Ask what you can do as a starting place.
        //                """
        //            }
        //       }
        //   };

        //    Send it to the connected client
        //    await Clients.Caller.SendAsync("ReceiveInitialKpis", debugResponse);

        //    return;

        //    var product = await _context.Products
        //        .Include(p => p.Connection)
        //        .FirstOrDefaultAsync(p => p.Id == productId);

        //    var repo = await RepoDetailBuilder(product);

        //    if (repo?.Type?.ToLower() == "table")
        //    {
        //        var responseBuilder = new AgentResponseBuilder();
        //        bool contentGenerated = false;

        //        ---Section 1: Generate Intro and KPI Suggestions from Glossary-- -
        //        if (!string.IsNullOrWhiteSpace(product.Glossary))
        //        {
        //            var toolParams = new Dictionary<string, object> { { "glossary", product.Glossary } };
        //            ***MODIFIED: Handle the new KpiGenerationResult object***
        //           var kpiResult = await _kpiSuggestionTool.ExecuteAsync(toolParams, null) as KpiGenerationResult;

        //            if (kpiResult != null)
        //            {
        //                ---Step 1.1: Add the introductory summary first-- -
        //                if (!string.IsNullOrWhiteSpace(kpiResult.Summary))
        //                {
        //                    responseBuilder.WithHtml(kpiResult.Summary, "Dataset Overview");
        //                    contentGenerated = true;
        //                }

        //                ---Step 1.2: Add the KPI suggestion cards-- -
        //                if (kpiResult.Suggestions != null && kpiResult.Suggestions.Any())
        //                {
        //                    responseBuilder.AddCards(
        //                        kpiResult.Suggestions,
        //                        suggestion => new FormatCardsDto.CardItem
        //                        {
        //                            Html = $"<b>{suggestion.Title}</b><p style='font-size: 0.9em; margin-top: 4px;'>{suggestion.Description}</p>",
        //                            Action = new ResponseActionDto
        //                            {
        //                                Prompt = suggestion.Payload,
        //                                Reference = suggestion.Title
        //                            }
        //                        },
        //                        "Suggested KPIs"
        //                    );
        //                    contentGenerated = true;
        //                }
        //            }
        //        }

        //        ---Section 2: Generate existing/ pre - defined KPI Suggestions(No changes needed here) ---
        //       var tableId = repo.Id.Split('/')[1];
        //        var kpis = await _arangoGraphService.GetTopKpisByAnyIdAsync(tableId, repo.Type, 20);
        //        var randomKpis = kpis.OrderBy(_ => Guid.NewGuid()).Take(3).ToList();

        //        if (randomKpis.Any())
        //        {
        //            // Use a more generic title if a summary was already generated
        //            responseBuilder.WithMarkdown(contentGenerated ? "### Other Available KPIs" : "Here are some key metrics you might be interested in:");

        //            var kpiListDto = new FormatListDto
        //            {
        //                Data = randomKpis.Select(kpi => new FormatListDto.ListItem
        //                {
        //                    Html = $"<b>{kpi.Title}</b>",
        //                    Chunks = new List<FormatCompoundBaseDto>
        //            {
        //                new FormatSqlDto
        //                {
        //                    Title = kpi.Description,
        //                    Data = kpi.Sql,
        //                    Chunks = new List<FormatCompoundBaseDto>
        //                    {
        //                        new FormatButtonsDto
        //                        {
        //                            Justify = "right",
        //                            Data = new List<FormatButtonsDto.ButtonItem>
        //                            {
        //                                new FormatButtonsDto.ButtonItem
        //                                {
        //                                    Html = "Run KPI",
        //                                    Color="Primary",
        //                                    Action = new ResponseActionDto
        //                                    {
        //                                        Target="kpi",
        //                                        Prompt = $"Run KPI: {kpi.Title}",
        //                                        Reference =kpi.Sql,
        //                                    }
        //                                }
        //                            }
        //                        }
        //                    }
        //                }
        //            }
        //                }).ToList()
        //            };
        //            responseBuilder.AddChunks(new[] { kpiListDto });
        //            contentGenerated = true;
        //        }

        //        ---Section 3: Send the compiled response to the client-- -
        //        if (contentGenerated)
        //        {
        //            var finalResponse = new Conversation
        //            {
        //                Type = "response",
        //                Chunks = responseBuilder.Build()
        //            };

        //            await Clients.Caller.SendAsync("ReceiveInitialKpis", finalResponse);
        //            _kpiSentConnections.TryAdd(connectionId, true);
        //        }
        //    }

        //    await base.OnConnectedAsync();
        //}

        public override async Task OnConnectedAsync()
        {
            var connectionId = Context.ConnectionId;
            var httpContext = Context.GetHttpContext();
            if (httpContext == null) return;

            // 1. Try get ProductId
            var productIdStr = httpContext.Request.Query["productId"];
            long.TryParse(productIdStr, out var productId);

            // 2. Try get RepositoryId
            var repositoryIdStr = httpContext.Request.Query["repositoryId"].ToString();

            if (_kpiSentConnections.ContainsKey(connectionId))
            {
                await base.OnConnectedAsync();
                return;
            }

            ProductDB? product = null;

            // 3. Resolve Product
            if (productId > 0)
            {
                product = await _context.Products
                    .Include(p => p.Connection)
                    .Include(p => p.Company)
                    .FirstOrDefaultAsync(p => p.Id == productId);
            }
            else if (!string.IsNullOrEmpty(repositoryIdStr))
            {
                var cleanRepoId = repositoryIdStr.Contains("/") ? repositoryIdStr.Split('/')[1] : repositoryIdStr; 
                var kpis = await _arangoGraphService.GetTopKpisByAnyIdAsync(cleanRepoId, "Table", 20);

                await SendKpiCardsAsync(connectionId, kpis);
                _kpiSentConnections.TryAdd(connectionId, true);
            }

            if (product == null)
            {
                // Only log if we actually attempted to load context but failed
                if (productId > 0 || !string.IsNullOrEmpty(repositoryIdStr))
                {
                    _logger.LogWarning("Product not found for connection {ConnectionId}. ProductId: {ProductId}, RepoId: {RepoId}", connectionId, productId, repositoryIdStr);
                }
                await base.OnConnectedAsync();
                return;
            }

            // 🔹 Asset flow
            if (product.Kit?.ToLower() == "asset")
            {
                var repo = await RepoDetailBuilder(product);
                if (repo?.Type?.ToLower() != "table")
                {
                    await base.OnConnectedAsync();
                    return;
                }

                var tableId = repo.Id.Split('/')[1];
                var kpis = await _arangoGraphService.GetTopKpisByAnyIdAsync(tableId, repo.Type, 20);

                await SendKpiCardsAsync(connectionId, kpis, product);
                _kpiSentConnections.TryAdd(connectionId, true);
            }

            // 🔹 360 flow
            else if (product.Kit?.ToLower() == "360")
            {
                var assetIds = product.Assets;
                if (assetIds == null || !assetIds.Any())
                {
                    _logger.LogInformation("No assets found for product {ProductId}", product.Id);
                    await base.OnConnectedAsync();
                    return;
                }

                var assets = await _context.Products
                    .Where(p => assetIds.Contains(p.Id))
                    .Include(p => p.Connection)
                    .ToListAsync();

                var repos = await Task.WhenAll(assets.Select(RepoDetailBuilder));

                var repoTasks = repos
                    .Where(r => r != null && r.Type?.ToLower() == "table")
                    .Select(async r =>
                    {
                        // 🔹 1️⃣ Fetch table metadata first
                        var repoId = r.Id;
                        var tableVertex = await _arangoGraphService.GetTableByIdAsync(repoId);

                        // 🔹 2️⃣ Get KPIs
                        var tableId = r.Id.Split('/')[1];
                        var kpis = await _arangoGraphService.GetTopKpisByAnyIdAsync(tableId, r.Type, 10);

                        // 🔹 3️⃣ Inject table name into KPI prompt safely
                        foreach (var kpi in kpis)
                        {
                            var tableName = tableVertex.FullName?.Replace("'", "") ?? string.Empty;
                            kpi.Summary = $"For table {tableName}";
                        }

                        return (Repo: r, Kpis: kpis);
                    });

                var repoKpiResults = await Task.WhenAll(repoTasks);

                // 🔹 Randomize and take 3 KPIs total
                // 🔹 Globally top 3 by score across all assets (stable, cross-asset fair).
                var allKpis = repoKpiResults
                    .SelectMany(x => x.Kpis)
                    .DistinctBy(k => k.Id)
                    .OrderByDescending(k => k.Score)
                    .Take(3)
                    .ToList();

                await SendKpiCardsAsync(connectionId, allKpis, product);
                _kpiSentConnections.TryAdd(connectionId, true);
            }

            await base.OnConnectedAsync();
        }

        private async Task SendKpiCardsAsync(string connectionId, IEnumerable<KPIVertex> kpis, ProductDB? product = null)
        {
            var responseBuilder = new AgentResponseBuilder();
            var selectedKpis = kpis?
                .Where(kpi => kpi != null)
                .DistinctBy(kpi => kpi.Id)
                .Take(3)
                .ToList() ?? new List<KPIVertex>();

            if (selectedKpis.Any())
            {
                await _sessionManager.CacheInitialKpisAsync(connectionId, selectedKpis.Select(k => new CachedKpi
                {
                    Title = k.Title,
                    Description = k.Description,
                    Sql = k.Sql,
                    TableId = k.TableId
                }));
            }

            if (product != null)
            {
                var (introSymbol, introColor) = await ResolveIntroductionVisualsAsync(product);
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
                            var safeTitle = System.Net.WebUtility.HtmlEncode(kpi.Title ?? string.Empty);
                            var safeDescription = System.Net.WebUtility.HtmlEncode(kpi.Description ?? string.Empty);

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

            // Nothing meaningful to show (no KPIs and no product intro) -> don't send anything.
            var chunks = responseBuilder.Build();
            if (chunks == null || !chunks.Any())
                return;

            var finalResponse = new Conversation
            {
                Type = "response",
                Chunks = chunks
            };

            await Clients.Caller.SendAsync("ReceiveInitialKpis", finalResponse);
        }

        private static string BuildIntroductionSubtitle(ProductDB product)
        {
            var productContext = SanitizeText(product.ChatContext);
            if (!string.IsNullOrWhiteSpace(productContext))
            {
                return productContext;
            }

            var productNote = SanitizeText(product.Note);
            if (!string.IsNullOrWhiteSpace(productNote))
            {
                return productNote;
            }

            return product.Kit?.ToLower() == "360"
                ? "Ask questions across your connected assets, explore cross-domain KPIs, and investigate performance from one place."
                : "Ask questions about this product, explore the connected dataset, and investigate the KPIs suggested below.";
        }

        private static Department? ResolveDepartment(ProductDB product)
        {
            if (string.IsNullOrEmpty(product.Department)) return null;
            return product.Company?.Departments?.FirstOrDefault(d => d.Id == product.Department);
        }

        /// <summary>
        /// For <c>kit == asset</c>, symbol and color come from the table <see cref="TableVertex"/> in Arango when set;
        /// department fills gaps, then kit defaults. For <c>360</c>, department then kit defaults only (no table lookup).
        /// </summary>
        private async Task<(string Symbol, string Color)> ResolveIntroductionVisualsAsync(ProductDB product)
        {
            var dept = ResolveDepartment(product);

            if (string.Equals(product.Kit, "asset", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(product.RepositoryId))
            {
                var tableVertexId = product.RepositoryId.StartsWith("Table/", StringComparison.OrdinalIgnoreCase)
                    ? product.RepositoryId
                    : "Table/" + product.RepositoryId;
                var table = await _arangoGraphService.GetTableByIdAsync(tableVertexId);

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

        private static string SanitizeText(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            return input.Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Trim();
        }



        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            _kpiSentConnections.TryRemove(Context.ConnectionId, out _);
            await base.OnDisconnectedAsync(exception);
        }

        public async Task<List<string>> GetFilterValuesForColumn(string sessionId, string columnName, string baseSql)
        {
            var dummyRequest = new UserMessageRequest { SessionId = sessionId };
            var context = await _sessionManager.GetActiveContextForRequestAsync(dummyRequest, Context.ConnectionId);

            if (context?.Connection == null || string.IsNullOrWhiteSpace(baseSql))
            {
                _logger.LogWarning("Could not get filter values. Context, connection, or base SQL was missing for session {SessionId}.", sessionId);
                return new List<string>();
            }

            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);

            if (string.IsNullOrEmpty(dialect))
            {
                _logger.LogWarning("Could not determine SQL dialect for connection platform {Platform}", context.Connection.PlatformName);
                return new List<string>();
            }

            try
            {
                var decodedSql = Encoding.UTF8.GetString(Convert.FromBase64String(baseSql));
                var distinctQueryResponse = await _sqlGlotClient.CreateDistinctFilterQueryAsync(new DistinctFilterRequest
                {
                    BaseSql = decodedSql,
                    ColumnName = columnName,
                    Dialect = dialect
                });

                if (!string.IsNullOrEmpty(distinctQueryResponse.Error))
                {
                    _logger.LogError("SqlGlot failed to create distinct filter query: {Error}", distinctQueryResponse.Error);
                    return new List<string>();
                }

                // HACK: We need a way to execute SQL. The SqlExecutionTool is the standard.
                // We can get it from the tool registry.
                if (!_tools.TryGetValue("sql_execution_tool", out var tool) || !(tool is SqlExecutionTool sqlExecutionTool))
                {
                    _logger.LogError("SqlExecutionTool is not registered. Cannot get filter values.");
                    return new List<string>();
                }

                // The tool returns a RichAgentResult, so we need to unpack it.
                var execParams = new Dictionary<string, object> { { "sql", $"{distinctQueryResponse.DistinctSql} LIMIT 100" } };
                var richResult = await sqlExecutionTool.ExecuteAsync(execParams, context) as RichAgentResult;
                var sqlGenResult = richResult?.MainOutput as Valuepulse.Backend.Agents.Agents.Sql.SqlGenerationResult;
                var queryModel = sqlGenResult?.QueryResult;

                if (queryModel?.Success != true) return new List<string>();

                var values = queryModel.Output.Rows.Data
                    .Select(row => row.FirstOrDefault()?.ToString() ?? string.Empty)
                    .Where(val => !string.IsNullOrEmpty(val))
                    .ToList();

                _logger.LogInformation("Successfully retrieved {ValueCount} distinct values for column {ColumnName}", values.Count, columnName);
                return values;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting filter values for column {ColumnName}", columnName);
                return new List<string>();
            }
        }

        private string FormatHistoryForPrompt(List<ChatMessage> history)
        {
            if (history == null || !history.Any()) return "No history.";
            var sb = new StringBuilder();
            foreach (var msg in history)
            {
                var content = msg.Content ?? string.Empty;
                if (content.Length > 300)
                    content = content.Substring(0, 300) + "...";
                sb.AppendLine($"{msg.Role}: {content}");
            }
            return sb.ToString();
        }

        private async Task<RepositoryDetails> RepoDetailBuilder(ProductDB p)
        {
            if (string.IsNullOrEmpty(p.RepositoryId)) return null;
            var repoId = "Table/" + p.RepositoryId;
            return new RepositoryDetails { Id = repoId, Type = "table" };
        }
    }

    #region Hub Data Transfer Objects
    public class KpiDisplayData
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string Sql { get; set; }
    }

    public class RepositoryDetails
    {
        public string Id { get; set; }
        public string Type { get; set; }
    }

    public class DrilldownRequest
    {
        public string SessionId { get; set; }
        public long ProductId { get; set; }
        public long TenantId { get; set; }
        public string ChartTitle { get; set; }
        public string OriginalSql { get; set; } // Note: This might become less necessary as context is managed better
        public string DrilldownField { get; set; }
        public string DrilldownValue { get; set; }
        public string? ParentContextId { get; set; }
    }

    public class FilterRequest
    {
        public string SessionId { get; set; }
        public long ProductId { get; set; }
        public long TenantId { get; set; }
        public string ParentContextId { get; set; }
        public string ColumnName { get; set; }
        public string Value { get; set; }
    }

    public class SqlAssistRequest
    {
        public string SessionId { get; set; }
        public string RepoId { get; set; } // e.g., "Table/123"
        public string UserPrompt { get; set; } // e.g., "Change the filter to 2024"
        public string? CurrentSql { get; set; } // The existing code
        
        public SourceRequest Source { get; set; }
    }

   
    #endregion
}
