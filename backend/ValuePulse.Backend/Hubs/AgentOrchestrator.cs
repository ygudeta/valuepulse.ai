using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.Threads;
using Valuepulse.Backend.Agents.Agents.Intent;
using ValuePulse.Backend.API.Hubs.Mapper;
using System.Text.Json;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Services.DataQuality;
using Valuepulse.Backend.Agents.Agents;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Catalog;
using Microsoft.Extensions.DependencyInjection;

public class AgentOrchestrator
{
    private readonly IHubContext<AgentHub> _hubContext;
    private readonly ILogger<AgentOrchestrator> _logger;
    private readonly ArangoGraphService _graphService; // Add Arango Service

    // --- Core Agents ---
    private readonly IntentAgent _intentAgent;
    private readonly ChatAgent _chatAgent;
    private readonly SqlAgent _sqlAgent;
    private readonly DashboardAgent _dashboardAgent;
    private readonly ExplorationAgent _explorationAgent;

    // --- Tools ---
    private readonly MetadataGroundingTool _metadataGroundingTool;
    private readonly SemanticAnalystTool _semanticAnalystTool;
    private readonly SummaryTool _summaryTool; // Add Summary Tool

    // --- Services ---
    private readonly IAgentResponseMapper _responseMapper;
    private readonly RepositoryService _repositoryService;
    private readonly RepositoryQualityLoader _repositoryQualityLoader;
    private readonly SqlGlotClient _sqlGlotClient;
    private readonly ChatAnswerContextService _answerContext;
    private readonly ChatResearchService _research;
    private readonly ICurrentUserContext _currentUser;
    private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory _scopes;

    public AgentOrchestrator(
        IHubContext<AgentHub> hubContext,
        ILogger<AgentOrchestrator> logger,
        ArangoGraphService graphService,
        IntentAgent intentAgent,
        ChatAgent chatAgent,
        SqlAgent sqlAgent,
        DashboardAgent dashboardAgent,
        ExplorationAgent explorationAgent,
        MetadataGroundingTool metadataGroundingTool,
        SemanticAnalystTool semanticAnalystTool,
        SummaryTool summaryTool,
        IAgentResponseMapper responseMapper,
        RepositoryService repositoryService,
        RepositoryQualityLoader repositoryQualityLoader,
        SqlGlotClient sqlGlotClient,
        ICurrentUserContext currentUser,
        ChatAnswerContextService answerContext,
        ChatResearchService research,
        Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        _answerContext = answerContext;
        _research = research;
        _hubContext = hubContext;
        _logger = logger;
        _graphService = graphService;
        _intentAgent = intentAgent;
        _chatAgent = chatAgent;
        _sqlAgent = sqlAgent;
        _dashboardAgent = dashboardAgent;
        _explorationAgent = explorationAgent;
        _metadataGroundingTool = metadataGroundingTool;
        _semanticAnalystTool = semanticAnalystTool;
        _summaryTool = summaryTool;
        _responseMapper = responseMapper;
        _repositoryService = repositoryService;
        _repositoryQualityLoader = repositoryQualityLoader;
        _sqlGlotClient = sqlGlotClient;
        _currentUser = currentUser;
    }

    // In AgentOrchestrator.cs

    // per-answer phase timings (ms), logged once per message as "PulseIQ timing ..." so latency can be split into
    // routing, query (SQL + rows), summary, chart selection and saving
    private static readonly System.Threading.AsyncLocal<Dictionary<string, long>> _timing = new();
    private static void Mark(string phase, long ms) { var t = _timing.Value; if (t != null) t[phase] = (t.TryGetValue(phase, out var v) ? v : 0) + ms; }

    public async Task<OrchestrationResult> ProcessAsync(OrchestrationContext context)
    {
        await ApplyCompanyCertifiedModeAsync(context);
        _timing.Value = new Dictionary<string, long>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { return await ProcessTimedAsync(context); }
        finally
        {
            var t = _timing.Value;
            t["total"] = clock.ElapsedMilliseconds;
            _logger.LogInformation("PulseIQ timing product={Product} path={Path} {Phases} q={Question}",
                ProductOf(context), t.ContainsKey("path_engine") ? "engine" : t.ContainsKey("path_walk") ? "walk" : "other",
                string.Join(" ", t.Where(kv => !kv.Key.StartsWith("path_")).Select(kv => $"{kv.Key}={kv.Value}")),
                (context.Message ?? "").Length > 80 ? context.Message[..80] : context.Message);
        }
    }

    /// <summary>
    /// Every entry point (chat hub, PulseIQ page, dispatcher) is bound by the company default: On forces the mode,
    /// Off clears it whatever the client sent, "Let people choose" keeps the chat's toggle for this question.
    /// </summary>
    private async Task ApplyCompanyCertifiedModeAsync(OrchestrationContext context)
    {
        // the check flag belongs to one question; the session context is reused for the next one
        context.CertifiedChecked = false;
        using var scope = _scopes.CreateScope();
        var mode = await ValuePulse.Backend.API.Controllers.CertifiedSourcesController.CompanyModeAsync(
            scope.ServiceProvider, context.TenantId > 0 ? context.TenantId.ToString() : null);
        var effective = CertifiedSourcesPolicy.Effective(mode, context.CertifiedOnly);
        // with no company on the context its setting is unknown, so a mode already on is never cleared
        context.CertifiedOnly = context.TenantId > 0 ? effective : effective || context.CertifiedOnly;
    }

    private async Task<OrchestrationResult> ProcessTimedAsync(OrchestrationContext context)
    {
        EngineStart? early = null;
        try { return await ProcessRoutedAsync(context, () => early, e => early = e); }
        finally
        {
            // an engine started alongside routing that no answer used: stop it and free its scope when it ends
            if (early != null) { early.Cts.Cancel(); var e = early; _ = e.Task.ContinueWith(_ => { e.Scope.Dispose(); e.Cts.Dispose(); }); }
        }
    }

    private async Task<OrchestrationResult> ProcessRoutedAsync(OrchestrationContext context, Func<EngineStart?> getEarly, Action<EngineStart?> setEarly)
    {
        EngineStart? early;
        OrchestrationResult result;
        var phase = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            //context.ReportProgressAsync = async (step, status, payload) =>
            //{
            //    // 1. Send to UI: Use "ReceiveFlowState" and match the JS property names
            //    // Note: We map 'payload' to 'data' to match your UI code
            //    await _hubContext.Clients.Group(context.SessionId)
            //        .SendAsync("ReceiveReasoningStep", new
            //        {
            //            step = step,
            //            status = status,
            //            data = payload,
            //            timestamp = DateTime.UtcNow
            //        });
            //};

            // "Certified sources only": before anything runs against the data, the chat's product and its assets must all be
            // certified; otherwise the answer is the plain refusal and no query is made. Deep research composes its own
            // metrics from many queries, so it is not offered in this mode.
            if (context.CertifiedOnly)
            {
                var declined = context.Mode == "research"
                    ? CertifiedRefusal(context, "Deep research builds its own metrics, so it isn't available when only certified sources are allowed.", null)
                    : await CertifiedGateAsync(context);
                if (declined != null)
                {
                    await PersistThreadAsync(context, declined);
                    return await FinalizeOutput(declined, context);
                }
            }

            // 0. DEEP RESEARCH: a planned, multi-step analysis with a cited report (chosen by the user)
            if (context.Mode == "research")
            {
                await context.ReportProgressAsync("Understanding your question...", "working", null);
                result = await _research.RunAsync(context);
                if (result.Success && result.Output != null)
                    await PersistThreadAsync(context, result);
                return await FinalizeOutput(result, context);
            }

            // 0b. A question about a table's catalog details (description, tags, owner) is answered from what the catalog
            // sync stored, marked "From source", under the caller's read check: no routing model, no SQL engine.
            var sourceDetails = await SourceDetailsAnswerAsync(context);
            if (sourceDetails != null)
            {
                Mark("path_source_details", 1);
                context.IntentInfo = new IntentAgentResponse { Intent = Intent.SchemaExploration, Confidence = 1, Reasoning = "Catalog details of a table, from the source" };
                result = CertifiedUnchecked(context, sourceDetails);
                if (result.Success && result.Output != null) await PersistThreadAsync(context, result);
                return await FinalizeOutput(result, context);
            }

            // 1. ROUTE. The SQL engine starts at the same time when the chat is about a data product: most product questions
            // are data questions, and the engine doesn't depend on the route. It is cancelled if the route goes elsewhere.
            early = context.Mode == "research" ? null : StartEngine(context);
            setEarly(early);
            await context.ReportProgressAsync("Understanding your question...", "working", null);
            var intentResponse = await _intentAgent.DetermineIntentAsync(context);
            Mark("route", phase.ElapsedMilliseconds);

            // State-Gate Logic
            if ((intentResponse.Intent == Intent.DrillDown || intentResponse.Intent == Intent.DataInvestigation) &&
                string.IsNullOrWhiteSpace(context.SqlState?.LastExecutedSql))
            {
                _logger.LogInformation("State-Gate: Downgrading {Intent} to DataAnalysis.", intentResponse.Intent);
                intentResponse.Intent = Intent.DataAnalysis;
            }

            await context.ReportProgressAsync("Identifying relevant data...", "working", null);
            context.IntentInfo = intentResponse;

            // 2. DELEGATE
            switch (intentResponse.Intent)
            {
                // --- SEMANTIC ANALYST PATH (Structured Output with Rich Buttons) ---
                case Intent.TechnicalQnA when context.CertifiedOnly:
                    // definitions and generated SQL come from the semantic layer, which isn't certified
                    result = CertifiedRefusal(context, "Definitions and generated queries come from the semantic layer, which isn't certified.", null);
                    break;

                case Intent.TechnicalQnA:
                    //await ReportStep(context, "Consulting business definitions...");
                    await context.ReportProgressAsync("Reviewing business definitions...", "working", null);

                    var analystResult = await _semanticAnalystTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "user_query", context.Message }
                }, context);

                    var chunks = new List<FormatCompoundBaseDto>();

                    if (analystResult is SemanticAnalystTool.AnalystResponseDto dto)
                    {
                        // A. Add Markdown Explanation
                        chunks.Add(new FormatMarkdownDto { Data = dto.Explanation ?? "No explanation generated." });

                        // B. Add SQL Block and Execution Button
                        if (!string.IsNullOrWhiteSpace(dto.ExecutableSql))
                        {
                            chunks.Add(new FormatSqlDto
                            {
                                Title = "Generated SQL",
                                Data = SqlFormatterHelper.Format(dto.ExecutableSql)
                            });

                            chunks.Add(new FormatButtonsDto
                            {
                                Justify = "left",
                                Data = new List<FormatButtonsDto.ButtonItem>
                            {
                                new FormatButtonsDto.ButtonItem
                                {
                                    Html = "⚡ Run this Query",
                                    Color = "primary",
                                    Action = new ResponseActionDto
                                    {
                                        Type = "execute_query",
                                        Value = dto.ExecutableSql
                                    }
                                }
                            }
                            });
                        }

                        // C. Add Dashboard Creation Button
                        if (!string.IsNullOrWhiteSpace(dto.DashboardPrompt))
                        {
                            // --- RECONSTRUCT PRODUCT ENTITY FROM CONTEXT ---
                            // Get the primary dataset the user is chatting with.
                            var primaryDataset = context.Datasets?.FirstOrDefault();

                            // Extract the original source request stored during session creation.
                            var sourceRequest = (primaryDataset?.Source as SourceRecord)?.ToSourceRequest();

                            var productEntity = new
                            {
                                // Use the entity ID from the original source request.
                                id = sourceRequest?.Entity ?? "unknown-product-id",

                                // The 'Name' in Datasets is the user-facing Product Name.
                                name = primaryDataset?.Name ?? "Generated Dashboard",

                                // Infer 'kit' from whether there are multiple datasets (360) or one (asset).
                                kit = (context.Datasets?.Count > 1) ? "360" : "asset",

                                created = DateTime.UtcNow, // Use current time as creation date is not stored

                                note = $"Dashboard based on prompt: '{dto.DashboardPrompt}'"
                            };
                            // --- END RECONSTRUCTION ---

                            chunks.Add(new FormatButtonsDto
                            {
                                Justify = "left",
                                Data = new List<FormatButtonsDto.ButtonItem>
                                {
                                    new FormatButtonsDto.ButtonItem
                                    {
                                        Html = "📊 Create Dashboard",
                                        Color = "primary",
                                        Action = new ResponseActionDto
                                        {
                                            Type = "create_dashboard",
                                            Prompt = null,
                                            Reference = null,
                                            Value = new
                                            {
                                                auto = true,
                                                prompt = dto.DashboardPrompt,
                                                source = new
                                                {
                                                    from = "product",
                                                    entity = productEntity
                                                }
                                            },
                                            Target = null
                                        }
                                    }
                                }
                            });
                        }
                    }
                    else
                    {
                        // Fallback
                        chunks.Add(new FormatMarkdownDto { Data = analystResult?.ToString() ?? "Error in analysis." });
                    }

                    result = new OrchestrationResult
                    {
                        Success = true,
                        Output = new Conversation { Type = "response", Chunks = chunks }
                    };
                    break;

                // --- SQL & ANALYSIS GROUP ---
                case Intent.DataAnalysis:
                case Intent.DrillDown:
                case Intent.DataInvestigation:
                    // await RunMetadataGrounding(context);
                    if (intentResponse.Intent == Intent.DataInvestigation)
                        //await ReportStep(context, "Investigating what is driving the change...");
                        await context.ReportProgressAsync("Investigating what is driving the change...", "working", null);
                    else if (intentResponse.Intent == Intent.DrillDown)
                        //await ReportStep(context, "Refining query level of detail...");
                        await context.ReportProgressAsync("Breaking the results down further...", "working", null);
                    // DataAnalysis: "Identifying relevant data..." already reported; SqlAgent continues with generation/execution steps.

                    {
                        // the ontology traces the question first: when it finds rows it is the answer (KPI path, explanation,
                        // graph for multi-step paths); when it can't plan one, the SQL answer runs as before
                        // Data questions: the ontology-grounded SQL engine answers first (exact grain, columns and rows);
                        // the ontology trace is the fallback, then the classic SQL agent. PULSEIQ_ANSWER_ORDER=walk-first
                        // restores trace-first.
                        OrchestrationResult? answer = null;
                        if (intentResponse.Intent == Intent.DataAnalysis)
                        {
                            var walkFirst = string.Equals(Environment.GetEnvironmentVariable("PULSEIQ_ANSWER_ORDER"), "walk-first", StringComparison.OrdinalIgnoreCase);
                            if (walkFirst)
                            {
                                var traced = TraceAsync(context);
                                answer = traced == null ? null : await FinishTraceAsync(traced, context);
                                answer ??= await EngineAnswerAsync(context);
                            }
                            else
                            {
                                var started = getEarly(); setEarly(null);
                                answer = await EngineAnswerAsync(context, started);
                                if (answer == null)
                                {
                                    var walkClock = System.Diagnostics.Stopwatch.StartNew();
                                    var traced = TraceAsync(context);
                                    answer = traced == null ? null : await FinishTraceAsync(traced, context);
                                    Mark("walk", walkClock.ElapsedMilliseconds);
                                    if (answer != null) Mark("path_walk", 1);
                                }
                            }
                        }
                        if (answer == null)
                        {
                            var agentClock = System.Diagnostics.Stopwatch.StartNew();
                            result = await _sqlAgent.ExecuteAsync(context);
                            Mark("sql_agent", agentClock.ElapsedMilliseconds);
                        }
                        else result = answer;
                    }
                    break;

                // --- EXPLORATION GROUP ---
                case Intent.SchemaExploration:
                    await ReportStep(context, "Exploring database schema...");
                    //await context.ReportProgressAsync("Exploring available data...", "working", null);
                    // a chat about a data product: what the product holds, from its ontology; a question about one table or
                    // its columns (and chats without a product) go to the schema tools
                    result = await ProductOverviewAsync(context) ?? await _explorationAgent.ExecuteAsync(context);
                    break;

                // --- CHAT GROUP ---
                case Intent.GeneralChat when context.CertifiedOnly:
                case Intent.Unknown when context.CertifiedOnly:
                    // the model would answer from its own knowledge, with no certified source behind it
                    result = CertifiedRefusal(context, "This isn't a question about the data in a certified product, and a general answer wouldn't come from certified sources.", null);
                    break;

                case Intent.GeneralChat:
                case Intent.Unknown:
                default:
                    await context.ReportProgressAsync("Preparing your response...", "working", null);
                    result = await _chatAgent.ExecuteAsync(context);

                    if (result.RequiresReRoute && result.ReRouteToIntent == "DataAnalysis")
                    {
                        _logger.LogInformation("ChatAgent escalated to DataAnalysis for session {SessionId}", context.SessionId);
                        await context.ReportProgressAsync("This looks like a data question, preparing the analysis...", "working", null);
                        context.IntentInfo = new IntentAgentResponse
                        {
                            Intent = Intent.DataAnalysis,
                            Confidence = 0.8,
                            Reasoning = "Escalated from ChatAgent"
                        };
                        // await RunMetadataGrounding(context);
                        result = await _sqlAgent.ExecuteAsync(context);
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in orchestration for session {SessionId}", context.SessionId);
            result = new OrchestrationResult
            {
                Output = FriendlyFailure(ex),
                ShouldTerminate = true,
                Success = false
            };
        }

        phase.Restart();
        // 3. POST-PROCESSING (Lineage and ontology tabs), before saving: a reopened chat shows the same tabs as the live answer
        if (result.Success && result.Output is RichAgentResult &&
            (context.IntentInfo.Intent == Intent.DataAnalysis ||
             context.IntentInfo.Intent == Intent.DrillDown ||
             context.IntentInfo.Intent == Intent.DataInvestigation))
        {
            await TryAttachLineageAsync(context, result, explicitTableKey: null);
        }
        result = CertifiedUnchecked(context, result);

        if (result.Success && result.Output != null)
        {
            await PersistThreadAsync(context, result);
        }
        Mark("lineage_save", phase.ElapsedMilliseconds);

        // 4. FINALIZE 
        phase.Restart();
        var final = await FinalizeOutput(result, context);
        Mark("finalize", phase.ElapsedMilliseconds);
        return final;
    }

    // NOTE: You will also need a small helper class/method to deserialize the SourceRecord 
    // if it doesn't already exist. You can place this inside the Orchestrator or a helper file.


    /// <summary>The 360 product this chat is about (null for asset/repository chats).</summary>
    internal static long? ProductOf(OrchestrationContext context)
    {
        foreach (var s in context.Sources ?? new())
            if (string.Equals(s?.From, "product", StringComparison.OrdinalIgnoreCase) && long.TryParse(s.Entity?.ToString(), out var id))
                return id;
        var src = (context.Datasets?.FirstOrDefault()?.Source as SourceRecord)?.ToSourceRequest();
        return string.Equals(src?.From, "product", StringComparison.OrdinalIgnoreCase) && long.TryParse(src?.Entity?.ToString(), out var pid) ? pid : null;
    }

    // ---- "Certified sources only" ------------------------------------------------------------------------------

    /// <summary>
    /// The plain refusal: "I can't answer this from certified data." plus one line on why. Reasoning shows the mode was
    /// on and that nothing was used; an uncertified product that may hold the answer is named "not certified, not used".
    /// </summary>
    private static OrchestrationResult CertifiedRefusal(OrchestrationContext context, string reason, IEnumerable<string>? uncertifiedProducts)
    {
        var notUsed = (uncertifiedProducts ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().Take(3).ToList();
        var info = new CertifiedSourcesInfo { Refused = true, Reason = reason, NotUsed = notUsed };
        var chunks = new List<FormatCompoundBaseDto>
        {
            new FormatHtmlDto { Data = HtmlText(CertifiedSourcesPolicy.RefusalText(reason, notUsed)) },
            new FormatAnswerContextDto { Data = new AnswerContext { Question = context.Message, Certified = info } },
        };
        return new OrchestrationResult { Success = true, Output = new Conversation { Type = "response", Chunks = chunks } };
    }

    /// <summary>
    /// Before any query: the chat's product and every asset of it must be certified and not archived. A product whose
    /// status can't be read counts as uncertified. Returns the refusal, or null when the chat may go ahead.
    /// </summary>
    private async Task<OrchestrationResult?> CertifiedGateAsync(OrchestrationContext context)
    {
        try
        {
            var productId = ProductOf(context);
            if (productId == null)
                return CertifiedRefusal(context, "This chat isn't about a certified data product.", null);
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            var top = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
                Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.Products).Where(p => p.Id == productId.Value).Select(p => new { p.Id, p.Name, p.Assets, p.Status, p.CertificationJson }));
            if (top == null)
                return CertifiedRefusal(context, "This chat isn't about a certified data product.", null);
            var assetIds = (top.Assets ?? new List<long>()).Where(a => a != top.Id).Distinct().ToList();
            var assets = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.Products).Where(p => assetIds.Contains(p.Id)).Select(p => new { p.Id, p.Name, p.Status, p.CertificationJson }));
            var all = new[] { (top.Name, top.Status, top.CertificationJson) }.Concat(assets.Select(a => (a.Name, a.Status, a.CertificationJson))).ToList();
            var uncertified = all.Where(p => !CertifiedSourcesPolicy.IsCertifiedProduct(p.Status, CertifiedSourcesPolicy.CertificationStatusOf(p.CertificationJson)))
                .Select(p => System.Text.RegularExpressions.Regex.Replace(p.Name ?? "", @"\s+Product$", "")).ToList();
            if (uncertified.Count == 0) return null;
            var chatName = System.Text.RegularExpressions.Regex.Replace(top.Name ?? "This product", @"\s+Product$", "");
            return CertifiedRefusal(context,
                uncertified.Count == 1 && uncertified[0] == chatName ? $"{chatName} isn't a certified data product." : $"Not every data product behind {chatName} is certified.",
                uncertified);
        }
        catch (Exception ex) when (!ProviderUnavailable(ex))
        {
            _logger.LogWarning(ex, "Certification could not be checked; treating the product as uncertified");
            return CertifiedRefusal(context, "Its certification couldn't be confirmed, so it is treated as not certified.", null);
        }
    }

    /// <summary>
    /// After the SQL ran: the refusal when the answer used something uncertified (a metric from the semantic layer only,
    /// one composed by AI, an asset that isn't certified) or when its sources couldn't be checked; null when all was certified.
    /// </summary>
    private static OrchestrationResult? CertifiedViolation(AnswerContext? answer)
    {
        var context = new OrchestrationContext { Message = answer?.Question };
        if (answer?.Certified == null)
            return CertifiedRefusal(context, "Its sources couldn't be checked, so it is treated as not certified.", null);
        if (!answer.Certified.Refused) return null;
        return CertifiedRefusal(context, answer.Certified.Reason ?? "It would need a metric that isn't certified.", answer.Certified.NotUsed);
    }

    /// <summary>
    /// "Certified sources only", whatever path answered a data question: an answer whose SQL, tables and metrics were not
    /// checked after the query ran (a path that has no check, or one that skipped it) is replaced by the plain refusal.
    /// The gate before the query only knows the chat's product; this is what holds when the SQL read something else.
    /// </summary>
    private static OrchestrationResult CertifiedUnchecked(OrchestrationContext context, OrchestrationResult result)
    {
        if (!context.CertifiedOnly || context.CertifiedChecked || !result.Success || result.Output == null) return result;
        // every intent, not only the data ones: a KPI fast lane or any other path that returns an answer without the check is refused too
        var refused = result.Output is Conversation c && (c.Chunks ?? new()).OfType<FormatAnswerContextDto>().Any(a => a.Data?.Certified?.Refused == true);
        return refused ? result : CertifiedRefusal(context, "Its sources couldn't be checked, so it is treated as not certified.", null);
    }

    private sealed record Trace(long ProductId, Task<ValuePulse.Backend.Models.API.Semantic.InvestigationResult?> Task);

    /// <summary>Starts the ontology investigation of the question (null when the chat isn't about a product with an ontology).</summary>
    private Trace? TraceAsync(OrchestrationContext context)
    {
        // the ontology walk composes its own measures along the path, which are not certified metrics
        if (context.CertifiedOnly) return null;
        var productId = ProductOf(context);
        if (productId == null || string.IsNullOrWhiteSpace(context.Message)) return null;
        var question = context.Message;
        // the previous question asked in this chat (for follow-ups)
        var previous = context.ConversationHistory?
            .Where(h => string.Equals(h.Role, "user", StringComparison.OrdinalIgnoreCase) && !string.Equals(h.Content, question, StringComparison.Ordinal))
            .Select(h => h.Content).LastOrDefault();
        var task = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var data = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.IOntologyGraphExplorerService>();
                return await data.InvestigateAsync(productId.Value.ToString(),
                    new ValuePulse.Backend.Models.API.Semantic.InvestigationRequest
                    {
                        Question = question, MinSteps = 1, Previous = previous,
                        // the planned path, drawn in the thinking panel while the queries run
                        OnPlanned = preview => ReportOntologyPathAsync(context, preview),
                    }, default);
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Ontology trace skipped for product {Product}", productId);
                return null;
            }
        });
        return new Trace(productId.Value, task);
    }

    private static readonly System.Text.RegularExpressions.Regex RateWords = new(
        @"\b(rate|rates|ratio|share|percent|percentage|pct|%|proportion|on[- ]?time|otp|load factor|utili[sz]ation|average|avg|per (flight|passenger|day|seat))\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly System.Text.RegularExpressions.Regex ProxyWords = new(
        @"\b(proxy|derive[ds]?|no (explicit )?(flag|column|field)|not (recorded|stored)|would need a (rule|definition)|isn'?t (recorded|stored))\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// The question asks for a rate, share or average and the trace answered with a proxy or "not in the data" for it:
    /// the SQL agent (which computes standard metrics from columns with the company's definitions) answers instead.
    /// </summary>
    public static bool NeedsComputedMetric(string? question, ValuePulse.Backend.Models.API.Semantic.InvestigationResult r)
    {
        if (string.IsNullOrWhiteSpace(question) || !RateWords.IsMatch(question)) return false;
        var said = string.Join(" ", (r.NotInData ?? new()).Concat(new[] { r.Reading, r.Headline }).Where(x => !string.IsNullOrWhiteSpace(x)));
        return ProxyWords.IsMatch(said) || System.Text.RegularExpressions.Regex.IsMatch(r.Headline ?? "", @"\b(can'?t|cannot) (say|tell|compute|calculate)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static readonly System.Text.RegularExpressions.Regex CantWords = new(
        @"\b(can'?t|cannot|could ?not|unable to|isn'?t able to|not able to)\b[^.]{0,60}\b(name|say|tell|confirm|compute|calculate|count|list|give|single out|split|break|answer|determine|identify)|\bno [a-z-]+ (breakdown|split) (was|is)\b|\bnot (counted|returned)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The traced answer's headline admits it doesn't answer the question.</summary>
    public static bool CouldNotAnswer(ValuePulse.Backend.Models.API.Semantic.InvestigationResult r) =>
        !string.IsNullOrWhiteSpace(r.Headline) && CantWords.IsMatch(r.Headline);

    /// <summary>Thinking panel: the entities and relationships of the planned ontology path, as a small graph.</summary>
    private static async Task ReportOntologyPathAsync(OrchestrationContext context, ValuePulse.Backend.Models.API.Semantic.OntologyTracePreview preview)
    {
        if (preview?.Nodes == null || preview.Nodes.Count == 0 || context.ReportProgressAsync == null) return;
        var path = preview.Nodes.Where(n => n.Step != null).OrderBy(n => n.Step).Select(n => n.Name).ToList();
        var thought = new ValuePulse.Backend.API.Hubs.Model.ReasoningEvent
        {
            Steps = new()
            {
                new ValuePulse.Backend.API.Hubs.Model.ReasoningStep
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = path.Count > 1 ? $"Ontology path: {string.Join(" → ", path)}" : $"Ontology: {path.FirstOrDefault() ?? preview.Nodes[0].Name}",
                    Flag = "ontology",
                    Status = "success",
                    Created = DateTime.UtcNow,
                    Graph = preview,
                },
            },
        };
        await context.ReportProgressAsync(thought.Steps[0].Title, "success", thought);
    }

    /// <summary>
    /// "Tell me about the data" in a product chat: a short description, the entities (rows, columns) and how they relate,
    /// and starter questions, all from the product's ontology. Null when there's no product, the question is about one
    /// table or column, or the overview fails (the schema tools answer then).
    /// </summary>
    private async Task<OrchestrationResult?> ProductOverviewAsync(OrchestrationContext context)
    {
        var productId = ProductOf(context);
        if (productId == null) return null;
        ValuePulse.Backend.API.Service.ProductOverview o;
        try
        {
            await context.ReportProgressAsync("Reading the product's ontology...", "working", null);
            using var scope = _scopes.CreateScope();
            var engine = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.IOntologyGraphExplorerService>();
            o = await engine.DescribeProductAsync(productId.Value.ToString(), context.Message);
        }
        catch (Exception ex)
        {
            if (ProviderUnavailable(ex)) throw;
            _logger.LogInformation(ex, "Product overview skipped for product {Product}", productId);
            return null;
        }
        if (o == null || !o.Success) return null;
        await context.ReportProgressAsync($"Found {o.Entities.Count} entities and {o.Links.Count} relationships", "success", null);
        FormatTableDto Table(List<string> columns, IEnumerable<List<string>> rows)
        {
            var r = rows.ToList();
            return new FormatTableDto { Data = new FormatTableDto.ViewTableDto { Columns = columns, Rows = r, Limit = r.Count } };
        }
        var entities = Table(new() { "Entity", "Rows", "Columns", "Table", "Description" },
            o.Entities.Select(e => new List<string> { e.Name, e.Rows is long n ? n.ToString("N0") : "", e.Columns.ToString(), e.Table ?? "", e.Description ?? "" }));
        var links = Table(new() { "From", "Relationship", "To" }, o.Links.Select(l => new List<string> { l.From, l.Verb ?? "", l.To }));
        var chunks = new AgentResponseBuilder()
            .WithHtml(HtmlText(o.Summary ?? ""))
            .AddTabs(o.Links.Count > 0 ? new List<FormatCompoundBaseDto> { entities, links } : new List<FormatCompoundBaseDto> { entities },
                     o.Links.Count > 0 ? new List<string> { "Entities", "Relationships" } : new List<string> { "Entities" })
            .WithSuggestions(o.Questions.Select(q => new SuggestedAction { DisplayText = q, Payload = q }), "Try asking")
            .Build();
        return new OrchestrationResult { Success = true, Output = new Conversation { Type = "response", Chunks = chunks } };
    }

    /// <summary>
    /// "What is the description / what are the tags / who owns table X?" about a table in this chat's scope: the synced
    /// catalog details (SourceDetailsAnswer), read with the asker's existing permission: the chat's data product
    /// (productDetailsRead) or the table itself (repositoryDetailsRead, the asset page's rule). Null when the question
    /// isn't one, nothing is synced for the table, or the asker isn't known (the usual route answers then).
    /// </summary>
    private async Task<OrchestrationResult?> SourceDetailsAnswerAsync(OrchestrationContext context)
    {
        if (SourceDetailsAnswer.Asks(context.Message) == SourceDetailsAnswer.Wants.None) return null;
        try
        {
            using var scope = _scopes.CreateScope();
            var sp = scope.ServiceProvider;
            var user = CurrentUserContext.HubUser.Value ?? sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>()?.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return null;
            if (!long.TryParse(user.FindFirst("company_id")?.Value, out var companyId) || companyId <= 0) return null;
            if (context.TenantId > 0 && context.TenantId != companyId) return null;
            var access = sp.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
            var tables = sp.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>();
            var productId = ProductOf(context);
            var answer = await SourceDetailsAnswer.TryAnswerAsync(sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>(), companyId,
                context.Message, context.ScopedMetadata, SourceDetailsAnswer.ReadCheck(access, tables, productId, user));
            if (answer == null) return null;
            await context.ReportProgressAsync(answer.Denied ? "Checking access to the table..." : $"Reading the catalog details of {answer.TableName}...", answer.Denied ? "error" : "success", null);
            var chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = answer.Html } };
            return new OrchestrationResult { Success = true, Output = new Conversation { Type = "response", Chunks = chunks } };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogInformation(ex, "Catalog details answer skipped; routing as usual");
            return null;
        }
    }

    /// <summary>Text for an HTML chunk: markup escaped, but apostrophes and quotes kept as they are (the chat renders
    /// entities like &amp;#39; literally).</summary>
    private static string HtmlText(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "").Replace("&#39;", "'").Replace("&quot;", "\"");

    /// <summary>A SQL engine run started ahead of its answer (alongside routing), with its own scope.</summary>
    private sealed class EngineStart
    {
        public Task<ValuePulse.Backend.API.Service.SqlEngineAnswer> Task { get; init; } = null!;
        public IServiceScope Scope { get; init; } = null!;
        public ValuePulse.Backend.API.Service.IOntologyGraphExplorerService Engine { get; init; } = null!;
        public CancellationTokenSource Cts { get; init; } = null!;
        public System.Diagnostics.Stopwatch Clock { get; init; } = null!;
        public long ProductId { get; init; }
        /// <summary>The previous turn's query the run was given (null when none is carried).</summary>
        public string? PreviousSql { get; init; }
    }

    /// <summary>The last executed SQL, only if it was produced for <paramref name="previousUserMessage"/> (the immediately
    /// preceding user turn); otherwise null so unrelated filters are never carried.</summary>
    public static string? PreviousTurnSql(SqlContext? state, string? previousUserMessage)
    {
        if (state == null || string.IsNullOrWhiteSpace(state.LastExecutedSql) || string.IsNullOrWhiteSpace(previousUserMessage)) return null;
        return string.Equals(state.LastExecutedSqlQuestion?.Trim(), previousUserMessage.Trim(), StringComparison.Ordinal) ? state.LastExecutedSql : null;
    }

    /// <summary>Starts the SQL engine on this chat's product (without its summary: that is written alongside the chart).
    /// Null when the chat isn't about a product, the engine is off (PULSEIQ_SQL_ENGINE=off) or traces go first.</summary>
    private EngineStart? StartEngine(OrchestrationContext context)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("PULSEIQ_SQL_ENGINE"), "off", StringComparison.OrdinalIgnoreCase)) return null;
        if (string.Equals(Environment.GetEnvironmentVariable("PULSEIQ_ANSWER_ORDER"), "walk-first", StringComparison.OrdinalIgnoreCase)) return null;
        var productId = ProductOf(context);
        if (productId == null || string.IsNullOrWhiteSpace(context.Message)) return null;
        var previous = context.ConversationHistory?
            .Where(h => string.Equals(h.Role, "user", StringComparison.OrdinalIgnoreCase) && !string.Equals(h.Content, context.Message, StringComparison.Ordinal))
            .Select(h => h.Content).LastOrDefault();
        // only carry the previous SQL when it answered the immediately preceding user turn (not an older data answer
        // followed by general chat)
        // (the current message matches when a refused follow-up is asked again)
        var previousSql = PreviousTurnSql(context.SqlState, previous) ?? PreviousTurnSql(context.SqlState, context.Message);
        var scope = _scopes.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.IOntologyGraphExplorerService>();
        var cts = new CancellationTokenSource();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var task = Task.Run(() => engine.AnswerWithSqlAsync(productId.Value.ToString(), context.Message, previous, cts.Token, summarize: false, showMeasure: true, previousSql: previousSql));
        return new EngineStart { Task = task, Scope = scope, Engine = engine, Cts = cts, Clock = clock, ProductId = productId.Value, PreviousSql = previousSql };
    }

    /// <summary>The answer to a follow-up that carries filters when the engine has none. The trace and the SQL agent are
    /// not tried: they don't see the previous query, so they could answer without its filters. The query stays with this
    /// turn, so the next follow-up still carries it.</summary>
    private static OrchestrationResult RefusedFollowUp(OrchestrationContext context)
    {
        if (context.SqlState != null) context.SqlState.LastExecutedSqlQuestion = context.Message;
        var chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = HtmlText(ValuePulse.Backend.API.Service.FollowUpContext.FiltersNotKept) } };
        return new OrchestrationResult { Success = true, Output = new Conversation { Type = "response", Chunks = chunks } };
    }

    private static readonly System.Text.RegularExpressions.Regex IdColumn = new(@"(^id$|_id$|(?<=[a-z])Id$|^ID$|_ID$)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>A result worth a chart has a measure: a numeric column that isn't an identifier. Names with their ids
    /// (a list of heroes) are a table, not a pie of id numbers.</summary>
    private static bool HasMeasure(ValuePulse.Backend.API.Service.SqlEngineAnswer a)
    {
        for (var i = 0; i < a.Columns.Count; i++)
        {
            if (IdColumn.IsMatch(a.Columns[i] ?? "")) continue;
            var values = a.Rows.Select(r => i < r.Count ? r[i] : null).Where(v => v != null && !(v is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Null })).Take(50).ToList();
            if (values.Count > 0 && values.All(v => v is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Number } || v is IConvertible and not string and not bool
                    || double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// The ontology-grounded SQL engine's answer (IOntologyGraphExplorerService.AnswerWithSqlAsync): the table and the query
    /// are shown as soon as they are ready (ReceivePartialAnswer), then the summary and the chart, written at the same time,
    /// complete the answer. Null when the chat isn't about a product, the engine is switched off or it failed, except
    /// for a follow-up that carries filters: that one gets <see cref="RefusedFollowUp"/>.
    /// </summary>
    private async Task<OrchestrationResult?> EngineAnswerAsync(OrchestrationContext context, EngineStart? started = null)
    {
        var run = started ?? StartEngine(context);
        if (run == null) return null;
        var mustKeepFilters = ValuePulse.Backend.API.Service.FollowUpContext.CarriesFilters(context.Message, run.PreviousSql);
        try
        {
            ValuePulse.Backend.API.Service.SqlEngineAnswer a;
            try
            {
                await context.ReportProgressAsync("Writing SQL from the ontology...", "working", null);
                var wait = System.Diagnostics.Stopwatch.StartNew();
                a = await run.Task;
                Mark("engine", run.Clock.ElapsedMilliseconds);
                Mark("engine_wait", wait.ElapsedMilliseconds); // what the answer waited for after routing
                if (a?.Timings != null)
                    foreach (var kv in a.Timings) if (kv.Key != "total") Mark("engine_" + kv.Key, kv.Value);
            }
            catch (Exception ex)
            {
                if (ProviderUnavailable(ex)) throw;
                _logger.LogInformation(ex, "SQL engine skipped for product {Product}", run.ProductId);
                return mustKeepFilters ? RefusedFollowUp(context) : null;
            }
            if (a == null || !a.Success)
            {
                _logger.LogInformation("SQL engine had no answer for product {Product}: {Error}", run.ProductId, a?.Error);
                return mustKeepFilters ? RefusedFollowUp(context) : null;
            }
            // the entities and joins the answer reads, as a small graph in the thinking panel (as the ontology trace shows)
            if (a.Preview != null) await ReportOntologyPathAsync(context, a.Preview);
            await context.ReportProgressAsync($"Checked {a.Ran} candidate queries ({a.Agreeing} agree)", "success", null);
            string Cell(object v) => v switch
            {
                null => "",
                System.Text.Json.JsonElement je => je.ValueKind == System.Text.Json.JsonValueKind.Null ? "" : je.ToString(),
                IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => v.ToString() ?? "",
            };
            // what the number popover needs from the result itself: the one number of a KPI answer, and the measure columns with their values
            var resultCells = a.Rows.Select(r => r.Select(x => (object?)Cell(x)).ToList()).ToList();
            context.NoteResult(a.Columns, resultCells);
            var table = new FormatTableDto
            {
                Data = new FormatTableDto.ViewTableDto
                {
                    Columns = a.Columns,
                    Rows = a.Rows.Select(r => r.Select(Cell).ToList()).ToList(),
                    Limit = a.Rows.Count,
                    ExecutedSql = a.Sql,
                },
            };
            FormatTabsDto TableTabs() => new()
            {
                Title = a.Question,
                Names = new List<string> { "Table", "SQL" },
                Data = new List<FormatCompoundBaseDto> { table, new FormatSqlDto { Data = a.Sql } },
                Widget = new AnswerWidgetDto { Title = a.Question, Sql = a.Sql, ChartType = "table", Columns = a.Columns },
            };
            string Reading() => string.IsNullOrWhiteSpace(a.Reading) ? "" : $"<small>{HtmlText(a.Reading)}</small>";

            // the table and the query on screen now; the summary and the chart follow
            // (not under "Certified sources only": the figures are shown only once their metrics are checked)
            if (!context.IsBranch && !context.CertifiedOnly && !string.IsNullOrEmpty(context.ConnectionId))
            {
                try
                {
                    await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceivePartialAnswer", new Conversation
                    {
                        Type = "response",
                        Chunks = new List<FormatCompoundBaseDto> { new FormatHtmlDto { Data = Reading() }, TableTabs() },
                    });
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Partial answer not sent"); }
            }

            // the summary and the chart at the same time; a chart only for results with a measure (ids aren't one)
            var summaryClock = System.Diagnostics.Stopwatch.StartNew();
            var summaryTask = run.Engine.SummarizeSqlAnswerAsync(a);
            var chartClock = System.Diagnostics.Stopwatch.StartNew();
            Task<FormatTabsDto?> chartTask = a.Query != null && a.Rows.Count > 0 && HasMeasure(a)
                ? ChartAsync()
                : Task.FromResult<FormatTabsDto?>(null);
            async Task<FormatTabsDto?> ChartAsync()
            {
                try
                {
                    var visual = await _sqlAgent.VisualizeAsync(a.Query, context, a.Question, a.Question);
                    var t = _responseMapper.MapToResponseChunks(visual).OfType<FormatTabsDto>().FirstOrDefault();
                    if (t != null)
                    {
                        // the full query, not the page the viewer read
                        foreach (var sqlChunk in t.Data.OfType<FormatSqlDto>()) sqlChunk.Data = a.Sql;
                        if (t.Widget != null) t.Widget.Sql = a.Sql;
                    }
                    return t;
                }
                catch (Exception ex) when (!ProviderUnavailable(ex))
                {
                    _logger.LogInformation(ex, "SQL engine answer has no visual");
                    return null;
                }
            }
            a.Summary = await summaryTask;
            Mark("summary", summaryClock.ElapsedMilliseconds);
            var tabs = await chartTask;
            Mark("chart", chartClock.ElapsedMilliseconds);
            tabs ??= TableTabs();
            // the same Ontology, Lineage and Data Quality tabs as every PulseIQ answer (after the chart: the lookups share
            // the request's database context, which isn't safe to use from two tasks at once)
            if (context.SqlState != null) { context.SqlState.LastExecutedSql = a.Sql; context.SqlState.LastExecutedSqlQuestion = context.Message; }
            try
            {
                var extrasClock = System.Diagnostics.Stopwatch.StartNew();
                var (answerContext, repo, quality) = await AnswerExtrasAsync(context, a.Sql);
                // a metric that isn't certified (semantic-layer only, or composed by AI), or an answer whose sources
                // couldn't be checked, is not shown: the plain refusal replaces it
                if (context.CertifiedOnly)
                {
                    if (CertifiedViolation(answerContext) is { } violation) return violation;
                    context.CertifiedChecked = true;
                }
                tabs.Names ??= new List<string>();
                if (answerContext != null) { tabs.Data.Add(new FormatAnswerContextDto { Data = answerContext }); tabs.Names.Add("Ontology"); }
                if (repo != null) { tabs.Data.Add(new FormatLineageDto { Data = repo }); tabs.Names.Add("Lineage"); }
                if (quality != null) { tabs.Data.Add(new FormatQualityDto { Data = quality }); tabs.Names.Add("Data Quality"); }
                Mark("extras", extrasClock.ElapsedMilliseconds);
            }
            catch (Exception ex) when (!ProviderUnavailable(ex))
            {
                _logger.LogInformation(ex, "SQL engine answer: no ontology/lineage tabs");
                // the tabs are optional, the certified check is not: figures that could not be checked are not shown
                if (context.CertifiedOnly)
                    return CertifiedRefusal(context, "Its sources couldn't be checked, so it is treated as not certified.", null);
            }
            Mark("path_engine", 1);
            var chunks = new List<FormatCompoundBaseDto>
            {
                new FormatHtmlDto { Data = HtmlText(a.Summary ?? "") + (Reading() == "" ? "" : "<br>" + Reading()) },
                tabs,
            };
            return new OrchestrationResult { Success = true, Output = new Conversation { Type = "response", Chunks = chunks } };
        }
        finally
        {
            run.Scope.Dispose();
            run.Cts.Dispose();
        }
    }

    /// <summary>The traced answer when it found a real path (2+ steps) or a ranking; waits a little past the SQL answer, never long.</summary>
    private async Task<OrchestrationResult?> FinishTraceAsync(Trace trace, OrchestrationContext context)
    {
        if (!trace.Task.IsCompleted)
        {
            await context.ReportProgressAsync("Tracing the answer through the ontology...", "working", null);
            await Task.WhenAny(trace.Task, Task.Delay(TimeSpan.FromSeconds(45)));
            if (!trace.Task.IsCompleted) { _logger.LogInformation("Ontology trace for product {Product} was too slow; using the SQL answer.", trace.ProductId); return null; }
        }
        var r = await trace.Task;
        // any traced answer that found rows (single-table ones too: the SQL agent is the fallback when it can't plan)
        var multi = r != null && r.Error == null && r.Steps.Count > 0 && (r.Steps.Any(s => s.Count > 0) || r.Ranking?.Rows?.Count > 0);
        if (!multi) return null;
        // a rate or share the trace couldn't compute (it counts and sums along a path; "on-time rate" needs a condition
        // over a column, e.g. arrival delay <= 15 among operated flights): the SQL answer computes it instead of a
        // "can't say" with a proxy, so chat and Work agree on the same definition
        // the trace says it couldn't answer (no day-level split, can't name the deal, ...): the SQL answer is tried instead
        if (CouldNotAnswer(r!))
        {
            _logger.LogInformation("Ontology trace for product {Product} couldn't answer the question; using the SQL answer.", trace.ProductId);
            return null;
        }
        if (NeedsComputedMetric(context.Message, r!))
        {
            _logger.LogInformation("Ontology trace for product {Product} couldn't compute the asked metric; using the SQL answer.", trace.ProductId);
            return null;
        }
        string? name = null;
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            name = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(db.Products.Where(p => p.Id == trace.ProductId).Select(p => p.Name));
        }
        catch { /* the name is only a label */ }
        var chunks = new List<FormatCompoundBaseDto>
        {
            new FormatInvestigationDto { ProductId = trace.ProductId.ToString(), ProductName = name, Data = r! },
        };
        var follow = r!.FollowUps?.Where(f => !string.IsNullOrWhiteSpace(f)).Take(3).ToList() ?? new();
        if (follow.Count > 0)
            chunks.Add(new FormatButtonsDto
            {
                Justify = "left",
                Data = follow.Select(q => new FormatButtonsDto.ButtonItem { Html = q, Action = new ResponseActionDto { Type = "followup", Prompt = q, Reference = q } }).ToList(),
            });
        return new OrchestrationResult { Success = true, Output = new Conversation { Type = "response", Chunks = chunks } };
    }

    /// <summary>The AI provider refuses for a reason that won't change during this request (no credit, bad key): stop
    /// instead of trying the remaining steps, so the person hears it in seconds rather than after minutes.</summary>
    public static bool ProviderUnavailable(Exception ex)
    {
        var m = ex.ToString();
        return m.Contains("credit balance", StringComparison.OrdinalIgnoreCase)
            || m.Contains("insufficient_quota", StringComparison.OrdinalIgnoreCase)
            || m.Contains("authentication_error", StringComparison.OrdinalIgnoreCase)
            || m.Contains("invalid x-api-key", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Incorrect API key", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What the reader sees when an answer fails: plain words; the technical detail stays in the log.</summary>
    public static string FriendlyFailure(Exception ex)
    {
        var m = ex.ToString();
        if (m.Contains("credit balance", StringComparison.OrdinalIgnoreCase) || m.Contains("billing", StringComparison.OrdinalIgnoreCase))
            return "I can't answer right now: the AI service for this workspace is out of credit. Please ask your administrator to top it up.";
        if (m.Contains("rate_limit", StringComparison.OrdinalIgnoreCase) || m.Contains("429") || m.Contains("overloaded", StringComparison.OrdinalIgnoreCase))
            return "The AI service is busy right now. Please try again in a minute.";
        if (m.Contains("Databricks", StringComparison.OrdinalIgnoreCase) || m.Contains("SQLSTATE", StringComparison.OrdinalIgnoreCase))
            return "I couldn't get the data for this answer. Please try again, or rephrase the question.";
        return "Something went wrong while answering. Please try again.";
    }

    // --- Helpers (Preserved) ---
    private async Task ReportStep(OrchestrationContext context, string message)
    {
        await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveReasoningStep", message);
    }

    private async Task RunMetadataGrounding(OrchestrationContext context)
    {
        await ReportStep(context, "Finding the most relevant data...");
        var groundingParams = new Dictionary<string, object> { { "user_request", context.Message } };
        var groundingResult = await _metadataGroundingTool.ExecuteAsync(groundingParams, context) as string;
        await ReportStep(context, groundingResult ?? "Relevant data has been identified.");
    }

    /// <summary>
    /// Wraps <see cref="RichAgentResult"/> in <see cref="QueryResultWithLineage"/> when repository (and optional quality) can be resolved.
    /// Use <paramref name="explicitTableKey"/> from KPI cache (table key or Table/... id); otherwise SQL + scoped metadata matching applies.
    /// </summary>
    public async Task TryAttachLineageAsync(OrchestrationContext context, OrchestrationResult result, string? explicitTableKey)
    {
        if (!result.Success || result.Output is not RichAgentResult richResult)
            return;

        await AttachLineageInfo(context, richResult, result, explicitTableKey);
    }

    private static string? NormalizeExplicitTableKey(string? explicitTableKey)
    {
        if (string.IsNullOrWhiteSpace(explicitTableKey))
            return null;
        var trimmed = explicitTableKey.Trim();
        if (trimmed.StartsWith("Table/", StringComparison.OrdinalIgnoreCase))
            return trimmed["Table/".Length..];
        return trimmed;
    }

    /// <summary>The Ontology (answer context), Lineage and Data Quality data for an answer's SQL.</summary>
    private async Task<(AnswerContext? Answer, ValuePulse.Backend.Models.API.Repository.RepositoryBase? Repo, RepositoryQuality? Quality)> AnswerExtrasAsync(
        OrchestrationContext context, string? sql, string? explicitTableKey = null)
    {
        string? tableKey = NormalizeExplicitTableKey(explicitTableKey);

        // the tables the executed SQL reads: the Lineage tab shows the first, the Context tab all of them
        var executedTables = new List<string>();
        if (!string.IsNullOrEmpty(sql))
        {
            try
            {
                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection?.PlatformName);
                var metadata = await _sqlGlotClient.ExtractMetadataAsync(new SQLRequest { Sql = sql, Dialect = dialect ?? "postgres" });
                if (metadata?.Tables?.Any() == true && string.IsNullOrEmpty(metadata.Error))
                    executedTables = metadata.Tables.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to extract table metadata from SQL for lineage matching");
            }
        }

        if (string.IsNullOrEmpty(tableKey) && executedTables.Count > 0 && (context.ScopedMetadata?.Count ?? 0) > 1)
        {
            var executedTableNames = executedTables.Select(t => t.ToLowerInvariant().Trim()).ToHashSet();
            var lastSegments = executedTables.Select(t => t.Split('.').Last().Trim('`', '"').ToLowerInvariant()).ToHashSet();
            var matchedTable = context.ScopedMetadata!.FirstOrDefault(sm =>
                executedTableNames.Contains(sm.TableVertex?.Name?.ToLowerInvariant() ?? "")
                || lastSegments.Contains(sm.TableVertex?.Name?.ToLowerInvariant() ?? ""));
            tableKey = matchedTable?.TableVertex?.Key;
        }

        tableKey ??= context.ScopedMetadata?.FirstOrDefault()?.TableVertex?.Key;

        AnswerContext? answer = null;
        try
        {
            answer = await _answerContext.BuildAsync(context, executedTables, sql);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to build the answer context");
        }

        ValuePulse.Backend.Models.API.Repository.RepositoryBase? repo = null;
        RepositoryQuality? quality = null;
        if (!string.IsNullOrEmpty(tableKey))
        {
            repo = await _repositoryService.GetRepositoryDetailsAsync("Table/" + tableKey);
            if (repo != null)
            {
                try
                {
                    quality = await _repositoryQualityLoader.LoadRepositoryQualityAsync("Table/" + tableKey);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to load repository quality for table {TableKey}", tableKey);
                }

                if (quality != null && !RepositoryQualityHasDisplayableData(quality))
                    quality = null;
            }
        }

        return (answer, repo, quality);
    }

    private async Task AttachLineageInfo(OrchestrationContext context, RichAgentResult richResult, OrchestrationResult orchestrationResult, string? explicitTableKey = null)
    {
        var (answer, repo, quality) = await AnswerExtrasAsync(context, context.SqlState?.LastExecutedSql, explicitTableKey);
        if (context.CertifiedOnly)
        {
            if (CertifiedViolation(answer) is { } violation)
            {
                orchestrationResult.Output = violation.Output;
                return;
            }
            context.CertifiedChecked = true;
        }
        if (repo != null || answer != null)
        {
            orchestrationResult.Output = new QueryResultWithLineage
            {
                QueryResult = richResult,
                Repository = repo,
                QualityInsights = quality,
                AnswerContext = answer,
            };
        }
    }

    /// <summary>
    /// <see cref="RepositoryQualityLoader"/> returns an empty <see cref="RepositoryQuality"/> when there are no profile runs;
    /// treat that as "no quality" so the UI does not get a Data Quality tab.
    /// </summary>
    private static bool RepositoryQualityHasDisplayableData(RepositoryQuality q) =>
        (q.Rows?.Count ?? 0) > 0
        || !string.IsNullOrWhiteSpace(q.Summary)
        || (q.Integrity?.Dates?.Count ?? 0) > 0
        || (q.Counts?.Data?.Count ?? 0) > 0;

    public async Task<OrchestrationResult> FinalizeOutput(OrchestrationResult finalResult, OrchestrationContext context)
    {
        if (finalResult == null || finalResult.Output == null)
        {
            return new OrchestrationResult
            {
                Success = false,
                Output = new Conversation
                {
                    Type = "response",
                    Chunks = new List<FormatCompoundBaseDto>
                    {
                        new FormatHtmlDto { Data = "An error occurred, no output generated." }
                    }
                }
            };
        }

        // --- BYPASS MAPPER FOR PRE-BUILT CONVERSATIONS ---
        if (finalResult.Output is Conversation preBuiltConversation)
        {
            return finalResult;
        }

        // Map RichAgentResult etc.
        List<FormatCompoundBaseDto> responseChunks = _responseMapper.MapToResponseChunks(finalResult.Output);

        var finalConversation = new Conversation
        {
            Type = "response",
            Chunks = responseChunks
        };

        finalResult.Output = finalConversation;

        if (context.IsBranch && !string.IsNullOrEmpty(context.BranchSourceMessageId))
        {
            await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveInPlaceUpdate", context.BranchSourceMessageId, finalResult.Output);
            finalResult.Output = null;
        }

        return finalResult;
    }

    private async Task PersistThreadAsync(OrchestrationContext context, OrchestrationResult result)
    {
        if (context.SkipPersist) return;
        try
        {
            var assistantConversation = result.Output as Conversation ??
                                        new Conversation { Type = "response", Chunks = _responseMapper.MapToResponseChunks(result.Output) };

            // what the owners' Insights view reads: the product, when, and whether the answer had data / was a confident one
            var savedAt = DateTime.UtcNow;
            var savedProduct = ProductOf(context);
            if (savedProduct != null)
            {
                var (quality, reason) = AnswerQuality.Classify(context.AnswerBasis, context.IntentInfo?.Confidence ?? 0, assistantConversation.Chunks);
                assistantConversation.ProductId = savedProduct;
                assistantConversation.Quality = quality;
                assistantConversation.QualityReason = reason;
            }
            assistantConversation.Created ??= savedAt;

            var userConversation = new Conversation
            {
                Created = savedAt,
                Type = "prompt",
                Chunks = new List<FormatCompoundBaseDto> { new FormatMarkdownDto { Data = context.Message } }
            };

            if (string.IsNullOrEmpty(context.ThreadId))
            {
                // --- CREATE NEW THREAD ---
                await ReportStep(context, "Saving this conversation...");

                // 1. The thread is saved now, titled with the question; its AI title and note are written in the background
                // (a model call the answer shouldn't wait for)
                var assistantResponseText = assistantConversation.Chunks.OfType<FormatMarkdownDto>().FirstOrDefault()?.Data
                    ?? System.Text.RegularExpressions.Regex.Replace(assistantConversation.Chunks.OfType<FormatHtmlDto>().FirstOrDefault()?.Data ?? "", "<[^>]+>", " ").Trim();
                if (string.IsNullOrWhiteSpace(assistantResponseText)) assistantResponseText = "Response generated.";
                var summaryParams = new Dictionary<string, object>
                {
                    { "user_message", context.Message },
                    { "assistant_response", assistantResponseText }
                };

                var threadCompanyId = context.Connection?.CompanyId ?? _currentUser.CompanyId;

                // 2. Create Vertex
                var threadKey = Guid.NewGuid().ToString();
                var provisional = System.Text.RegularExpressions.Regex.Replace(context.Message ?? "", @"\s+", " ").Trim();
                // without a leading "@Product name" mention: the question itself
                var mention = System.Text.RegularExpressions.Regex.Match(provisional, @"^@.+?\s(?=(What|Which|Who|Whom|Whose|How|List|Show|Give|Find|Count|Name|When|Where|Why|Is|Are|Was|Were|Do|Does|Did|Can|Calculate|Provide|State|Identify|Please|Among|In|For|Of|On|Tell|Give|Explain)\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (mention.Success && provisional.Length > mention.Length) provisional = provisional[mention.Length..];
                var newThread = new ThreadVertex
                {
                    Key = threadKey,
                    Name = provisional.Length > 80 ? provisional[..80] + "…" : provisional.Length > 0 ? provisional : "New Thread",
                    Note = "",
                    Created = DateTime.UtcNow,
                    Updated = DateTime.UtcNow,
                    OwnerId = _currentUser.UserId,
                    CompanyId = threadCompanyId,
                    Conversations = new List<Conversation> { userConversation, assistantConversation }
                };

                // 3. Save to ArangoDB
                await _graphService.UpsertVertexAsync("Threads", threadKey, newThread);
                context.ThreadId = threadKey; // IMPORTANT: Update context for subsequent calls

                // 4. The AI title and note, in their own scope (this request's ends with the answer); only those two
                // fields are written, so a follow-up saved meanwhile is kept. On failure the question stays the title.
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var scope = _scopes.CreateScope();
                        var summaryTool = scope.ServiceProvider.GetRequiredService<SummaryTool>();
                        var graph = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();
                        if (await summaryTool.ExecuteAsync(summaryParams, context) is SummaryResult summary && !string.IsNullOrWhiteSpace(summary.Name))
                            await graph.UpdateVertexAsync($"Threads/{threadKey}", new Dictionary<string, object> { ["name"] = summary.Name, ["note"] = summary.Note ?? "" });
                    }
                    catch (Exception ex) { _logger.LogInformation(ex, "Thread {Thread} keeps its question as its title", threadKey); }
                });
            }
            else
            {
                // --- UPDATE EXISTING THREAD ---
                var existingThread = await _graphService.GetVertexByKeyAsync<ThreadVertex>("Threads", context.ThreadId);
                if (existingThread != null)
                {
                    existingThread.Conversations.Add(userConversation);
                    existingThread.Conversations.Add(assistantConversation);
                    existingThread.Updated = DateTime.UtcNow;
                    await _graphService.UpdateVertexAsync("Threads", context.ThreadId, existingThread);
                }
                else
                {
                    _logger.LogWarning("Could not find Thread with ID {ThreadId} to update.", context.ThreadId);
                    context.ThreadId = null; // Reset if the thread was deleted
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist thread for session {SessionId}", context.SessionId);
            // Do not block the user response if thread saving fails
        }
    }
}

public static class SourceRecordExtensions
{
    public static SourceRequest ToSourceRequest(this SourceRecord record)
    {
        if (record == null) return null;

        return new SourceRequest
        {
            From = record.ContainsKey("from") ? record["from"]?.ToString() : null,
            Entity = record.ContainsKey("entity") ? record["entity"]?.ToString() : null
        };
    }
}