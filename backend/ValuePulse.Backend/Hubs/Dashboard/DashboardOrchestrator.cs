using global::Valuepulse.Backend.Agents.Agents.Dashboard;
using global::Valuepulse.Backend.Agents.Pipeline;
using global::Valuepulse.Backend.Agents.Tools;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Services;

namespace ValuePulse.Backend.API.Hubs.Dashboard.Valuepulse.Backend.Agents.Pipeline
{
    public class DashboardOrchestrator
    {
        private readonly IHubContext<DashboardHub> _hubContext;
        private readonly ILogger<DashboardOrchestrator> _logger;
        private readonly DashboardAgent _dashboardAgent;
        private readonly MetadataGroundingTool _metadataGroundingTool;
        private readonly DashboardBusinessContextService _businessContext;

        private readonly AppDbContext _context;
        private readonly RepositoryService _repositoryService;

        private readonly global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViewService _metricViews;

        public DashboardOrchestrator(
            IHubContext<DashboardHub> hubContext,
            ILogger<DashboardOrchestrator> logger,
            DashboardAgent dashboardAgent,
            MetadataGroundingTool metadataGroundingTool,
            DashboardBusinessContextService businessContext,
            AppDbContext context,
            RepositoryService repositoryService,
            global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViewService metricViews
            )
        {
            _metricViews = metricViews;
            _hubContext = hubContext;
            _logger = logger;
            _dashboardAgent = dashboardAgent;
            _metadataGroundingTool = metadataGroundingTool;
            _businessContext = businessContext;
            _context = context;
            _repositoryService = repositoryService;
        }

        private async Task<DashboardBusinessKnowledge?> LoadBusinessKnowledgeAsync(OrchestrationContext context)
        {
            try { return await _businessContext.LoadAsync(context); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Business context could not be loaded; generating from the schema only.");
                return null;
            }
        }

        public async Task<OrchestrationResult> ProcessAsync(OrchestrationContext context)
        {
            DashboardBusinessKnowledge? knowledge = null;
            List<global::ValuePulse.Backend.Models.Graph.Semantic.SemanticViewVertex>? traceViews = context.SemanticViews;
            Task SendTrace(string title, TraceStage stage) =>
                _hubContext.Clients.Group(context.SessionId).SendAsync("ReceiveFlowState", new
                {
                    step = title,
                    status = DashboardTrace.Status,
                    data = (object)stage,
                    timestamp = DateTime.UtcNow
                });
            try
            {
                // send step to UI
                context.ReportProgressAsync = async (step, status, payload) =>
                {
                    // 1. Send to UI: Use "ReceiveFlowState" and match the JS property names
                    // Note: We map 'payload' to 'data' to match your UI code
                    await _hubContext.Clients.Group(context.SessionId)
                        .SendAsync("ReceiveFlowState", new
                        {
                            step = step,
                            status = status,
                            data = payload, // <--- Key change: map payload to data
                            timestamp = DateTime.UtcNow
                        });

                    // 2. INTERCEPT: Layout Preview Logic
                    if (payload is List<DashboardSuggestion> suggestions && suggestions.Any())
                    {
                        try
                        {
                            // --- FIX: Pass existing context.Board so previous widgets are preserved in preview ---
                            var skeletonBoard = MapSuggestionsToSkeletonBoard(suggestions, context.Board);
                            // Ensure UI listens for "LayoutPreview" as well, or you can bundle this logic
                            await _hubContext.Clients.Group(context.SessionId)
                                .SendAsync("LayoutPreview", skeletonBoard);

                            // How the plan uses the business: definitions (with formulas), ontology, widget plan.
                            var (definitions, model, plan) = DashboardTraceBuilder.FromPlan(suggestions, knowledge, traceViews, context.Datasets);
                            await SendTrace("Applied your business definitions", definitions);
                            // "Mapped to your Airline 360 ontology": the customer's own, named model (the product the board reads)
                            if (model != null)
                                await SendTrace(string.IsNullOrWhiteSpace(model.ProductName)
                                    ? "Mapped to your ontology"
                                    : $"Mapped to your {model.ProductName} ontology", model);
                            await SendTrace("Designed the dashboard", plan);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to generate layout preview");
                        }
                    }
                };

                // 1. Grounding. The session context is shared by every later edit (regenerate a widget, chat with it,
                // add one by hand), so the narrowed schema only lives for this request and the full one is put back below.
                await context.ReportProgressAsync("Finding relevant data", "working", null);
                var fullViews = context.SemanticViews;
                var fullMetadata = context.ScopedMetadata;
                OrchestrationResult result;
                try
                {
                    // Business knowledge first (glossary rules and KPIs, saved KPI formulas, ontology): it adds the
                    // business metrics to the schema and tells scoping which tables the request names in business terms.
                    var knowledgeTask = LoadBusinessKnowledgeAsync(context);
                    try
                    {
                        await _metadataGroundingTool.ExecuteAsync(new Dictionary<string, object> { { "user_request", context.Message } }, context);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Metadata grounding failed; using the full schema.");
                    }
                    context.ScopedMetadata = fullMetadata;
                    // metric views over the whole product (before scoping), so a lookup outside the scope still joins
                    await _metricViews.EnsureAsync(context, distinct: true);
                    knowledge = await knowledgeTask;
                    knowledge?.EnrichViews(fullViews);
                    var named = knowledge?.TablesMentionedIn(context.Message) ?? new List<string>();
                    context.AllSemanticViews = fullViews;
                    var narrowed = DashboardSchemaScope.Narrow(fullViews, context.GroundedMetadata, context.VirtualQueryDefinitions, named);
                    if (narrowed != null)
                    {
                        var keep = narrowed.Select(v => DashboardSchemaScope.Key(v.TableId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        context.SemanticViews = narrowed;
                        context.ScopedMetadata = fullMetadata?.Where(t => keep.Contains(DashboardSchemaScope.Key(t.TableVertex?.Key))).ToList();
                        _logger.LogInformation("Dashboard schema narrowed from {Full} to {Scoped} tables.", fullViews?.Count ?? 0, narrowed.Count);
                    }

                    var scopedKeys = (narrowed ?? fullViews ?? new()).Select(v => DashboardSchemaScope.Key(v.TableId)).ToList();
                    context.BusinessContext = knowledge?.Render(scopedKeys);
                    context.BusinessVocabulary = knowledge?.Render(scopedKeys, compact: true);
                    context.BusinessRulesByTable = knowledge?.RulesByTable() ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    await SendTrace("Found the right data", DashboardTraceBuilder.Data(knowledge, scopedKeys, fullViews?.Count ?? 0, context.Datasets));

                    // 2. Agent Execution
                    result = await _dashboardAgent.ExecuteAsync(context);
                }
                finally
                {
                    context.SemanticViews = fullViews;
                    context.ScopedMetadata = fullMetadata;
                }

                // --- Handle DashboardResponse Object ---
                List<ChartComponent> chartComponents;
                List<HydratedFilter> hydratedFilters = new List<HydratedFilter>();
                string boardTitle = "AI Generated Dashboard";
                DashboardAnalysis? boardAnalysis = null;
                DashboardResponse? story = null;

                if (result.Success && result.Output is DashboardResponse response)
                {
                    // Extract parts from the new Response object
                    chartComponents = response.Layout as List<ChartComponent> ?? new List<ChartComponent>();
                    hydratedFilters = response.Filters ?? new List<HydratedFilter>();
                    boardTitle = response.Title ?? boardTitle;
                    boardAnalysis = response.Analysis;
                    story = response;
                }
                else if (result.Success && result.Output is List<ChartComponent> legacyComponents)
                {
                    // Fallback for legacy behavior
                    chartComponents = legacyComponents;
                }
                else
                {
                    // the agent says why it stopped (a provider error, a query that failed): pass that on, in plain words
                    throw new InvalidOperationException(!result.Success && result.Output is string why && why.Length > 0
                        ? Plain(why)
                        : "Agent failed to produce a valid dashboard response.");
                }

                // 3. Frontier Layout Strategy (Final Board)
                await context.ReportProgressAsync("Arranging the dashboard", "working", null);

                // Map charts to Board
                var board = await MapToBoardFullWithStrategicLayout(chartComponents, context);

                // Migration report: each source visual, the widget that rebuilds it, its field mapping, or why not
                if (context.References.Count > 0)
                {
                    try { await SendTrace(MigrationTitle(context.References), MigrationTrace(context.References, chartComponents)); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Migration report skipped"); }
                }

                // Set metadata
                board.Semantics = context.Datasets.Concat(global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViews.AsDatasets(context)).ToList();
                board.Name = boardTitle;
                if (boardAnalysis != null) board.Analysis = boardAnalysis;
                // the list card shows what the board is for, not "AI Generated Strategic Dashboard"
                if (!string.IsNullOrWhiteSpace(story?.Goal) && (string.IsNullOrWhiteSpace(board.Description) || board.Description == "AI Generated Strategic Dashboard"))
                    board.Description = story!.Goal!.Trim();

                // Page headers and "About these numbers" footers (editable HTML widgets)
                try
                {
                    DashboardStory.Apply(board, new DashboardStory.Inputs
                    {
                        Title = boardTitle,
                        Goal = story?.Goal,
                        Audience = story?.Audience,
                        Prompt = story?.Prompt,
                        Headline = boardAnalysis?.Headline,
                        Findings = boardAnalysis?.Findings ?? new List<string>(),
                        Insights = new Dictionary<string, string>(boardAnalysis?.Insights ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase),
                        Sources = SourceNames(board.Sources),
                        Warnings = (boardAnalysis?.Warnings ?? new List<AnalystWarning>())
                            .Where(w => !string.IsNullOrWhiteSpace(w?.Detail))
                            .Select(w => ($"{w.Title}: {w.Detail}", w.Widgets ?? new List<string>()))
                            .ToList(),
                    });
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Dashboard story widgets skipped"); }

                if (hydratedFilters.Any())
                {
                    // Build a set of filter IDs already on the board so we never add duplicates
                    var existingCandidateIds = new HashSet<string>(
                        board.GlobalFilterCandidates?
                            .Where(d => d?.Id != null)
                            .Select(d => d.Id)
                        ?? Enumerable.Empty<string>(),
                        StringComparer.OrdinalIgnoreCase);

                    var newFilters = hydratedFilters
                        .Where(hf => hf.Definition?.Id != null && !existingCandidateIds.Contains(hf.Definition.Id))
                        .ToList();

                    // a page filter's page name -> the board's page id (no such page, or one page: all pages)
                    foreach (var hf in newFilters)
                        hf.Definition.Page = DashboardPages.ResolveFilterPage(board, hf.Definition.Page);

                    if (newFilters.Any())
                    {
                        board.Filters ??= new List<object>();
                        board.GlobalFilterCandidates ??= new List<GlobalFilterDefinition>();

                        board.Filters.AddRange(MapToUiFilters(newFilters));
                        board.GlobalFilterCandidates.AddRange(
                            newFilters
                                .Select(hf => hf.Definition)
                                .Where(d => d?.SemanticTarget != null));
                    }
                }

                context.Board = board;

                return new OrchestrationResult { Success = true, Output = board, ShouldTerminate = true };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Orchestration failed");
                return new OrchestrationResult { Success = false, Output = ex.Message, ShouldTerminate = true };
            }
        }

        private static string MigrationTitle(List<DashboardReference> refs) =>
            refs.Count > 1 ? "Rebuilt your dashboards"
            : refs[0].Kind switch { "powerbi" => "Rebuilt your Power BI report", "tableau" => "Rebuilt your Tableau workbook", "pdf" => "Rebuilt the dashboard in your PDF", _ => "Rebuilt the dashboard in your picture" };

        internal static TraceMigration MigrationTrace(List<DashboardReference> refs, List<ChartComponent> built)
        {
            var byTitle = built.Where(c => !string.IsNullOrWhiteSpace(c?.Title)).GroupBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var rows = new List<TraceMigrationRow>();
            foreach (var v in refs.SelectMany(r => r.DataVisuals))
            {
                ChartComponent? c = null;
                if (v.BuiltAs != null) byTitle.TryGetValue(v.BuiltAs, out c);
                if (c == null && v.BuiltAs != null) c = built.FirstOrDefault(x => x?.Title != null && v.BuiltAs.StartsWith(x.Title, StringComparison.OrdinalIgnoreCase));
                var status = v.BuiltAs == null ? "skipped" : c == null ? "failed" : string.Equals(c.Type, "empty", StringComparison.OrdinalIgnoreCase) ? "empty" : "built";
                rows.Add(new TraceMigrationRow
                {
                    Id = v.Id, Page = v.Page, SourceType = v.SourceType ?? v.Type, SourceTitle = v.Title ?? "Untitled", Widget = v.BuiltAs,
                    Status = status,
                    Reason = status switch
                    {
                        "skipped" => v.SkipReason ?? "Not planned.",
                        "failed" => "Its query didn't run on this data.",
                        "empty" => "Built, but the data returns no rows for it.",
                        _ => null,
                    },
                    Fields = v.FieldMap ?? new List<ReferenceFieldMap>(),
                });
            }
            var first = refs[0];
            var builtCount = rows.Count(r => r.Status == "built");
            return new TraceMigration
            {
                Stage = "migration",
                Source = refs.Count == 1 ? first.FileName : string.Join(", ", refs.Select(r => r.FileName)),
                Kind = first.Kind,
                Visuals = rows.Count,
                Built = builtCount,
                Formulas = refs.Sum(r => r.Measures.Count),
                Rows = rows,
                Notes = refs.SelectMany(r => r.Notes).Distinct().ToList(),
                Summary = $"{builtCount} of {rows.Count} visuals rebuilt on your data" + (rows.Count(r => r.Status != "built") is > 0 and var n ? $"; {n} need attention" : "."),
            };
        }

        /// <summary>
        /// An AI provider's error in words a dashboard builder can act on (the raw text is in the log): out of credits,
        /// a bad or missing key, rate limits, overload. Anything else is kept as it is.
        /// </summary>
        internal static string Plain(string error)
        {
            var e = error.ToLowerInvariant();
            var provider = e.Contains("anthropic") ? "Anthropic" : e.Contains("openai") ? "OpenAI" : e.Contains("gemini") || e.Contains("google") ? "Google" : "AI provider";
            if (e.Contains("credit balance is too low") || e.Contains("insufficient_quota") || e.Contains("exceeded your current quota"))
                return $"The {provider} account has run out of credits. Add credits in the provider's billing settings, or pick another model for dashboards on the AI Models page.";
            if (e.Contains("invalid x-api-key") || e.Contains("authentication_error") || e.Contains("incorrect api key") || e.Contains("invalid_api_key"))
                return $"The {provider} API key was rejected. Check the key on the AI Models page.";
            if (e.Contains("rate_limit") || e.Contains("rate limit") || e.Contains("429"))
                return $"{provider} is rate-limiting requests right now. Wait a minute and try again.";
            if (e.Contains("overloaded") || e.Contains("529") || e.Contains("503"))
                return $"{provider} is overloaded right now. Try again in a moment.";
            return error.Length > 300 ? error[..300] + "…" : error;
        }

        // --------------------------------------------------------------------------------
        // HELPER: Map Hydrated Filters to UI Definition (Select Type)
        // --------------------------------------------------------------------------------
        private List<object> MapToUiFilters(List<HydratedFilter> hydratedFilters)
        {
            var uiFilters = new List<object>();

            foreach (var hf in hydratedFilters)
            {
                // A date column is a date range (from / to with presets), like Databricks and Tableau
                if (hf.IsDate)
                {
                    uiFilters.Add(new
                    {
                        id = hf.Definition.Id,
                        type = "range",
                        mode = "date",
                        label = hf.Definition.Label,
                        note = "AI Suggested Global Filter",
                        min = hf.Min,
                        max = hf.Max,
                        page = hf.Definition.Page,
                    });
                    continue;
                }

                // We default to "select" / "multi" as requested
                var filterSelect = new
                {
                    id = hf.Definition.Id,
                    type = "select",
                    label = hf.Definition.Label,
                    note = "AI Suggested Global Filter",
                    mode = "multi", // Allow selecting multiple values by default
                    page = hf.Definition.Page,
                    options = hf.AvailableValues.Select(val => new
                    {
                        id = val,
                        label = global::Valuepulse.Backend.Agents.Tools.Helpers.ViewBuilderHelper.Readable(val)
                        // color can be omitted or auto-assigned by UI
                    }).ToList()
                };

                uiFilters.Add(filterSelect);
            }

            return uiFilters;
        }

        // --------------------------------------------------------------------------------
        // 1. FINAL BOARD GENERATION (Data + Layout)
        // --------------------------------------------------------------------------------
        private async Task<BoardFull> MapToBoardFullWithStrategicLayout(List<ChartComponent> components, OrchestrationContext context)
        {
            // Enrich datasets first so widget creation can merge friendly Labels from DatasetReference.Measures/Dimensions
            GetEnrichedDatasets(context);

            // 1. Convert all NEW AI components to Widgets
            var newWidgets = new List<WidgetCommon>();
            foreach (var comp in components)
            {
                var w = await CreateWidgetFromComponent(comp, context);
                if (w != null) newWidgets.Add(w);
            }

            // migration: the source visual each new widget rebuilds (by its planned title, before titles are de-duplicated)
            var slotOf = newWidgets.ToDictionary(w => w, w => context.ReferenceSlots.TryGetValue(w.Name ?? "", out var v) ? v : null);

            // 2. CHECK FOR EXISTING BOARD
            BoardFull board;
            int startY = 0;

            if (context.Board != null)
            {
                board = context.Board;

                if (board.Widgets == null) board.Widgets = new List<WidgetCommon>();
                if (board.Sources == null) board.Sources = new List<SourceRecord>();

                if (board.Widgets.Any())
                {
                    startY = board.Widgets.Max(w => (w.Grid?.Y ?? 0) + (w.Grid?.H ?? 0));
                }

                await MergeNewSources(board.Sources, context.Sources);
            }
            else
            {
                board = new BoardFull
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = context.Message,
                    Description = "AI Generated Strategic Dashboard",
                    Status = FlagsEntityStatus.Active,
                    Created = DateTime.UtcNow,
                    Owner = new UserLight(),
                    Widgets = new List<WidgetCommon>()
                };

                board.Sources = new List<SourceRecord>();
                await MergeNewSources(board.Sources, context.Sources);
            }

            // 3. Board semantics (datasets already enriched at start of this method)
            board.Semantics = context.Datasets.Concat(global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViews.AsDatasets(context)).ToList();

            // 4. Pages (tabs): the planner's page per widget, or the page the user is looking at
            DashboardPages.Assign(board, newWidgets, context.WidgetPages, context.ActivePage);

            // Titles name a widget's query when filters and refreshes re-run it: two widgets may not share one.
            // A repeat (the same chart on Overview and on its own page) gets its page's name.
            var taken = new HashSet<string>((board.Widgets ?? new List<WidgetCommon>()).Select(w => w.Name ?? ""), StringComparer.OrdinalIgnoreCase);
            foreach (var w in newWidgets)
            {
                var name = w.Name ?? "Widget";
                if (taken.Add(name)) continue;
                var pageName = board.Pages?.FirstOrDefault(p => p.Id == DashboardPages.PageOf(board, w))?.Name;
                var candidate = string.IsNullOrWhiteSpace(pageName) ? name : $"{name} · {pageName}";
                for (var n = 2; !taken.Add(candidate); n++) candidate = $"{name} ({n})";
                w.Name = candidate;
            }
            foreach (var (w, v) in slotOf.Where(kv => kv.Value != null)) v!.BuiltAs = w.Name;

            // 5. Lay out the new widgets page by page, each below what is already on that page
            foreach (var page in newWidgets.GroupBy(w => DashboardPages.PageOf(board, w) ?? ""))
            {
                var onPage = board.Widgets.Where(w => (DashboardPages.PageOf(board, w) ?? "") == page.Key).ToList();
                var pageStartY = onPage.Count == 0 ? 0 : onPage.Max(w => (w.Grid?.Y ?? 0) + (w.Grid?.H ?? 0));
                // a migrated page keeps the source's layout; other pages are packed by role
                if (page.Any(w => slotOf.GetValueOrDefault(w) != null))
                {
                    var source = page.Select(w => slotOf.GetValueOrDefault(w)).FirstOrDefault(v => v != null);
                    var refPage = context.References.SelectMany(r => r.Pages).FirstOrDefault(p => p.Visuals.Contains(source!));
                    var aspect = refPage is { Width: > 1, Height: > 1 } ? refPage.Height / refPage.Width : 0.5625;
                    DashboardReferenceLayout.Apply(page.ToList(), w => slotOf.GetValueOrDefault(w), pageStartY, aspect);
                }
                else ApplyFrontierLayoutStrategy(page.ToList(), pageStartY);
            }

            // 5. Merge the new widgets into the board
            board.Widgets.AddRange(newWidgets);

            return board;
        }

        // --------------------------------------------------------------------------------
        // 2. PREVIEW BOARD GENERATION (Skeleton Only)
        // --------------------------------------------------------------------------------
        // --- FIX: Method updated to accept and respect existing board state ---
        private BoardFull MapSuggestionsToSkeletonBoard(List<DashboardSuggestion> suggestions, BoardFull existingBoard)
        {
            BoardFull board;
            int currentY = 0;

            // 1. Preserve existing board state if it exists
            if (existingBoard != null)
            {
                // Shallow clone the board to avoid mutating the real object prematurely
                board = new BoardFull
                {
                    Id = existingBoard.Id,
                    Name = existingBoard.Name,
                    Description = existingBoard.Description,
                    Status = existingBoard.Status,
                    Created = existingBoard.Created,
                    Owner = existingBoard.Owner,
                    Sources = existingBoard.Sources?.ToList() ?? new List<SourceRecord>(),
                    Semantics = existingBoard.Semantics?.ToList(),
                    Filters = existingBoard.Filters?.ToList(),
                    GlobalFilterCandidates = existingBoard.GlobalFilterCandidates?.ToList(),
                    Widgets = existingBoard.Widgets?.ToList() ?? new List<WidgetCommon>()
                };

                // Calculate the starting Y offset so we append at the bottom
                if (board.Widgets.Any())
                {
                    currentY = board.Widgets.Max(w => (w.Grid?.Y ?? 0) + (w.Grid?.H ?? 0));
                }
            }
            else
            {
                board = new BoardFull
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = "New Dashboard",
                    Created = DateTime.UtcNow,
                    Status = FlagsEntityStatus.Active,
                    Widgets = new List<WidgetCommon>(),
                    Sources = new List<SourceRecord>()
                };
            }

            if (suggestions == null || !suggestions.Any()) return board;

            // 2. Safe Filtering & Sorting for Skeletons
            var validSuggestions = suggestions.Where(s => s != null).ToList();

            // Prioritize KPIs (Heroes) at the top of the NEW segment
            var kpis = validSuggestions.Where(s => IsKpiPattern(s)).ToList();
            var others = validSuggestions.Where(s => !IsKpiPattern(s)).ToList();
            var sorted = kpis.Concat(others).ToList();

            // 3. Layout Engine State for Skeletons
            int currentX = 0;
            int currentRowMaxHeight = 0;
            const int MaxColWidth = 12;

            foreach (var suggestion in sorted)
            {
                // A. Determine Type & Size
                string widgetType = InferWidgetType(suggestion);
                var (w, h) = GetDefaultSize(widgetType);

                // B. Row Wrapping Logic
                if (currentX + w > MaxColWidth)
                {
                    currentX = 0;
                    currentY += currentRowMaxHeight;
                    currentRowMaxHeight = 0; // Reset for new row
                }

                // C. Create Widget (Factory)
                WidgetCommon widget = CreateSkeletonWidget(widgetType, suggestion);

                // D. Assign Grid Position
                widget.Grid = new GridPosition
                {
                    X = currentX,
                    Y = currentY,
                    W = w,
                    H = h
                };

                board.Widgets.Add(widget);

                // E. Advance Cursors
                currentX += w;
                // Keep track of the tallest item in this row for the next wrap
                if (h > currentRowMaxHeight) currentRowMaxHeight = h;
            }

            return board;
        }

        // --------------------------------------------------------------------------
        // ROBUST HELPER METHODS
        // --------------------------------------------------------------------------

        private bool IsKpiPattern(DashboardSuggestion s)
        {
            if (s == null) return false;

            // 1. Check strict VisualPattern
            if (string.Equals(s.VisualPattern, "Scalar", StringComparison.OrdinalIgnoreCase)) return true;

            // 2. Check LayoutRole
            if (string.Equals(s.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase)) return true;

            // 3. Fallback: Check Prompt keywords safely
            string prompt = s.Prompt ?? string.Empty;
            if (prompt.Contains("KPI", StringComparison.OrdinalIgnoreCase)) return true;
            if (prompt.Contains("Single Value", StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        private string InferWidgetType(DashboardSuggestion s)
        {
            if (s == null) return "bar"; // Safe default

            // Priority: Explicit Pattern -> Layout Role -> Prompt Guess
            string pattern = s.VisualPattern ?? string.Empty;

            if (IsKpiPattern(s)) return "kpi";

            if (string.Equals(pattern, "Geospatial", StringComparison.OrdinalIgnoreCase)) return "map";
            if (string.Equals(pattern, "Table", StringComparison.OrdinalIgnoreCase)) return "table";
            if (string.Equals(pattern, "Flow", StringComparison.OrdinalIgnoreCase)) return "sankey";
            if (string.Equals(pattern, "Correlation", StringComparison.OrdinalIgnoreCase)) return "scatter";
            if (string.Equals(pattern, "Hierarchy", StringComparison.OrdinalIgnoreCase)) return "treemap";
            if (string.Equals(pattern, "Trend", StringComparison.OrdinalIgnoreCase)) return "line";
            if (string.Equals(pattern, "Composition", StringComparison.OrdinalIgnoreCase)) return "pie";

            // Fallback based on Prompt text
            string prompt = (s.Prompt ?? string.Empty).ToLowerInvariant();
            if (prompt.Contains("map") || prompt.Contains("location")) return "map";
            if (prompt.Contains("table") || prompt.Contains("list")) return "table";
            if (prompt.Contains("trend")) return "line";

            return "bar";
        }

        private (int w, int h) GetDefaultSize(string type)
        {
            switch (type.ToLowerInvariant())
            {
                case "kpi":
                    return (3, 2); // 4 per row
                case "map":
                case "table":
                case "sankey":
                case "heatmap":
                    return (6, 5); // 2 per row
                default:
                    return (6, 5); // Charts: 2 per row
            }
        }

        private WidgetCommon CreateSkeletonWidget(string type, DashboardSuggestion s)
        {
            WidgetCommon widget;
            string typeKey = type.ToLowerInvariant();

            // 1. Polymorphic Instantiation
            switch (typeKey)
            {
                case "kpi":
                    widget = new WidgetKpi
                    {
                        Type = "kpi",
                        Option = new WidgetKpi.KpiOption { Value = "..." } // Placeholder
                    };
                    break;

                case "map":
                    widget = new WidgetMap
                    {
                        Type = "map",
                        Option = new ViewMap()
                    };
                    break;

                case "table":
                    widget = new WidgetTable
                    {
                        Type = "table",
                        Option = new ViewTable()
                    };
                    break;

                default:
                    widget = new WidgetChart
                    {
                        Type = typeKey,
                        Option = new EChartsInitOpts()
                    };
                    break;
            }

            // 2. Common Properties
            widget.Id = Guid.NewGuid().ToString();
            widget.Name = s.Title ?? "Untitled Widget";
            widget.Description = s.Description ?? s.Prompt;
            widget.Created = DateTime.UtcNow;
            widget.LayoutRole = s.LayoutRole ?? "Analysis";

            // 3. Map Definitions (Dimensions & Measures)
            // IMPORTANT: Check both Lists AND DataContract to ensure the Skeleton has data
            widget.Dimensions = new List<Dimension>();
            widget.Measures = new List<Measure>();

            // A. Add Standard Dimensions
            if (s.Dimensions != null)
            {
                widget.Dimensions.AddRange(s.Dimensions.Select(d => new Dimension
                {
                    Id = d.Name,
                    Name = d.Name,
                    Type = d.Type,
                    Label = d.Name
                }));
            }

            // B. Add Standard Metrics
            if (s.Metrics != null)
            {
                widget.Measures.AddRange(s.Metrics.Select(m => new Measure
                {
                    Id = m.Name,
                    Name = m.Name,
                    Expression = m.Expression,
                    Label = m.Name
                }));
            }

            // C. Add DataContract definitions if missing (Normalization)
            if (s.DataContract != null)
            {
                AddMeasureIfMissing(widget.Measures, s.DataContract.XAxisMetric);
                AddMeasureIfMissing(widget.Measures, s.DataContract.YAxisMetric);
                AddMeasureIfMissing(widget.Measures, s.DataContract.SizeMetric);
                AddMeasureIfMissing(widget.Measures, s.DataContract.WeightMetric);

                AddDimensionIfMissing(widget.Dimensions, s.DataContract.EntityDimension);
                AddDimensionIfMissing(widget.Dimensions, s.DataContract.SourceDimension);
                AddDimensionIfMissing(widget.Dimensions, s.DataContract.TargetDimension);

                if (s.DataContract.HierarchyDimensions != null)
                {
                    foreach (var d in s.DataContract.HierarchyDimensions)
                        AddDimensionIfMissing(widget.Dimensions, d);
                }
            }

            return widget;
        }

        // Helpers to prevent duplicates when merging DataContract
        private void AddMeasureIfMissing(List<Measure> list, MetricInfo m)
        {
            if (m != null && !string.IsNullOrWhiteSpace(m.Name))
            {
                if (!list.Any(x => x.Name == m.Name))
                {
                    list.Add(new Measure { Id = m.Name, Name = m.Name, Expression = m.Expression, Label = m.Name });
                }
            }
        }

        private void AddDimensionIfMissing(List<Dimension> list, DimensionInfo d)
        {
            if (d != null && !string.IsNullOrWhiteSpace(d.Name))
            {
                if (!list.Any(x => x.Name == d.Name))
                {
                    list.Add(new Dimension { Id = d.Name, Name = d.Name, Type = d.Type, Label = d.Name });
                }
            }
        }

        // --------------------------------------------------------------------------------
        // 3. SHARED LAYOUT ENGINE (Zone Logic)
        // --------------------------------------------------------------------------------
        private void ApplyFrontierLayoutStrategy(List<WidgetCommon> widgets, int startY)
        {
            if (widgets == null || !widgets.Any()) return;

            // Group by Role
            var heroes = widgets.Where(w => IsRole(w, "Hero")).ToList();
            var trends = widgets.Where(w => IsRole(w, "Trend")).ToList();
            var drivers = widgets.Where(w => IsRole(w, "Driver") || IsRole(w, "Detail")).ToList();

            // Fallback classification
            var catchAll = widgets.Except(heroes).Except(trends).Except(drivers).ToList();
            if (catchAll.Any())
            {
                foreach (var w in catchAll)
                {
                    if (w.Type == "kpi" || w.Type == "gauge") heroes.Add(w);
                    else if (w.Type == "line" || w.Type == "area") trends.Add(w);
                    else drivers.Add(w);
                }
            }

            var misplaced = heroes.Where(w => w.Type != "kpi" && w.Type != "gauge").ToList();
            heroes = heroes.Except(misplaced).ToList();
            foreach (var w in misplaced) (w.Type == "line" || w.Type == "area" ? trends : drivers).Add(w);
            DashboardLayoutPacker.Layout(heroes, trends, drivers, startY);
        }

        // Backup for full board regeneration if needed
        private void ApplyFrontierLayoutStrategy(BoardFull board)
        {
            var widgets = board.Widgets ?? new List<WidgetCommon>();

            // Group by Role
            var heroes = widgets.Where(w => IsRole(w, "Hero")).ToList();
            var trends = widgets.Where(w => IsRole(w, "Trend")).ToList();
            var drivers = widgets.Where(w => IsRole(w, "Driver") || IsRole(w, "Detail")).ToList();

            // Fallback: If roles are missing, assign based on chart type
            var catchAll = widgets.Except(heroes).Except(trends).Except(drivers).ToList();
            if (catchAll.Any())
            {
                foreach (var w in catchAll)
                {
                    if (w.Type == "kpi" || w.Type == "gauge") heroes.Add(w);
                    else if (w.Type == "line" || w.Type == "area") trends.Add(w);
                    else drivers.Add(w);
                }
            }

            var misplaced = heroes.Where(w => w.Type != "kpi" && w.Type != "gauge").ToList();
            heroes = heroes.Except(misplaced).ToList();
            foreach (var w in misplaced) (w.Type == "line" || w.Type == "area" ? trends : drivers).Add(w);
            DashboardLayoutPacker.Layout(heroes, trends, drivers, 0);
        }

        // --------------------------------------------------------------------------------
        // 4. HELPERS
        // --------------------------------------------------------------------------------

        /// <summary>Display names of the board's sources ("Airline 360", a saved query's name).</summary>
        private static List<string> SourceNames(List<SourceRecord>? sources)
        {
            var names = new List<string>();
            foreach (var s in sources ?? new List<SourceRecord>())
            {
                try
                {
                    var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(s.ContainsKey("entity") ? s["entity"] : null));
                    var name = node?["name"]?.ToString() ?? node?["Name"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
                }
                catch { /* unnamed source */ }
            }
            return names;
        }

        private async Task MergeNewSources(List<SourceRecord> existing, List<SourceRequest> incoming)
        {
            if (incoming == null) return;

            var existingKeys = new HashSet<string>(
                existing.Select(s =>
                {
                    var f = s.ContainsKey("from") ? s["from"]?.ToString() : null;
                    var e = ExtractEntityId(s.ContainsKey("entity") ? s["entity"] : null);
                    return $"{f}::{e}";
                }),
                StringComparer.OrdinalIgnoreCase);

            foreach (var s in incoming)
            {
                var from = s.From?.ToString();
                var entityRaw = s.Entity?.ToString();
                var key = $"{from}::{entityRaw}";

                if (existingKeys.Contains(key)) continue;

                var hydrated = await HydrateSourceRecordAsync(from, entityRaw);
                if (hydrated != null)
                {
                    existing.Add(hydrated);
                    existingKeys.Add(key);
                }
            }
        }

        private static string ExtractEntityId(object entity)
        {
            if (entity == null) return null;
            if (entity is string s) return s;
            if (entity is long l) return l.ToString();
            if (entity is int i) return i.ToString();

            if (entity is JsonElement je)
            {
                if (je.ValueKind == JsonValueKind.String) return je.GetString();
                if (je.ValueKind == JsonValueKind.Number) return je.GetRawText();
                if (je.ValueKind == JsonValueKind.Object)
                {
                    if (je.TryGetProperty("id", out var idLower)) return idLower.ToString();
                    if (je.TryGetProperty("Id", out var idUpper)) return idUpper.ToString();
                }
                return je.ToString();
            }

            var idProp = entity.GetType().GetProperty("Id");
            return idProp?.GetValue(entity)?.ToString() ?? entity.ToString();
        }

        private async Task<SourceRecord> HydrateSourceRecordAsync(string from, string entityRaw)
        {
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(entityRaw)) return null;

            long.TryParse(entityRaw, out var entityId); // Used for DB lookups
            object hydratedEntity = null;

            switch (from.ToLowerInvariant())
            {
                case "product":
                    var product = await _context.Products
                        .Include(p => p.Connection)
                        .Include(p => p.Company)
                        .FirstOrDefaultAsync(p => p.Id == entityId);

                    if (product != null)
                    {
                        hydratedEntity = await MapProductToLightAsync(product);
                    }
                    break;

                case "repository":
                case "table":
                case "asset": // Handling 'asset' just in case
                    var repoId = entityRaw.StartsWith("Table/") ? entityRaw : "Table/" + entityRaw;
                    var repo = await _repositoryService.GetRepositoryDetailsAsync(repoId);
                    if (repo != null)
                    {
                        // Clean up heavy definitions if present
                        repo.Definitions = null;

                        // Hydrate platform if missing, using connection/platform provider logic
                        if (repo.Platform == null)
                        {
                            // Try to infer from repo properties or connection if available in repo details
                            // Note: RepositoryService usually populates basic platform info
                        }
                        hydratedEntity = repo;
                    }
                    break;

                case "query":
                case "explorer":
                    var explorer = await _context.Explorers.FirstOrDefaultAsync(e => e.Id == entityId);
                    if (explorer != null)
                    {
                        var nestedSource = await HydrateSourceRecordAsync(explorer.SourceFrom, explorer.SourceEntity);

                        hydratedEntity = new ExplorerQueryModel
                        {
                            Id = explorer.Id.ToString(),
                            Name = explorer.Name,
                            Note = explorer.Note,
                            Input = explorer.Input,
                            Pinned = explorer.Pinned,
                            Created = explorer.CreatedDate,
                            Source = new ExplorerSourceModel
                            {
                                From = explorer.SourceFrom,
                                Entity = nestedSource?.ContainsKey("entity") == true ? nestedSource["entity"] : explorer.SourceEntity
                            }
                        };
                    }
                    break;

                case "connection":
                    var conn = await _context.Connections.FindAsync(entityId);
                    if (conn != null)
                    {
                        hydratedEntity = new ConnectionLight
                        {
                            Id = conn.Id,
                            Name = conn.Name,
                            Status = conn.Status,
                            Note = conn.Note,
                            Platform = GetPlatformProfile(conn.PlatformName)
                        };
                    }
                    break;
            }

            // Return hydrated record or fallback to ID
            return new SourceRecord
            {
                ["from"] = from,
                ["entity"] = hydratedEntity ?? (long.TryParse(entityRaw, out var id) ? id : entityRaw)
            };
        }

        private async Task<ProductBaseLight> MapProductToLightAsync(ProductDB product)
        {
            var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
            var certification = product.Certification ?? new Certification { Status = "pending" };

            if (product.Kit == "asset")
            {
                RepositoryBase repository = null;
                if (!string.IsNullOrEmpty(product.RepositoryId))
                {
                    repository = await _repositoryService.GetRepositoryDetailsAsync("Table/" + product.RepositoryId);
                    if (repository != null)
                    {
                        repository.Definitions = null;
                        if (product.Connection != null)
                            repository.Platform = GetPlatformProfile(product.Connection.PlatformName);
                    }
                }

                var orchAssetLight = new ProductAssetLight
                {
                    Id = product.Id,
                    Name = product.Name,
                    Note = product.Note,
                    Status = product.Status,
                    Kit = product.Kit,
                    Certification = certification,
                    Department = department,
                    Connection = product.Connection != null ? new ConnectionLight
                    {
                        Id = product.Connection.Id,
                        Name = product.Connection.Name,
                        Status = product.Connection.Status,
                        Platform = GetPlatformProfile(product.Connection.PlatformName)
                    } : null,
                    Repository = repository
                };
                ProductLightMappingHelper.ApplyTableVisuals(orchAssetLight, repository);
                return orchAssetLight;
            }
            else
            {
                // 360 Product (Simplified mapping to avoid deep recursion in Orchestrator)
                // If deep assets are needed, you might need to query them here.
                return new ProductThreeSixtyLight
                {
                    Id = product.Id,
                    Name = product.Name,
                    Note = product.Note,
                    Status = product.Status,
                    Kit = product.Kit,
                    Certification = certification,
                    Department = department,
                    Assets = new List<ProductAssetLight>() // Populating assets requires more queries, kept empty for Light view
                };
            }
        }

        private PlatformProfile GetPlatformProfile(string platformKey)
        {
            var platformMap = PlatformProvider.GetPlatforms();
            var platformInfo = platformMap.FirstOrDefault(p => p.Key == platformKey);

            return new PlatformProfile
            {
                Key = platformKey,
                Label = platformInfo?.Label ?? platformKey,
                Type = platformInfo?.Type ?? "unknown",
                Image = platformInfo?.Image
            };
        }

        private string MapVisualPatternToType(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return "bar"; // default
            pattern = pattern.ToLowerInvariant();
            if (pattern.Contains("trend")) return "line";
            if (pattern.Contains("kpi") || pattern.Contains("scalar")) return "kpi";
            if (pattern.Contains("seatmap")) return "seatmap";
            if (pattern.Contains("geospatial") || pattern.Contains("map") || pattern.Contains("choropleth")) return "map";
            if (pattern.Contains("composition")) return "pie";
            if (pattern.Contains("ranking")) return "bar";
            return "bar";
        }

        private bool IsRole(WidgetCommon w, string role)
        {
            return w.LayoutRole?.Equals(role, StringComparison.OrdinalIgnoreCase) ?? false;
        }

        private void SetGrid(WidgetCommon w, int x, int y, int width, int height)
        {
            w.Grid = new GridPosition { X = x, Y = y, W = width, H = height };
        }

        public async Task<WidgetCommon> CreateWidgetFromComponent(ChartComponent component, OrchestrationContext context)
        {
            WidgetCommon widget = null;
            string type = component.Type.ToLowerInvariant();

            // ---------------------------------------------------------
            // 1. Chart Widgets (Bar, Line, Pie, Map, Scatter, etc.)
            // ---------------------------------------------------------
            if (type != "kpi")
            {
                var echartsOpts = new EChartsInitOpts();

                // PRIORITY 1: Dictionary (The "ToDict" Fix)
                if (component.Option is Dictionary<string, object> sourceDict)
                {
                    foreach (var kvp in sourceDict)
                    {
                        echartsOpts[kvp.Key] = kvp.Value;
                    }
                }
                // PRIORITY 2: JsonElement (Fallback for legacy serialized state)
                else if (component.Option is JsonElement jsonEl)
                {
                    try
                    {
                        var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonEl.GetRawText());
                        if (dict != null)
                        {
                            foreach (var kvp in dict) echartsOpts[kvp.Key] = kvp.Value;
                        }
                    }
                    catch { /* Ignore invalid JSON */ }
                }
                // PRIORITY 3: Generic Object (Last Resort)
                else if (component.Option != null)
                {
                    try
                    {
                        var json = JsonSerializer.Serialize(component.Option);
                        var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(json);
                        if (dict != null)
                        {
                            foreach (var kvp in dict) echartsOpts[kvp.Key] = kvp.Value;
                        }
                    }
                    catch { /* Ignore serialization errors */ }
                }

                widget = new WidgetChart
                {
                    Type = type,
                    Option = echartsOpts,
                    View = component.View
                };
            }
            // ---------------------------------------------------------
            // 2. KPI Widgets
            // ---------------------------------------------------------
            else
            {
                object kpiValue = "N/A";
                string kpiTrend = null;
                string kpiSign = null;
                string kpiColor = null;
                string kpiSymbol = null;
                string kpiFormat = null;
                object kpiCompare = null;

                // Handle the new Dictionary structure for KPIs
                if (component.Option is Dictionary<string, object> dict)
                {
                    if (dict.TryGetValue("value", out var val)) kpiValue = val;
                    if (dict.TryGetValue("trend", out var tr)) kpiTrend = tr?.ToString();
                    if (dict.TryGetValue("sign", out var sn)) kpiSign = sn?.ToString();
                    if (dict.TryGetValue("color", out var co)) kpiColor = co?.ToString();
                    if (dict.TryGetValue("symbol", out var ic)) kpiSymbol = ic?.ToString();
                    if (dict.TryGetValue("format", out var fm)) kpiFormat = fm?.ToString();
                    if (dict.TryGetValue("compare", out var cp)) kpiCompare = cp;
                }
                // Fallback for JsonElement
                else if (component.Option is JsonElement jsonEl)
                {
                    try
                    {
                        if (jsonEl.TryGetProperty("value", out var v)) kpiValue = v.ToString();
                        if (jsonEl.TryGetProperty("trend", out var t)) kpiTrend = t.GetString();
                        if (jsonEl.TryGetProperty("sign", out var s)) kpiSign = s.GetString();
                        if (jsonEl.TryGetProperty("color", out var co)) kpiColor = co.GetString();
                        if (jsonEl.TryGetProperty("symbol", out var ic)) kpiSymbol = ic.GetString();
                    }
                    catch { /* Ignore */ }
                }
                // Fallback for Anonymous Object
                else if (component.Option != null)
                {
                    try
                    {
                        var json = JsonSerializer.Serialize(component.Option);
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("value", out var v)) kpiValue = v.ToString();
                        if (root.TryGetProperty("trend", out var t)) kpiTrend = t.GetString();
                        if (root.TryGetProperty("sign", out var s)) kpiSign = s.GetString();
                        if (root.TryGetProperty("color", out var c)) kpiColor = c.GetString();
                        if (root.TryGetProperty("symbol", out var sy)) kpiSymbol = sy.GetString();
                    }
                    catch { /* Ignore */ }
                }

                widget = new WidgetKpi
                {
                    Type = "kpi",
                    Option = new WidgetKpi.KpiOption
                    {
                        Value = kpiValue,
                        Trend = kpiTrend,
                        Sign = kpiSign,
                        Color = kpiColor,
                        Symbol = kpiSymbol,
                        Format = kpiFormat,
                        Compare = kpiCompare
                    }
                };
            }

            // ---------------------------------------------------------
            // 3. Common Properties & Field Mapping
            // ---------------------------------------------------------
            if (widget != null)
            {
                var sourceTableId = component.UsedMetrics?.FirstOrDefault()?.SourceTableId
                            ?? component.UsedDimensions?.FirstOrDefault()?.SourceTableId;

                widget.Semantic = sourceTableId;

                var usedTableIds = new HashSet<string>();

                if (component.UsedMetrics != null)
                    foreach (var m in component.UsedMetrics)
                        if (!string.IsNullOrEmpty(m.SourceTableId)) usedTableIds.Add(m.SourceTableId);

                if (component.UsedDimensions != null)
                    foreach (var d in component.UsedDimensions)
                        if (!string.IsNullOrEmpty(d.SourceTableId)) usedTableIds.Add(d.SourceTableId);

                // 2. Lookup Sources from the Context Registry
                if (context.Datasets != null)
                {
                    var relevantDatasets = context.Datasets
                        .Where(ds => usedTableIds.Contains(ds.Id) && ds.Source != null)
                        .Select(ds => ds.Source)
                        .Distinct();

                    var groupedSources = context.Datasets
                        .Where(ds => usedTableIds.Contains(ds.Id) && ds.Source != null)
                        .Select(ds => new
                        {
                            From = ds.Source.TryGetValue("from", out var f) ? f.ToString() : (ds.Source.TryGetValue("From", out var F) ? F.ToString() : null),
                            Entity = ds.Source.TryGetValue("entity", out var e) ? e.ToString() : (ds.Source.TryGetValue("Entity", out var E) ? E.ToString() : null)
                        })
                        .Where(x => x.From != null && x.Entity != null)
                        .GroupBy(x => new { x.From, x.Entity })
                        .Select(g => g.First())
                        .ToList();

                    foreach (var src in groupedSources)
                    {
                        var hydrated = await HydrateSourceRecordAsync(src.From, src.Entity);
                        if (hydrated != null) widget.Sources.Add(hydrated);
                    }
                }

                widget.Id = Guid.NewGuid().ToString();
                widget.Name = component.Title;
                widget.Created = DateTime.UtcNow;
                widget.Owner = new UserLight(); // Initialize Owner
                widget.Query = component.ExecutedSql;
                widget.QueryTemplate = component.SqlTemplate;
                widget.Insight = component.Insight;
                widget.Description = component.Description;
                widget.LayoutRole = component.LayoutRole;

                ChartMetricsHydrationHelper.Hydrate(component.ChartMetrics, component, context);
                widget.Metrics = component.ChartMetrics;
                widget.Series = component.Series;
                widget.Config = component.InternalConfig;

                WidgetEnrichmentHelper.EnrichWidgetFields(widget, component, context);
                WidgetDatasetFriendlyLabelsHelper.ApplyDatasetFriendlyLabels(widget, component, context, usedTableIds, fallbackToAllDatasetsWhenUnscoped: false);
            }

            return widget;
        }

        public List<DatasetReference> GetEnrichedDatasets(OrchestrationContext context)
        {
            if (context.Datasets == null) return new List<DatasetReference>();

            // We iterate over the Datasets (which contain the Friendly Name and IDs)
            // and enrich them with the Schema (Dimensions/Measures) from SemanticViews
            foreach (var dataset in context.Datasets)
            {
                var view = context.SemanticViews?.FirstOrDefault(v => v.TableId == dataset.Id);

                if (view != null)
                {
                    dataset.Dimensions = view.Dimensions?.Select(d => new Dimension
                    {
                        Id = d.Name,
                        Name = d.Name,
                        Label = d.Label ?? d.Name,
                        Type = d.DataType,
                        Flag = "dimension",
                        Description = d.Description
                    }).ToList() ?? new List<Dimension>();

                    dataset.Measures = view.Measures?.Select(m => new Measure
                    {
                        Id = m.Name,
                        Name = m.Name,
                        Label = m.Label ?? m.Name,
                        Expression = m.Expression,
                        DataType = m.DataType,
                        Flag = "measure",
                        Description = m.Description
                    }).ToList() ?? new List<Measure>();

                    dataset.Columns = view.TableColumns?.Select(c => new Dimension
                    {
                        Id = c.Name,
                        Name = c.Name,
                        Label = c.Label ?? c.Name,
                        Type = c.DataType,
                        Flag = "column",
                        Description = c.Description
                    }).ToList() ?? new List<Dimension>();
                }
                else
                {
                    // Safety init if no schema found (e.g. connection error)
                    dataset.Dimensions = new List<Dimension>();
                    dataset.Measures = new List<Measure>();
                    dataset.Columns = new List<Dimension>();
                }
            }

            return context.Datasets;
        }
    }
}