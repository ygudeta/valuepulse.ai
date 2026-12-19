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
using ValuePulse.Backend.Models.Logging;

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
            if (await GuardAsync(request) is { } denied) return Refusal(denied);

            // =========================================================================
            // 🚀 FAST-LANE: PRE-COMPUTED KPI INTERCEPT
            // =========================================================================
            // (not under "Certified sources only": the pre-computed KPI may not be certified, so the question takes the normal, checked path)
            var companyCertifiedMode = await CompanyCertifiedModeAsync();
            // company On is forced by the server whatever the client sent; "choose" follows the toggle (unset counts as on)
            var normalizedCompanyMode = CertifiedSourcesPolicy.NormalizeMode(companyCertifiedMode);
            var maybeCertified = normalizedCompanyMode == CertifiedSourcesPolicy.On
                || (normalizedCompanyMode == CertifiedSourcesPolicy.Choose && request.CertifiedOnly != false);
            var cachedKpi = maybeCertified ? null : await _sessionManager.GetCachedKpiAsync(Context.ConnectionId, request.Message);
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

            // Verified answers: an approved question runs its approved SQL fresh, as this person, with a badge naming who approved it.
            VerifiedAnswerDoc? nearVerified = null;
            var verifiedSvc = Context.GetHttpContext()?.RequestServices.GetService<VerifiedAnswerService>();
            if (verifiedSvc != null && request.ProductId > 0 && string.IsNullOrWhiteSpace(request.Mode))
            {
                try
                {
                    // a chosen Did-you-mean suggestion carries its entry id; the entry is loaded under this company and product
                    // (GuardAsync above already checked this person may ask about the product). Certified-sources-only, a
                    // changed product and every read-only check are applied here; a blocked entry goes to Needs review.
                    var certifiedOnly = CertifiedSourcesPolicy.Effective(companyCertifiedMode, request.CertifiedOnly ?? context.CertifiedOnly);
                    var (hit, near) = await verifiedSvc.ResolveAsync(request.TenantId, request.ProductId, request.Message, request.VerifiedId, certifiedOnly, context);
                    nearVerified = near;
                    if (hit != null)
                    {
                        // The approved SQL runs once, exactly as written (no repair, no rewrite), as this asker.
                        var saved = (context.Message, context.ConversationHistory.Count);
                        context.Message = request.Message;
                        context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Message });
                        context.PendingActionContext = null;
                        context.ResolvedConceptLabels = new List<string>();
                        context.AnswerBasis = null;
                        var direct = await _sqlAgent.ExecuteVerbatimSqlAsync(hit.Question, hit.Sql, context);
                        if (direct.Success)
                        {
                            await _orchestrator.TryAttachLineageAsync(context, direct, null);
                            var served = await _orchestrator.FinalizeOutput(direct, context);
                            if (served.Output is Conversation sc)
                            {
                                var who = System.Net.WebUtility.HtmlEncode(hit.ApproverName);
                                sc.Chunks.Insert(0, new FormatHtmlDto { Data = $"<p data-verified-badge role=\"status\"><b>✓ Verified</b> by {who} on {hit.ApprovedAt:d MMM yyyy}</p>" });
                                await verifiedSvc.CountUseAsync(hit);
                                await UpdateHistoryInContext(context, served);
                                await _sessionManager.FinalizeRequestAsync(context, served, request);
                                return sc;
                            }
                        }
                        else
                        {
                            // undo the early message so the normal answer below adds it once
                            context.Message = saved.Message;
                            while (context.ConversationHistory.Count > saved.Count) context.ConversationHistory.RemoveAt(context.ConversationHistory.Count - 1);
                            var error = direct.Output as string ?? "The query failed.";
                            // only an error saying the approved SQL is stale (missing column/table, syntax) is the entry's fault;
                            // an asker without access, a timeout, an outage or a rate limit just falls back to the normal answer
                            if (VerifiedAnswerService.FailureFlagsEntry(error)) await verifiedSvc.NeedsReviewAsync(hit, error.Length > 400 ? error[..400] : error);
                            else _logger.LogInformation("Verified answer {Key} failed for a reason not about its SQL; answering normally.", hit.Key);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Verified answer lookup failed; answering normally.");
                }
            }

            // 2. Update the context with the new user message. State from previous turns is already loaded.
            context.Message = request.Message;
            context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Message });
            context.PendingActionContext = null; // State is now managed by the agent blueprints, not pending actions.
            context.ResolvedConceptLabels = new List<string>();
            context.AnswerBasis = null;
            context.Mode = string.IsNullOrWhiteSpace(request.Mode) ? null : request.Mode.Trim().ToLowerInvariant();
            // applies to this question only; an earlier answer keeps the mode it was given under (it is saved with the answer)
            context.CertifiedOnly = CertifiedSourcesPolicy.Effective(companyCertifiedMode, request.CertifiedOnly ?? context.CertifiedOnly);
            context.FormattedHistoryForPrompt = FormatHistoryForPrompt(context.ConversationHistory);

            // 3. Invoke the orchestrator, which will now handle the entire agentic workflow.
            var result = await _orchestrator.ProcessAsync(context);

            // a near match to a verified question is offered, never treated as verified
            if (nearVerified != null && result.Success && result.Output is Conversation answered)
                answered.Chunks.Add(new FormatListDto
                {
                    Title = "Did you mean this verified question?",
                    Data = new List<FormatListDto.ListItem>
                    {
                        new FormatListDto.ListItem
                        {
                            Html = System.Net.WebUtility.HtmlEncode(nearVerified.Question),
                            // the entry's id goes with the question, so choosing it runs exactly this verified answer
                            Action = new ResponseActionDto { Type = "follow", Prompt = nearVerified.Question, Value = new Dictionary<string, string> { { "verifiedId", nearVerified.Key ?? "" } } },
                        },
                    },
                });

            // 4. Update the long-term history with the final assistant response.
            await UpdateHistoryInContext(context, result);

            // 5. Save the final state of the context.
            await _sessionManager.FinalizeRequestAsync(context, result, request); 
            // 6. Return the result to the client.
            return result.Output as Conversation;
        }

        /// <summary>
        /// Every entry point: the tenant and user come from the sign-in (never from the browser), and the product must be
        /// in the caller's company and allow <paramref name="permission"/> (its grants, or the company default).
        /// </summary>
        private async Task<string?> GuardAsync(UserMessageRequest request, string permission = "productAIChat")
        {
            if (!long.TryParse(Context.User?.FindFirstValue("company_id"), out var companyId) || companyId <= 0) return "Sign in again to use PulseIQ.";
            request.TenantId = companyId;
            request.UserId = ResolveCurrentUserId();
            var productIds = new List<long>();
            if (request.ProductId > 0) productIds.Add(request.ProductId);
            foreach (var src in request.Sources ?? new List<SourceRequest>())
                if (string.Equals(src.From, "product", StringComparison.OrdinalIgnoreCase) && long.TryParse(src.Entity, out var pid) && pid > 0) productIds.Add(pid);
            if (productIds.Count == 0) return null;
            using var scope = Context.GetHttpContext()!.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var access = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
            foreach (var pid in productIds.Distinct())
            {
                if (!await _context.Products.AsNoTracking().AnyAsync(p => p.Id == pid && p.CompanyId == companyId)) return "That data product doesn't exist.";
                if (!await access.HasProductPermissionAsync(pid, permission, Context.User!)) return "You don't have access to this data product. Ask its owner for access.";
            }
            return null;
        }

        /// <summary>
        /// The signed-in company's default for "Certified sources only" (off / on / choose), see
        /// CertifiedSourcesController.CompanyModeAsync.
        /// </summary>
        private async Task<string?> CompanyCertifiedModeAsync()
        {
            var services = Context.GetHttpContext()?.RequestServices;
            return services == null ? null
                : await ValuePulse.Backend.API.Controllers.CertifiedSourcesController.CompanyModeAsync(services, Context.User?.FindFirstValue("company_id"));
        }

        /// <summary>The plain refusal for a KPI run while "Certified sources only" is on.</summary>
        public static Conversation CertifiedKpiRefusal(OrchestrationContext context) =>
            CertifiedRefusalConversation(context.Message, "A suggested KPI's query was composed by AI, not taken from a certified metric.");

        /// <summary>The plain "I can't answer this from certified data" reply, with Reasoning showing the mode on and nothing used.</summary>
        public static Conversation CertifiedRefusalConversation(string? question, string reason)
        {
            return new Conversation
            {
                Type = "response",
                Chunks = new List<FormatCompoundBaseDto>
                {
                    new FormatHtmlDto { Data = System.Net.WebUtility.HtmlEncode(CertifiedSourcesPolicy.RefusalText(reason, new List<string>())) },
                    new FormatAnswerContextDto { Data = new AnswerContext { Question = question, Certified = new CertifiedSourcesInfo { Refused = true, Reason = reason, NotUsed = new List<string>() } } },
                }
            };
        }

        /// <summary>A table opened in Explorer: the same check as the table's own endpoints.</summary>
        private async Task<string?> GuardTableAsync(string? repoId, string permission)
        {
            var key = (repoId ?? "").Replace("Table/", "", StringComparison.OrdinalIgnoreCase);
            if (key.Length == 0) return null;
            using var scope = Context.GetHttpContext()!.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var guard = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>();
            return await guard.DenyReasonAsync(key, permission, Context.User!);
        }

        /// <summary>SQL sent by the browser only runs when it can't change anything (fail closed).</summary>
        private async Task<string?> ReadOnlyAsync(string? sql, string? platform)
        {
            if (string.IsNullOrWhiteSpace(sql)) return null;
            try
            {
                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(platform ?? "") ?? "";
                return await _sqlGlotClient.QuerySafeAsync(sql, dialect) ? null : "Only read-only queries can run here.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Read-only check unavailable");
                return "The query couldn't be checked, so it wasn't run.";
            }
        }

        private static Conversation Refusal(string message) =>
            new() { Type = "error", AuditResult = "denied", Modalities = new List<Modality> { new Modality { Type = "html", Data = System.Net.WebUtility.HtmlEncode(message) } },
                    Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = System.Net.WebUtility.HtmlEncode(message) } } };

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
            if (await GuardAsync(userMessageRequest) is { } denied) return Refusal(denied);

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
            context.CertifiedOnly = CertifiedSourcesPolicy.Effective(await CompanyCertifiedModeAsync(), request.CertifiedOnly ?? context.CertifiedOnly);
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
            if (await GuardAsync(request, "productQuery") is { } denied) return Refusal(denied);
            var platform = await _context.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.Connection != null ? p.Connection.PlatformName : null).FirstOrDefaultAsync();
            if (await ReadOnlyAsync(kpiSql, platform) is { } notReadOnly) return Refusal(notReadOnly);

            var context = await _sessionManager.GetActiveContextForRequestAsync(request, Context.ConnectionId);
            context.Message = request.Message;
            context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.Message });
            context.PendingActionContext = null;

            // "Certified sources only": a suggested KPI's SQL was composed by AI, not taken from a certified metric, so under
            // the mode (company On, or the chat's own toggle) it doesn't run: the same plain refusal as in the chat.
            context.CertifiedOnly = CertifiedSourcesPolicy.Effective(await CompanyCertifiedModeAsync(), context.CertifiedOnly);
            if (context.CertifiedOnly)
                return CertifiedKpiRefusal(context);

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

        /// <summary>
        /// After a PulseIQ query ran in Explorer: what stands out in its result. The browser sends exact facts computed
        /// over the whole result by DuckDB and the first rows; the answer may only quote those numbers.
        /// </summary>
        public async Task<Conversation> ExplainSqlResult(SqlResultExplainRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.RepoId))
                return new Conversation { Type = "error", Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = "Missing SessionId or RepoId" } } };
            if (await GuardTableAsync(request.RepoId, "repositoryQuery") is { } deniedTable) return Refusal(deniedTable);
            if (request.Source != null && await GuardAsync(new UserMessageRequest { Sources = new List<SourceRequest> { request.Source } }) is { } deniedSource) return Refusal(deniedSource);
            try
            {
                var context = await _sessionManager.InitializeRepoContextAsync(request.SessionId, request.RepoId, request.Sql, Context.ConnectionId, request.Source);
                await JoinSessionGroupAndWireProgressAsync(context);
                async Task Step(string title, string? html, string status = "working") =>
                    await context.ReportProgressAsync(title, status, new ReasoningEvent
                    {
                        Type = "thought", Reference = context.SessionId,
                        Steps = new List<ReasoningStep> { new ReasoningStep { Id = Guid.NewGuid().ToString("N"), Title = title, Flag = "system_status", Status = status, Created = DateTime.UtcNow, Html = html, Items = new List<ReasoningItem>() } }
                    });
                await Step("Reading the result", System.Net.WebUtility.HtmlEncode($"{request.RowCount:N0} rows · {request.ColumnCount} columns"));
                await Step("Finding what stands out", null);
                var insight = await _sqlAssistantTool.ExplainResultAsync(request.Question ?? "", request.Sql ?? "", request.Facts ?? "{}", request.Sample ?? "[]", context);
                await Step("Checked against the result", "Every number comes from the result", "success");
                return new Conversation
                {
                    Type = "response",
                    Chunks = new List<FormatCompoundBaseDto>
                    {
                        new FormatSqlInsightDto
                        {
                            Headline = insight.Headline,
                            Highlights = (insight.Highlights ?? new()).Where(h => !string.IsNullOrWhiteSpace(h)).Take(6).ToList(),
                            Caveat = string.IsNullOrWhiteSpace(insight.Caveat) ? null : insight.Caveat,
                            Checks = new List<SqlInsightCheck> { new SqlInsightCheck { Label = $"{request.RowCount:N0} rows", Status = "info", Detail = "Rows in the result" } },
                        }
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in ExplainSqlResult");
                return new Conversation { Type = "error", Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = "Could not read the result." } } };
            }
        }

        /// <summary>
        /// The card lists what the SQL actually used: the KPIs and terms PulseIQ says it followed, the ontology entities
        /// behind the tables it reads and the relationships between them, and the rules. (The thinking step shows every
        /// candidate that was considered.)
        /// </summary>
        private static List<SqlInsightContext> UsedContext(List<SqlInsightContext> all, Valuepulse.Backend.Agents.Agents.Sql.SqlGenerationResult result)
        {
            static string Norm(string n) => System.Text.RegularExpressions.Regex.Replace(n, @"\s*\([^)]*\)\s*$", "").Trim().ToLowerInvariant();
            var named = (result.BusinessTerms ?? new()).Select(Norm).ToHashSet();
            var sql = (result.Sql ?? "").ToLowerInvariant();
            var tables = (result.Tables ?? new()).Select(t => (t.Name ?? "").Split('.').Last().Trim('`', '"', '[', ']').ToLowerInvariant()).Where(t => t.Length > 0).ToHashSet();
            bool Uses(string entity) =>
                tables.Any(t => t == entity.ToLowerInvariant() || t == entity.ToLowerInvariant() + "s" || t.Replace("_", " ") == entity.ToLowerInvariant());
            var entities = all.Where(c => c.Kind == "entity" && Uses(c.Name)).ToList();
            var names = entities.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return all.Where(c => c.Kind switch
            {
                "kpi" or "term" => named.Contains(Norm(c.Name)),
                "entity" => names.Contains(c.Name),
                "relationship" => names.Count(n => c.Name.StartsWith(n + " ", StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith(" " + n, StringComparison.OrdinalIgnoreCase)) >= 2,
                _ => true,
            }).ToList();
        }

        public async Task<Conversation> AssistWithSql(SqlAssistRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.RepoId))
            {
                return new Conversation { Type = "error", Modalities = new List<Modality> { new Modality { Type = "html", Data = "Missing SessionId or RepoId" } } };
            }
            if (await GuardTableAsync(request.RepoId, "repositoryDetailsRead") is { } deniedTable) return Refusal(deniedTable);
            if (request.Source != null && await GuardAsync(new UserMessageRequest { Sources = new List<SourceRequest> { request.Source } }) is { } deniedSource) return Refusal(deniedSource);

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
                // ---- live thinking steps (thought box): what PulseIQ looks at, writes and checks ----
                async Task Step(string title, string? html, string status = "working") =>
                    await context.ReportProgressAsync(title, status, new ReasoningEvent
                    {
                        Type = "thought",
                        Reference = context.SessionId,
                        Steps = new List<ReasoningStep> { new ReasoningStep { Id = Guid.NewGuid().ToString("N"), Title = title, Flag = "system_status", Status = status, Created = DateTime.UtcNow, Html = html, Items = new List<ReasoningItem>() } }
                    });
                static string Enc(string? t) => System.Net.WebUtility.HtmlEncode(t ?? "");

                // ---- the Pivot tab is open: the answer is a change to the pivot layout, not a query ----
                if (request.Pivot is { Columns.Count: > 0 })
                {
                    await Step("Reading the pivot", $"{request.Pivot.Columns.Count} columns in the result");
                    var answer = await _sqlAssistantTool.PivotLayoutAsync(request.UserPrompt ?? "", request.Pivot.Columns, request.Pivot.Layout ?? "{}", context);
                    if (answer.Values == null || answer.Values.Count == 0)
                    {
                        await Step("Arranging the pivot", "No layout could be made from that request", "info");
                        return new Conversation
                        {
                            Type = "response",
                            Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = Enc(string.IsNullOrWhiteSpace(answer.Summary) ? "I could not turn that into a pivot layout. Name the columns for rows, columns and values." : answer.Summary) } }
                        };
                    }
                    await Step("Arranging the pivot", Enc(answer.Summary), "success");
                    var layoutValue = new
                    {
                        v = 1,
                        rows = answer.Rows ?? new(),
                        cols = answer.Cols ?? new(),
                        values = answer.Values,
                        collapsed = new List<string>(),
                    };
                    var layoutJson = System.Text.Json.JsonSerializer.SerializeToElement(layoutValue, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
                    return new Conversation
                    {
                        Type = "response",
                        Chunks = new List<FormatCompoundBaseDto>
                        {
                            new FormatHtmlDto { Data = Enc(string.IsNullOrWhiteSpace(answer.Summary) ? "I changed the pivot layout." : answer.Summary) },
                            new FormatButtonsDto
                            {
                                Justify = "right",
                                Data = new List<FormatButtonsDto.ButtonItem>
                                {
                                    // applied as soon as the answer arrives; the layout history lists it as an agent change with Undo
                                    new FormatButtonsDto.ButtonItem { Html = "Apply again", Color = "base", Action = new ResponseActionDto { Type = "pivot", Value = layoutJson, Prompt = answer.Summary } },
                                }
                            }
                        }
                    };
                }

                var platform = context.Connection?.PlatformName ?? "";
                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(platform.ToLowerInvariant()) ?? "postgres";
                var platformLabel = platform.ToLowerInvariant() switch
                {
                    "postgresql" => "PostgreSQL", "mysql" => "MySQL", "mariadb" => "MariaDB", "clickhouse" => "ClickHouse", "mssql" => "SQL Server", "oracledb" => "Oracle",
                    "snowflake" => "Snowflake", "bigquery" => "BigQuery", "databricks" => "Databricks", var x => string.IsNullOrEmpty(x) ? "SQL" : x,
                };
                var scoped = context.ScopedMetadata ?? new();
                var tableNames = scoped.Select(t => t.TableVertex?.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
                var columnCount = scoped.Sum(t => Math.Max(t.ColumnsWithProfiles?.Count ?? 0, t.ColumnVertices?.Count ?? 0));
                await Step("Reading the schema",
                    tableNames.Count == 0 ? $"Using the {Enc(platformLabel)} source"
                    : $"{tableNames.Count} table{(tableNames.Count == 1 ? "" : "s")} · {columnCount} columns in scope: " +
                      string.Join(", ", tableNames.Take(8).Select(n => $"<code>{Enc(n)}</code>")) + (tableNames.Count > 8 ? $" and {tableNames.Count - 8} more" : ""));

                // ---- business semantics: glossary terms and KPIs, the ontology, business rules (as PulseBI uses them) ----
                var insightContext = new List<SqlInsightContext>();
                string? businessContext = null, definitions = null;
                Dictionary<string, string>? rulesByTable = null;
                try
                {
                    context.Sources ??= request.Source != null ? new List<SourceRequest> { request.Source } : new List<SourceRequest>();
                    // a table opened from the tree: use its data product (the 360 that holds the asset), so the glossary,
                    // KPIs and ontology of that product apply, and the reasoning trace can be built
                    if (string.Equals(request.Source?.From, "repository", StringComparison.OrdinalIgnoreCase))
                    {
                        var repo = request.Source!.Entity?.ToString()?.Split('/').Last();
                        var asset = await _context.Products.AsNoTracking().Where(p => p.RepositoryId == repo).Select(p => new { p.Id }).FirstOrDefaultAsync();
                        if (asset != null)
                        {
                            var holders = await _context.Products.AsNoTracking().Where(p => p.Kit == "360").Select(p => new { p.Id, p.Assets }).ToListAsync();
                            var owner = holders.FirstOrDefault(p => p.Assets != null && p.Assets.Contains(asset.Id))?.Id ?? asset.Id;
                            context.Sources = new List<SourceRequest> { new SourceRequest { From = "product", Entity = owner.ToString() } };
                        }
                    }
                    var knowledgeService = Context.GetHttpContext()?.RequestServices.GetService<ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessContextService>();
                    var knowledge = knowledgeService == null ? null : await knowledgeService.LoadAsync(context);
                    if (knowledge != null && !knowledge.IsEmpty)
                    {
                        var words = ValuePulse.Backend.API.Hubs.Dashboard.BusinessNames.Words(request.UserPrompt);
                        bool Mentioned(string? n) => !string.IsNullOrWhiteSpace(n) && ValuePulse.Backend.API.Hubs.Dashboard.BusinessNames.MentionedIn(n, words);

                        // 1. the business terms and KPIs the question uses
                        static string Base(string n) => System.Text.RegularExpressions.Regex.Replace(n, @"\s*\([^)]*\)\s*$", "").Trim().ToLowerInvariant();
                        var metrics = knowledge.Metrics.Where(m => Mentioned(m.Name)).GroupBy(m => Base(m.Name)).Select(g => g.First()).Take(5).ToList();
                        var terms = knowledge.ProductGlossaries.Select(g => g.Glossary).Concat(knowledge.TableGlossaries.Values.Select(v => v.Glossary))
                            .SelectMany(g => g.Terms)
                            .Select(t => { var i = t.IndexOfAny(new[] { ':', '—', '–' }); return (Name: (i > 0 ? t[..i] : t).Trim(' ', '*', '-'), Meaning: i > 0 ? t[(i + 1)..].Trim() : null); })
                            .Where(t => t.Name.Length is > 1 and < 60 && Mentioned(t.Name) && !metrics.Any(m => Base(m.Name) == Base(t.Name)))
                            .GroupBy(t => Base(t.Name)).Select(g => g.First()).Take(4).ToList();
                        foreach (var m in metrics)
                            insightContext.Add(new SqlInsightContext { Kind = "kpi", Name = m.Name, Detail = string.Join(" · ", new[] { m.Meaning, m.Formula == null ? null : "= " + m.Formula, m.Source }.Where(x => !string.IsNullOrWhiteSpace(x))) });
                        foreach (var t in terms)
                            insightContext.Add(new SqlInsightContext { Kind = "term", Name = t.Name, Detail = t.Meaning });
                        var meaningLines = new List<string>();
                        foreach (var m in metrics)
                        {
                            var line = "<b>" + Enc(m.Name) + "</b> <small>(" + Enc(m.Source) + ")</small>";
                            if (m.Formula != null) line += " = <code>" + Enc(m.Formula) + "</code>";
                            if (m.Meaning != null) line += " — " + Enc(m.Meaning);
                            meaningLines.Add(line);
                        }
                        foreach (var t in terms)
                            meaningLines.Add("<b>" + Enc(t.Name) + "</b> <small>(glossary)</small>" + (t.Meaning != null ? " — " + Enc(t.Meaning) : ""));
                        definitions = string.Join("\n", metrics
                            .OrderByDescending(m => (m.Source ?? "").Contains("saved KPI"))
                            .Select(m => $"- {m.Name} ({m.Source}){(m.Formula != null ? " = " + m.Formula : "")}{(m.Meaning != null ? " — " + m.Meaning : "")}")
                            .Concat(terms.Select(t => $"- {t.Name} (glossary term){(t.Meaning != null ? " — " + t.Meaning : "")}")));
                        await Step("Understanding the business question",
                            meaningLines.Count == 0 ? "No glossary term or KPI in the question: reading it from the column meanings" : string.Join("<br/>", meaningLines));

                        // 2. the ontology: the entities the question is about and how they connect
                        var onto = knowledge.Ontology;
                        if (onto?.Entities?.Count > 0)
                        {
                            var byId = onto.Entities.Where(e => e.Id != null).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
                            var hit = onto.Entities.Where(e => Mentioned(e.Name)).ToList();
                            // entities whose tables carry a matched KPI count too ("revenue" → Booking)
                            foreach (var m in metrics.Where(m => m.TableKey != null))
                                foreach (var e in onto.Entities.Where(e => e.MappedTableIds?.Any(t => ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessKnowledge.Key(t) == m.TableKey) == true))
                                    if (!hit.Contains(e)) hit.Add(e);
                            var hitIds = hit.Select(e => e.Id).ToHashSet();
                            var rels = (onto.Relationships ?? new()).Where(r => hitIds.Contains(r.SourceEntityId) || hitIds.Contains(r.TargetEntityId))
                                .OrderByDescending(r => (hitIds.Contains(r.SourceEntityId) ? 1 : 0) + (hitIds.Contains(r.TargetEntityId) ? 1 : 0)).Take(5).ToList();
                            string N(string? id) => id != null && byId.TryGetValue(id, out var e) ? e.Name : id ?? "?";
                            foreach (var e in hit.Take(5))
                                insightContext.Add(new SqlInsightContext { Kind = "entity", Name = e.Name, Detail = e.Description });
                            foreach (var r in rels.Take(4))
                                insightContext.Add(new SqlInsightContext { Kind = "relationship", Name = $"{N(r.SourceEntityId)} {r.RelationshipVerb ?? "→"} {N(r.TargetEntityId)}", Detail = r.Description });
                            await Step($"Mapping to the {knowledge.OntologyProductName ?? "business"} ontology",
                                hit.Count == 0
                                    ? $"{onto.Entities.Count} business entities in the model; none named in the question"
                                    : "Entities: " + string.Join(", ", hit.Take(5).Select(e => $"<b>{Enc(e.Name)}</b>")) +
                                      (rels.Count > 0 ? "<br/>" + string.Join("<br/>", rels.Select(r => $"{Enc(N(r.SourceEntityId))} <i>{Enc(r.RelationshipVerb ?? "→")}</i> {Enc(N(r.TargetEntityId))}" + (string.IsNullOrWhiteSpace(r.Cardinality) ? "" : $" <small>({Enc(r.Cardinality)})</small>"))) : ""));
                        }

                        // 3. the business rules for the data in scope
                        var rules = rulesByTable = knowledge.RulesByTable();
                        var ruleTables = metrics.Select(m => m.TableKey).Where(t => t != null).Concat(new[] { "*" }).Distinct().ToList();
                        var ruleLines = ruleTables.Where(t => rules.ContainsKey(t!)).SelectMany(t => rules[t!].Split('\n')).Select(r => r.TrimStart('-', ' ')).Where(r => r.Length > 0).Distinct().Take(4).ToList();
                        if (ruleLines.Count == 0) ruleLines = rules.Values.SelectMany(v => v.Split('\n')).Select(r => r.TrimStart('-', ' ')).Where(r => r.Length > 0).Distinct().Take(3).ToList();
                        foreach (var r in ruleLines) insightContext.Add(new SqlInsightContext { Kind = "rule", Name = r.Length > 110 ? r[..110] + "…" : r, Detail = r });
                        if (ruleLines.Count > 0)
                            await Step("Applying business rules", string.Join("<br/>", ruleLines.Select(r => "• " + Enc(r.Length > 200 ? r[..200] + "…" : r))));

                        var scopedKeys = (context.SemanticViews ?? new()).Select(v => ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessKnowledge.Key(v.TableId)).ToList();
                        businessContext = knowledge.Render(scopedKeys);
                    }
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Business context for the SQL assistant could not be loaded"); }

                await Step($"Writing {platformLabel} SQL",
                    tableNames.Count == 0 ? "Turning the question into a query" : $"Choosing the tables, joins and filters the question needs, with the definitions and rules above");
                var toolParams = new Dictionary<string, object>
                {
                    { "user_request", request.UserPrompt },
                    { "current_sql", request.CurrentSql ?? context.SqlState.LastExecutedSql ?? "" }
                };
                if (!string.IsNullOrWhiteSpace(businessContext)) toolParams["business_context"] = businessContext;
                if (!string.IsNullOrWhiteSpace(definitions)) toolParams["definitions"] = definitions;
                var result = await _sqlAssistantTool.ExecuteAsync(toolParams, context) as Valuepulse.Backend.Agents.Agents.Sql.SqlGenerationResult;
                if (result == null) throw new Exception("AI generation returned no result.");

                // ---- check: parses in the source's dialect and is read-only; one automatic repair if it does not parse ----
                async Task<string?> ParseError(string sql)
                {
                    try { await _sqlGlotClient.TranspileAsync(new TranspileRequest { Sql = sql, SourceDialect = dialect, TargetDialect = dialect }); return null; }
                    catch (Exception ex) { return ex.Message; }
                }
                var checks = new List<SqlInsightCheck> { new SqlInsightCheck { Label = platformLabel, Status = "info", Detail = "SQL dialect" } };
                var parseError = string.IsNullOrWhiteSpace(result.Sql) ? "No SQL was produced." : await ParseError(result.Sql);
                if (parseError != null && !string.IsNullOrWhiteSpace(result.Sql))
                {
                    await Step("Fixing a syntax issue", Enc(parseError.Length > 220 ? parseError[..220] + "…" : parseError));
                    var repair = new Dictionary<string, object>
                    {
                        { "user_request", request.UserPrompt + $"\n\nYour previous SQL does not parse as {platformLabel} SQL: {parseError}\nReturn corrected SQL that answers the same request." },
                        { "current_sql", result.Sql }
                    };
                    if (!string.IsNullOrWhiteSpace(businessContext)) repair["business_context"] = businessContext;
                    if (!string.IsNullOrWhiteSpace(definitions)) repair["definitions"] = definitions;
                    if (await _sqlAssistantTool.ExecuteAsync(repair, context) is Valuepulse.Backend.Agents.Agents.Sql.SqlGenerationResult repaired && !string.IsNullOrWhiteSpace(repaired.Sql))
                    {
                        var again = await ParseError(repaired.Sql);
                        if (again == null || again.Length < parseError.Length)
                        {
                            repaired.Fixes = (repaired.Fixes ?? new()).Prepend("Corrected a syntax problem found while checking the first draft.").ToList();
                            result = repaired; parseError = again;
                        }
                    }
                }
                bool? readOnly = null;
                if (!string.IsNullOrWhiteSpace(result.Sql))
                    try { readOnly = await _sqlGlotClient.QuerySafeAsync(result.Sql, dialect); } catch { readOnly = null; }
                checks.Add(parseError == null
                    ? new SqlInsightCheck { Label = "Valid SQL", Status = "ok", Detail = $"Parses as {platformLabel} SQL" }
                    : new SqlInsightCheck { Label = "Check syntax", Status = "warn", Detail = parseError.Length > 200 ? parseError[..200] + "…" : parseError });
                if (readOnly != null)
                    checks.Add(readOnly == true
                        ? new SqlInsightCheck { Label = "Read-only", Status = "ok", Detail = "Only reads data" }
                        : new SqlInsightCheck { Label = "Changes data", Status = "warn", Detail = "This statement is not read-only and will be blocked" });
                await Step("Checking the SQL", string.Join(" · ", checks.Skip(1).Select(c => (c.Status == "ok" ? "✓ " : "⚠ ") + Enc(c.Label))), parseError == null ? "success" : "info");

                context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.UserPrompt });
                context.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = result.Summary ?? result.Explanation });
                context.SqlState.LastExecutedSql = result.Sql;
                var dummyRequest = new UserMessageRequest { SessionId = request.SessionId };
                await _sessionManager.FinalizeRequestAsync(context, new OrchestrationResult { Output = result }, dummyRequest);

                // ---- the PulseIQ reasoning trace: data read, business definitions (certified or not), ontology used ----
                AnswerContext? answerTrace = null;
                try
                {
                    var answerService = Context.GetHttpContext()?.RequestServices.GetService<ChatAnswerContextService>();
                    if (answerService != null && !string.IsNullOrWhiteSpace(result.Sql))
                    {
                        var meta = await _sqlGlotClient.ExtractMetadataAsync(new SQLRequest { Sql = result.Sql, Dialect = dialect });
                        var sqlTables = meta?.Tables?.Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? new List<string>();
                        answerTrace = await answerService.BuildAsync(context, sqlTables, result.Sql);
                        if (answerTrace != null) answerTrace.Question = request.UserPrompt;
                        // the rules on the card: those of the tables the SQL reads (and the product-wide ones)
                        if (rulesByTable != null)
                        {
                            var names = sqlTables.Select(t => t.Split('.').Last().Trim('`', '"', '[', ']').ToLowerInvariant()).ToHashSet();
                            var keys = (context.ScopedMetadata ?? new()).Where(t => t.TableVertex?.Name != null && names.Contains(t.TableVertex.Name.ToLowerInvariant()))
                                .Select(t => ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessKnowledge.Key(t.TableVertex.Key)).Append("*").ToList();
                            // the rules that touch what this query does: ranked by the columns and words they share with the SQL
                            // and the question (a grain rule always counts); the others stay out of the card
                            var sqlWords = System.Text.RegularExpressions.Regex.Matches((result.Sql + " " + request.UserPrompt).ToLowerInvariant(), "[a-z][a-z0-9_]{2,}")
                                .Select(x => x.Value).ToHashSet();
                            int Score(string r)
                            {
                                var ws = System.Text.RegularExpressions.Regex.Matches(r.ToLowerInvariant(), "[a-z][a-z0-9_]{2,}").Select(x => x.Value).ToHashSet();
                                return ws.Count(w => w.Contains('_') && sqlWords.Contains(w)) * 3 + ws.Count(w => w.Length > 4 && sqlWords.Contains(w))
                                    + (r.StartsWith("Grain", StringComparison.OrdinalIgnoreCase) ? 2 : 0);
                            }
                            var used = keys.Where(rulesByTable.ContainsKey).SelectMany(k => rulesByTable[k].Split('\n')).Select(r => r.TrimStart('-', ' ')).Where(r => r.Length > 0).Distinct()
                                .Select(r => (r, s: Score(r))).Where(x => x.s >= 2).OrderByDescending(x => x.s).Take(3).Select(x => x.r).ToList();
                            insightContext.RemoveAll(c => c.Kind == "rule");
                            insightContext.AddRange(used.Select(r => new SqlInsightContext { Kind = "rule", Name = r.Length > 260 ? r[..260] + "…" : r, Detail = r }));
                        }
                    }
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Reasoning trace for the SQL assistant could not be built"); }

                var responseChunks = new List<FormatCompoundBaseDto>
                {
                    new FormatSqlInsightDto
                    {
                        Headline = result.Headline,
                        Summary = !string.IsNullOrWhiteSpace(result.Summary) ? result.Summary : result.Explanation,
                        Steps = result.Steps ?? new(),
                        Tables = (result.Tables ?? new()).Where(t => !string.IsNullOrWhiteSpace(t.Name))
                            .Select(t => new SqlInsightTable { Name = t.Name!.Trim('`', '"', '[', ']'), Why = t.Why }).ToList(),
                        Assumptions = result.Assumptions ?? new(),
                        Fixes = result.Fixes ?? new(),
                        Checks = checks,
                        // with the reasoning trace above, the card keeps only the rules (definitions and ontology are in the trace)
                        Context = answerTrace != null ? insightContext.Where(c => c.Kind == "rule").ToList() : UsedContext(insightContext, result),
                    }
                };

                if (answerTrace != null) responseChunks.Insert(0, new FormatAnswerContextDto { Data = answerTrace });
                var formattedSql = SqlFormatterHelper.Format(result.Sql);
                responseChunks.Add(new FormatSqlDto
                {
                    Title = (result.Fixes?.Count ?? 0) > 0 ? "Corrected Query" : "Generated Query",
                    Data = formattedSql
                });
                responseChunks.Add(new FormatButtonsDto
                {
                    Justify = "right",
                    Data = new List<FormatButtonsDto.ButtonItem>
                    {
                        // the query is put in the editor and run as soon as the answer arrives (the result opens on its chart);
                        // these put it back after an edit, or run it again
                        new FormatButtonsDto.ButtonItem { Html = "Open in editor", Color = "base", Action = new ResponseActionDto { Type = "set", Value = formattedSql } },
                        new FormatButtonsDto.ButtonItem { Html = "Run again", Color = "base", Action = new ResponseActionDto { Type = "run", Value = formattedSql } },
                    }
                });
                // next questions, one click each (sent as a new request with this SQL as the starting point)
                var followups = (result.Followups ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)).Take(3).ToList();
                if (followups.Count > 0)
                    responseChunks.Add(new FormatListDto
                    {
                        Title = "Ask next",
                        Data = followups.Select(f => new FormatListDto.ListItem { Html = Enc(f), Action = new ResponseActionDto { Type = "follow", Prompt = f } }).ToList()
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
                // the AI provider refused the call (no credit, bad key, rate limit): say so plainly, not as a raw API dump
                var m = ex.Message ?? "";
                var friendly =
                    m.Contains("credit balance", StringComparison.OrdinalIgnoreCase) || m.Contains("billing", StringComparison.OrdinalIgnoreCase)
                        ? "PulseIQ can't reach its AI model right now: the AI provider account is out of credit. An administrator can add credit, or pick another model under <b>Settings → AI Models</b>. Your query and results are unchanged."
                    : m.Contains("rate limit", StringComparison.OrdinalIgnoreCase) || m.Contains("429")
                        ? "PulseIQ's AI model is busy right now (rate limit). Please try again in a minute."
                    : m.Contains("401") || m.Contains("authentication", StringComparison.OrdinalIgnoreCase) || m.Contains("api key", StringComparison.OrdinalIgnoreCase)
                        ? "PulseIQ can't sign in to its AI provider (the API key was refused). An administrator can check it under <b>Settings → AI Models</b>."
                        : $"I couldn't write that query: {System.Net.WebUtility.HtmlEncode(m.Length > 300 ? m[..300] + "…" : m)}";
                return new Conversation
                {
                    Type = "error",
                    Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = friendly } }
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
                    _logger.LogWarning("Product not found for connection {ConnectionId}. ProductId: {ProductId}, RepoId: {RepoId}", connectionId, productId, LogSafe.Clean(repositoryIdStr));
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

            if (await ReadOnlyAsync(baseSql, context.Connection.PlatformName) is not null) return new List<string>();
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

    public class SqlResultExplainRequest
    {
        public string SessionId { get; set; }
        public string RepoId { get; set; }
        public string? Question { get; set; }
        public string? Sql { get; set; }
        /// <summary>JSON: exact facts over the whole result (row count, per-measure total/avg/min/max and where).</summary>
        public string? Facts { get; set; }
        /// <summary>JSON: the first rows.</summary>
        public string? Sample { get; set; }
        public long RowCount { get; set; }
        public int ColumnCount { get; set; }
        public SourceRequest Source { get; set; }
    }

    public class SqlAssistRequest
    {
        public string SessionId { get; set; }
        public string RepoId { get; set; } // e.g., "Table/123"
        public string UserPrompt { get; set; } // e.g., "Change the filter to 2024"
        public string? CurrentSql { get; set; } // The existing code

        public SourceRequest Source { get; set; }

        /// <summary>Set while the Pivot tab is open: the result's columns and the layout now shown; the answer is a layout change</summary>
        public SqlAssistPivot? Pivot { get; set; }
    }

    public class SqlAssistPivot
    {
        public List<SqlAssistantTool.PivotColumnInfo> Columns { get; set; } = new();
        /// <summary>The current layout as JSON text</summary>
        public string? Layout { get; set; }
    }

   
    #endregion
}
