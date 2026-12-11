using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Services; // <-- New
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.BI; // <-- New
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    public class DashboardAgent
    {
        // --- TOOLS & SERVICES ---
        private readonly DataProfilingSqlGenerationTool _profilingTool;
        private readonly DataRelationshipDiscoveryTool _relationshipDiscoveryTool;
        private readonly PromptRefinementTool _promptRefinementTool;
        private readonly DashboardSuggestionTool _suggestionTool;
        private readonly DashboardSqlGenerationTool _sqlGenerationTool;
        private readonly ParallelSqlExecutionTool _parallelExecutionTool;
        private readonly VisualIntelligenceTool _visualIntelligenceTool;
        private readonly IntelligentDashChartSelectionTool _chartSelectionTool;
        private readonly VisualizationTool _visualizationTool;
        private readonly FilterHydrationService _filterHydrationService;
        private readonly ViewHydrationTool _viewHydrationTool;
        private readonly IconSelectionTool _iconSelectionTool;
        private SchemaScopingAgent _schemaScopingAgent;
        private readonly ConceptResolutionTool _conceptResolutionTool;
        private readonly OntologyTraversalTool _ontologyTraversalTool;
        private readonly DashboardAnalyst _analyst;
        private readonly ILogger<DashboardAgent> _logger;

        public DashboardAgent(
            DataProfilingSqlGenerationTool profilingTool,
            DataRelationshipDiscoveryTool relationshipDiscoveryTool,
            PromptRefinementTool promptRefinementTool,
            DashboardSuggestionTool suggestionTool,
            DashboardSqlGenerationTool sqlGenerationTool,
            ParallelSqlExecutionTool parallelExecutionTool,
            VisualIntelligenceTool visualIntelligenceTool,
            IntelligentDashChartSelectionTool chartSelectionTool,
            VisualizationTool visualizationTool,
            ViewHydrationTool viewHydrationTool,
            FilterHydrationService filterHydrationService,
            IconSelectionTool iconSelectionTool,
            SchemaScopingAgent schemaScopingAgent,
            ConceptResolutionTool conceptResolutionTool,
            OntologyTraversalTool ontologyTraversalTool,
            ILogger<DashboardAgent> logger,
            DashboardAnalyst analyst = null)
        {
            _profilingTool = profilingTool;
            _relationshipDiscoveryTool = relationshipDiscoveryTool;
            _promptRefinementTool = promptRefinementTool;
            _suggestionTool = suggestionTool;
            _sqlGenerationTool = sqlGenerationTool;
            _parallelExecutionTool = parallelExecutionTool;
            _visualIntelligenceTool = visualIntelligenceTool;
            _chartSelectionTool = chartSelectionTool;
            _visualizationTool = visualizationTool;
            _viewHydrationTool = viewHydrationTool;
            _filterHydrationService = filterHydrationService;
            _iconSelectionTool = iconSelectionTool;
            _schemaScopingAgent = schemaScopingAgent;
            _conceptResolutionTool = conceptResolutionTool;
            _ontologyTraversalTool = ontologyTraversalTool;
            _analyst = analyst;
            _logger = logger;
        }


        /// <summary>
        /// Migration: each rebuilt widget keeps the source visual's chart type where its data has that shape (a line
        /// stays a line, a bar a bar, a donut a donut); KPIs, maps, scatters and tables keep what the data supports.
        /// </summary>
        private static void KeepReferenceChartTypes(List<ExecutedQueryContext>? contexts, OrchestrationContext context)
        {
            if (contexts == null) return;
            var categorical = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bar", "column", "line", "area", "pie", "donut", "treemap", "funnel", "combo" };
            foreach (var ctx in contexts)
            {
                var title = ctx.QueryResult?.Title;
                if (title == null || ctx.Directive == null || !context.ReferenceSlots.TryGetValue(title, out var visual)) continue;
                var chosen = ctx.Directive.ChartType ?? "";
                // a table can show any result: a source table or matrix stays one
                if (visual.Type is "table" or "matrix" && chosen is not ("table" or "kpi")) { ctx.Directive.ChartType = "table"; continue; }
                if (!categorical.Contains(chosen)) continue; // kpi, map, scatter, heatmap…: the data decides
                var want = visual.Type switch
                {
                    "line" => "line",
                    "area" => "area",
                    "column" or "bar" or "stacked" or "waterfall" => "bar",
                    "combo" => "combo",
                    "pie" => "pie",
                    "donut" => "donut",
                    "treemap" => "treemap",
                    "funnel" => "funnel",
                    _ => null,
                };
                // a pie needs one measure; a line/area needs an ordered axis or several points
                if (want is "pie" or "donut" && (ctx.Metrics?.Count ?? 1) > 1) want = null;
                if (want != null && !string.Equals(want, chosen, StringComparison.OrdinalIgnoreCase)) ctx.Directive.ChartType = want;
            }
        }

        /// <summary>
        /// Migration coverage: drop invented reference ids, link widgets to visuals by title, then plan once more for
        /// the data visuals still missing (unless the plan's notes say why one can't be rebuilt).
        /// </summary>
        private async Task EnsureReferenceCoverageAsync(OrchestrationContext context, List<DashboardSuggestion> suggestions, string brief, DashboardStrategyPlan? plan)
        {
            var all = context.References.SelectMany(r => r.DataVisuals).ToList();
            var valid = all.Select(v => v.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in suggestions)
                if (w.ReferenceId == null || !valid.Contains(w.ReferenceId) || !claimed.Add(w.ReferenceId)) w.ReferenceId = null;
            foreach (var w in suggestions.Where(w => w.ReferenceId == null && !string.IsNullOrWhiteSpace(w.Title)))
            {
                var match = all.FirstOrDefault(v => !claimed.Contains(v.Id) && string.Equals(v.Title?.Trim(), w.Title.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match != null) { w.ReferenceId = match.Id; claimed.Add(match.Id); }
            }
            var notes = string.Join("\n", plan?.ThinkingProcess ?? new List<string>());
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(notes, @"Not rebuilt \[(r\d+p\d+v\d+)\]:?\s*([^\n]*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                if (all.FirstOrDefault(v => v.Id.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) is { } skipped && !claimed.Contains(skipped.Id))
                    skipped.SkipReason = m.Groups[2].Value.Trim().TrimEnd('.', '"');
            var missing = all.Where(v => !claimed.Contains(v.Id) && v.SkipReason == null).ToList();
            if (missing.Count == 0) return;

            await context.ReportProgressAsync($"Rebuilding {missing.Count} more visual{(missing.Count == 1 ? "" : "s")} from your dashboard", "working", null);
            var extraBrief = brief + "\n\n# ONLY THESE REFERENCE VISUALS ARE STILL MISSING — plan exactly one widget for each, with its referenceId (the others are planned already)\n"
                             + string.Join("\n", missing.Select(v => $"[{v.Id}] {v.Type} \"{v.Title ?? "untitled"}\" on page \"{v.Page}\" — measures: {string.Join(", ", v.Measures)}; by: {string.Join(", ", v.Dimensions)}"));
            var existing = string.Join("\n", suggestions.Select(s => $"- \"{s.Title}\" [{s.ReferenceId}] {s.VisualPattern}: {string.Join(", ", s.Metrics?.Select(m => m?.Name) ?? Enumerable.Empty<string?>())}"));
            try
            {
                var extra = await _suggestionTool.ExecuteAsync(new Dictionary<string, object> { { "user_request", extraBrief } }, context, context.ScopedYaml, existing);
                if (extra is DashboardStrategyPlan more && more.Widgets != null)
                    foreach (var w in more.Widgets.Where(w => w?.ReferenceId != null && missing.Any(v => v.Id.Equals(w.ReferenceId, StringComparison.OrdinalIgnoreCase)) && claimed.Add(w.ReferenceId!)))
                        suggestions.Add(w);
                foreach (var v in missing.Where(v => !claimed.Contains(v.Id))) v.SkipReason ??= "No comparable data was found for it.";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Second migration pass failed");
                foreach (var v in missing) v.SkipReason ??= "Couldn't be planned on this data.";
            }
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            try
            {
                string boardTitle = "Untitled Dashboard";
                string? briefGoal = null, briefAudience = null;
                var userPrompt = context.Message;

                // --- STEP 1: REFINE USER PROMPT INTO A STRUCTURED BRIEF ---
                await context.ReportProgressAsync("Understanding your dashboard goal...", "working", null);
                var refineResult = await _promptRefinementTool.ExecuteAsync(
                    new Dictionary<string, object> { { "user_request", context.Message } }, context);

                string refinedJsonForNextStep;
                if (refineResult is RefinedAnalyticBrief briefObj)
                {
                    boardTitle = briefObj.Title;
                    briefGoal = briefObj.Goal;
                    briefAudience = briefObj.Audience;
                    refinedJsonForNextStep = JsonSerializer.Serialize(briefObj);
                    await DashboardTrace.EmitAsync(context, "Understood your request", BuildRequestTrace(briefObj, context));
                    if (briefObj.ThinkingProcess != null && briefObj.ThinkingProcess.Any())
                        await context.ReportProgressAsync("Dashboard goal confirmed", "info", briefObj.ThinkingProcess);
                }
                else
                {
                    refinedJsonForNextStep = refineResult.ToString();
                }

                // --- STEP 1.5: SCHEMA SCOPING (temporarily disabled — use full semantic YAML via SemanticModelMapper + TableNameQuoter) ---
                /*
                await context.ReportProgressAsync("Identifying relevant data...", "working", null);
                var scopedCtx = await _schemaScopingAgent.ExecuteAsync(
                    refinedJsonForNextStep,
                    context.TenantId,
                    context.SemanticViews,
                    context.ScopedMetadata);

                if (!scopedCtx.IsFeasible)
                {
                    // Scoping failed — surface reason to user but do NOT stop the pipeline.
                    // The suggestion tool will fall back to the full schema automatically.
                    _logger.LogWarning(
                        "SchemaScopingAgent returned infeasible: {Reason}. Proceeding with full schema.",
                        scopedCtx.FeasibilityReason);
                    await context.ReportProgressAsync(scopedCtx.FeasibilityReason, "info", null);
                }
                else
                {
                    var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(
                                    context.Connection?.PlatformName?.ToLowerInvariant() ?? "postgres");

                    context.ScopedYaml = SchemaScopingAgent.BuildScopedYaml(scopedCtx, dialect);
                    _logger.LogInformation(
                        "SchemaScopingAgent scoped to {Count} tables via {Strategy}.",
                        scopedCtx.SelectedTables.Count,
                        scopedCtx.StrategyUsed);
                }
                */

                // --- STEP 1.6: ONTOLOGY-AWARE SCHEMA SCOPING (Phase 4) ---
                /*
                if (context.Is360Product)
                {
                    var resolvedConcepts = await _conceptResolutionTool.ResolveAsync(context.Message, context.OntologyConcepts);
                    if (resolvedConcepts.Any())
                    {
                        await context.ReportProgressAsync("Resolving business concepts for dashboard...", "working", null);
                        var conceptIds = resolvedConcepts.Select(c => c.Id).ToList();
                        var traversalResult = await _ontologyTraversalTool.ExecuteAsync(new Dictionary<string, object>
                        {
                            { "concept_ids", conceptIds },
                            { "max_hops", 3 }
                        }, context) as List<OntologyTraversalResult>;

                        if (traversalResult?.Any() == true)
                        {
                            var scopedTableIds = traversalResult
                                .SelectMany(r => r.TableIds)
                                .Distinct()
                                .ToList();

                            scopedTableIds.AddRange(resolvedConcepts.SelectMany(c => c.MappedTableIds));
                            scopedTableIds = scopedTableIds.Distinct().ToList();

                            if (scopedTableIds.Any() && context.SemanticViews?.Any() == true)
                            {
                                var originalCount = context.SemanticViews.Count;
                                context.SemanticViews = context.SemanticViews
                                    .Where(sv => scopedTableIds.Contains(sv.TableId))
                                    .ToList();

                                _logger.LogInformation(
                                    "Dashboard ontology scoping narrowed SemanticViews from {OriginalCount} to {ScopedCount} tables.",
                                    originalCount, context.SemanticViews.Count);
                            }
                        }
                    }
                }
                */

                // --- STEP 2: GENERATE DASHBOARD LAYOUT & IDENTIFY GLOBAL FILTERS ---
                await context.ReportProgressAsync("Designing your dashboard...", "working", null);
                // Coordinates are often only raw columns (or hidden behind derived ones): list them as dimensions so
                // the planner knows a map is possible.
                ExposeCoordinates(context);
                var existingSummary = BuildExistingWidgetsSummary(context.Board);
                var suggestionResult = await _suggestionTool.ExecuteAsync(
                    new Dictionary<string, object> { { "user_request", refinedJsonForNextStep } },
                    context,
                    context.ScopedYaml,
                    existingSummary);


                List<DashboardSuggestion> suggestions = new List<DashboardSuggestion>();
                List<GlobalFilterDefinition> extractedGlobalFilters = new List<GlobalFilterDefinition>();

                if (suggestionResult is DashboardStrategyPlan plan && plan.Widgets != null)
                {
                    suggestions = plan.Widgets;


                    if (plan.GlobalFilterCandidates != null)
                    {
                        extractedGlobalFilters = plan.GlobalFilterCandidates;
                    }

                    if (plan.ThinkingProcess != null && plan.ThinkingProcess.Any())
                    {
                        await context.ReportProgressAsync("Planning the dashboard layout", "info", plan.ThinkingProcess);
                    }
                }
                else if (suggestionResult is List<DashboardSuggestion> legacyList)
                {
                    suggestions = legacyList; // Fallback for older format
                }

                if (!suggestions.Any()) throw new InvalidOperationException("Dashboard suggestion tool failed to generate a layout plan.");

                // Migration: every data visual of the attached dashboard gets a widget (one focused second pass for
                // any the first plan left out), unless the planner said why it can't be rebuilt.
                if (context.References.Count > 0)
                    await EnsureReferenceCoverageAsync(context, suggestions, refinedJsonForNextStep, suggestionResult as DashboardStrategyPlan);

                // Trends read best by month: replace a daily date with the month grain unless the user asked for days.
                // fields the planner took from a metric view ("mv:…", "alias|field") become joined fields
                foreach (var w in suggestions.Where(x => x?.Dimensions != null))
                    for (int i = 0; i < w.Dimensions.Count; i++)
                        if (Tools.Helpers.MetricViews.ResolvePlanned(context, w.Dimensions[i]) is { } joined) w.Dimensions[i] = joined;
                // flows / hierarchies / correlations: their contract fields resolved (joins) and selected
                foreach (var w in suggestions.Where(x => x != null))
                {
                    Tools.Helpers.AnalysisOpportunities.ResolveContract(context, w);
                    Tools.Helpers.AnalysisOpportunities.CompletePatterns(context, w);
                }
                // a metric view's measures are its base table's: point them at that table
                foreach (var w in suggestions.Where(x => x?.Metrics != null))
                    foreach (var m in w.Metrics.Where(m => m?.SourceTableId?.StartsWith(Tools.Helpers.MetricView.Prefix) == true))
                        m.SourceTableId = m.SourceTableId[Tools.Helpers.MetricView.Prefix.Length..];
                EnforceMonthlyTrends(suggestions, context);
                // A map needs coordinates: join the related table that has them, or show a ranked bar instead.
                if (context.References.Count == 0) EnsureRequestedMap(suggestions, context);
                EnforceMapCoordinates(suggestions, context);
                // must-answer guard: a view the request names in so many words is never left out
                foreach (var t in context.References.Count > 0 ? new List<string>() : Tools.Helpers.GeoWidgets.EnsureRequested(suggestions, context))
                    _logger.LogInformation("Must-answer guard added {Title}", t);
                // choropleths, path maps and seat maps: their own fields (a region; two ends with coordinates; the aircraft)
                foreach (var w in suggestions.Where(x => x != null && Tools.Helpers.GeoWidgets.Visual(x.VisualPattern) is { chartType: "seatmap" } or { layer: "regions" or "flows" }))
                {
                    var (chartType, layer) = Tools.Helpers.GeoWidgets.Visual(w.VisualPattern)!.Value;
                    w.SqlHint = Tools.Helpers.GeoWidgets.Prepare(w, context, chartType, layer);
                    _logger.LogInformation("Visual prep {Pattern} '{Title}': dims [{Dims}] metrics [{Metrics}]", w.VisualPattern, w.Title,
                        string.Join(", ", w.Dimensions.Select(d => $"{d.SqlAlias ?? d.Id}@{d.SourceTableId}{(d.Join != null ? "+join" : "")}")),
                        string.Join(", ", w.Metrics.Select(m => $"{m.Expression}@{m.SourceTableId}")));
                }
                // a widget whose measures all come from an empty table can only show 0 or nothing
                if (context.EmptyTables?.Count > 0)
                    suggestions.RemoveAll(w => w?.Metrics?.Count > 0 && w.Metrics.All(m => m?.SourceTableId != null && context.EmptyTables.Contains(m.SourceTableId)));
                // Two headline cards with the same formula under different names say the same thing twice.
                DropDuplicateHeroes(suggestions);

                // Ensure unique filters (deduplicate by ID)
                var globalFilterCandidates = extractedGlobalFilters
                    .GroupBy(f => f.Id)
                    .Select(g => g.First())
                    .ToList();

                foreach (var widget in suggestions)
                {
                    widget.Filters ??= new List<FilterInfo>();

                    foreach (var globalDef in globalFilterCandidates)
                    {
                        var widgetSourceTableIds = widget.Metrics.Where(m => m != null).Select(m => m.SourceTableId)
                            .Concat(widget.Dimensions.Where(d => d != null).Select(d => d.SourceTableId))
                            .Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();

                        if (widget.DataContract != null)
                        {
                            if (!string.IsNullOrEmpty(widget.DataContract.WeightMetric?.SourceTableId))
                                widgetSourceTableIds.Add(widget.DataContract.WeightMetric.SourceTableId);
                            if (!string.IsNullOrEmpty(widget.DataContract.XAxisMetric?.SourceTableId))
                                widgetSourceTableIds.Add(widget.DataContract.XAxisMetric.SourceTableId);
                            if (!string.IsNullOrEmpty(widget.DataContract.YAxisMetric?.SourceTableId))
                                widgetSourceTableIds.Add(widget.DataContract.YAxisMetric.SourceTableId);
                            if (!string.IsNullOrEmpty(widget.DataContract.EntityDimension?.SourceTableId))
                                widgetSourceTableIds.Add(widget.DataContract.EntityDimension.SourceTableId);
                            if (!string.IsNullOrEmpty(widget.DataContract.SourceDimension?.SourceTableId))
                                widgetSourceTableIds.Add(widget.DataContract.SourceDimension.SourceTableId);
                            if (!string.IsNullOrEmpty(widget.DataContract.TargetDimension?.SourceTableId))
                                widgetSourceTableIds.Add(widget.DataContract.TargetDimension.SourceTableId);
                        }

                        bool isPhysicalMatch = widgetSourceTableIds.Contains(globalDef.SemanticTarget.TableId);

                        bool isVirtualMatch = false;
                        if (!isPhysicalMatch && context.VirtualToPhysicalTableMap != null)
                        {
                            foreach (var srcId in widgetSourceTableIds)
                            {
                                if (context.VirtualToPhysicalTableMap.TryGetValue(srcId, out var physId) &&
                                    string.Equals(physId, globalDef.SemanticTarget.TableId, StringComparison.OrdinalIgnoreCase))
                                {
                                    var virtualView = context.SemanticViews?.FirstOrDefault(v => v.TableId == srcId);
                                    if (virtualView != null)
                                    {
                                        bool hasColumn =
                                            virtualView.TableColumns?.Any(c => string.Equals(c.Name, globalDef.SemanticTarget.ColumnName, StringComparison.OrdinalIgnoreCase)) == true ||
                                            virtualView.Dimensions?.Any(d => string.Equals(d.Name, globalDef.SemanticTarget.ColumnName, StringComparison.OrdinalIgnoreCase)) == true;

                                        if (hasColumn)
                                        {
                                            isVirtualMatch = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }

                        if (isPhysicalMatch || isVirtualMatch)
                        {
                            widget.GlobalFilterCandidates.Add(globalDef);
                        }
                    }
                }

                // Fallback: If no root filters, check if they were nested in widgets (Legacy/Backup)
                if (!globalFilterCandidates.Any())
                {
                    globalFilterCandidates = suggestions
                        .Where(s => s.GlobalFilterCandidates != null)
                        .SelectMany(s => s.GlobalFilterCandidates)
                        .GroupBy(f => f.Id)
                        .Select(g => g.First())
                        .ToList();
                }

                await context.ReportProgressAsync("Draft dashboard ready", "success", suggestions);

                // --- STEP 3: HYDRATE FILTER VALUES (RUNS IN PARALLEL) ---
                Task<List<HydratedFilter>> hydrationTask = Task.FromResult(new List<HydratedFilter>());
                if (globalFilterCandidates.Any())
                {
                    await context.ReportProgressAsync("Preparing filter choices...", "working", null);
                    // This task starts now and runs in the background while SQL is generated.
                    hydrationTask = _filterHydrationService.HydrateFiltersAsync(globalFilterCandidates, context);
                }

                // --- STEP 4: GENERATE TOKENIZED SQL TEMPLATES ---
                await context.ReportProgressAsync("Preparing widget queries...", "working", null);
                // the page (tab) each widget goes on, by title: titles are final from here on
                context.WidgetPages.Clear();
                var activePageName = context.Board?.Pages?.FirstOrDefault(p => p.Id == context.ActivePage)?.Name
                                     ?? context.Board?.Pages?.FirstOrDefault()?.Name;
                if (!string.IsNullOrWhiteSpace(activePageName))
                    foreach (var sg in suggestions.Where(sg => sg != null && string.IsNullOrWhiteSpace(sg.Page)))
                        sg.Page = activePageName;
                foreach (var sg in suggestions.Where(sg => !string.IsNullOrWhiteSpace(sg?.Page) && !string.IsNullOrWhiteSpace(sg.Title)))
                    context.WidgetPages[sg.Title] = sg.Page.Trim();
                // migration: which reference visual each widget rebuilds (its place on the page, the migration report)
                context.ReferenceSlots.Clear();
                if (context.References.Count > 0)
                {
                    var byId = context.References.SelectMany(r => r.DataVisuals).ToDictionary(v => v.Id, StringComparer.OrdinalIgnoreCase);
                    foreach (var sg in suggestions.Where(x => !string.IsNullOrWhiteSpace(x?.ReferenceId) && !string.IsNullOrWhiteSpace(x.Title)))
                        if (byId.TryGetValue(sg.ReferenceId!, out var visual))
                        {
                            visual.BuiltAs = sg.Title;
                            visual.FieldMap = sg.FieldMap;
                            context.ReferenceSlots[sg.Title] = visual;
                        }
                }

                var sqlPayloads = await _sqlGenerationTool.ExecuteAsync(new Dictionary<string, object> { { "suggestions", suggestions } }, context) as List<SqlGenerationPayload>
                                  ?? new List<SqlGenerationPayload>();

                // --- STEP 5: EXECUTE SQL WITH DEFAULT (INACTIVE) FILTERS ---

                await context.ReportProgressAsync($"Loading data for {sqlPayloads.Count} dashboard views...", "working", null);
                var executedContexts = sqlPayloads.Any()
                    ? await _parallelExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "queries", sqlPayloads } }, context) as List<ExecutedQueryContext> ?? new List<ExecutedQueryContext>()
                    : new List<ExecutedQueryContext>();

                // --- STEP 5.5: ONE REPAIR PASS (failed to run, or no SQL produced) ---
                var failedBefore = executedContexts.Count(e => !e.QueryResult.Success) + suggestions.Count(sg => sg != null && !sqlPayloads.Any(p => p.SuggestionTitle == sg.Title));
                executedContexts = await RepairFailedWidgetsAsync(suggestions, sqlPayloads, executedContexts, context);
                var repairedCount = Math.Max(0, failedBefore - executedContexts.Count(e => !e.QueryResult.Success) - suggestions.Count(sg => sg != null && !executedContexts.Any(e => e.QueryResult.Title == sg.Title)));

                var successfulContexts = executedContexts.Where(e => e.QueryResult.Success).ToList();
                if (!successfulContexts.Any())
                    throw new InvalidOperationException(
                        "None of the dashboard queries could run. " +
                        (executedContexts.FirstOrDefault(e => !e.QueryResult.Success)?.QueryResult.ErrorMessage is { } firstError
                            ? "First error: " + Shorten(firstError, 300)
                            : "The model produced no usable SQL."));
                LogQueryContexts("STEP 5: SQL EXECUTION RESULTS", successfulContexts);

                // --- STEP 5.6: KPI CONTEXT (recent period vs the one before) ---
                await AddKpiComparisonsAsync(successfulContexts, context);

                // --- STEP 6: DETERMINISTIC CHART SELECTION ---
                await context.ReportProgressAsync("Choosing the best visuals...", "working", null);
                // OLD (LLM-based Visual Intelligence - commented out for performance):
                // var intelligentContexts = await _visualIntelligenceTool.ExecuteAsync(new Dictionary<string, object> { { "query_contexts", successfulContexts } }, context) as List<ExecutedQueryContext>;
                var intelligentContexts = await _chartSelectionTool.ExecuteWithContextAsync(successfulContexts, context) as List<ExecutedQueryContext>;

                // --- STEP 6.5: DIVERSITY PASS (prevent all-bar-chart dashboards) ---
                // a migration keeps the source's chart types (no variety pass); otherwise vary the chart types
                if (context.References.Count > 0) KeepReferenceChartTypes(intelligentContexts, context);
                else DashboardDiversityPass.Apply(intelligentContexts);
                LogQueryContexts("STEP 6: CHART SELECTION + DIVERSITY", intelligentContexts);

                // --- STEP 7: RENDER FINAL VISUALIZATIONS (ECharts Option) ---
                await context.ReportProgressAsync("Building the final visuals...", "working", null);
                //var vizComponents = await _visualizationTool.ExecuteAsync(new Dictionary<string, object> { { "query_contexts", intelligentContexts } }, context);

                // --- STEP 7.5: HYDRATE STRICT VIEWS (KPI, Map, Chart, Table) ---
                await context.ReportProgressAsync("Preparing dashboard widgets...", "working", null);
                var hydratedComponents = await _viewHydrationTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "query_contexts", intelligentContexts },
                }, context) as List<ChartComponent>;

                LogVizComponents("STEP 7: FINAL COMPONENTS", hydratedComponents);

                // --- STEP 7.6: AI ICON SELECTION FOR KPIs ---
                // --- STEP 7.55: ANALYST (reads the returned data; runs alongside icon selection) ---
                await context.ReportProgressAsync("Checking the data...", "working", null);
                var analysisTask = _analyst != null
                    ? _analyst.AnalyzeAsync(hydratedComponents, context)
                    : Task.FromResult<DashboardAnalysis>(null);

                hydratedComponents = await _iconSelectionTool.AssignIconsAsync(hydratedComponents, boardTitle, new ValuePulse.Backend.Connectors.AI.AiModelRequestContext
                {
                    CompanyId = context.TenantId,
                    UserId = context.UserId,
                    SessionId = context.SessionId,
                    ComponentId = "icon-selection-tool",
                    ComponentName = "Icon Selection Tool",
                });

                // --- STEP 8: AWAIT HYDRATION & PACKAGE FINAL RESPONSE --- 
                var hydratedFilters = await hydrationTask;

                DashboardAnalysis analysis = null;
                try { analysis = await analysisTask; }
                catch (Exception ex) { _logger.LogWarning(ex, "Dashboard analyst failed; board shown without analysis."); }
                if (analysis != null)
                {
                    DashboardAnalyst.Apply(analysis, hydratedComponents);
                    await DashboardTrace.EmitAsync(context, "Checked the data", DashboardAnalyst.ToTrace(analysis, hydratedComponents.Count));
                }

                var layout = hydratedComponents.Where(c => c.Title != "Error Generating View").ToList();
                await ReportSkippedAsync(suggestions, executedContexts, layout, context, repairedCount);

                var finalResponse = new DashboardResponse
                {
                    Title = boardTitle,
                    Filters = hydratedFilters.Where(f => f.AvailableValues.Count > 0 || f.IsDate).ToList(),
                    Layout = layout,
                    Analysis = analysis,
                    Goal = briefGoal,
                    Audience = briefAudience,
                    Prompt = userPrompt,
                };

                context.Message = boardTitle;
                return new OrchestrationResult { Output = finalResponse, ShouldTerminate = true, Success = true };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Dashboard Generation Failed");
                await context.ReportProgressAsync("We ran into a problem", "error", ex.Message);
                return new OrchestrationResult { Output = ex.Message, Success = false, ShouldTerminate = true };
            }
        }
        /// <summary>
        /// A KPI number alone says little ("77.9%: good or bad?"). For each headline KPI, one deterministic query
        /// computes the last 30 days against the previous 30, anchored to the dataset's latest date. Runs all
        /// comparisons in parallel; a KPI without a usable date column simply has none.
        /// </summary>
        private async Task AddKpiComparisonsAsync(List<ExecutedQueryContext> contexts, OrchestrationContext context)
        {
            var kpis = contexts.Where(c => string.Equals(c.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase)
                                           || (c.QueryResult?.Output?.Rows?.Data?.Count == 1)).ToList();
            var jobs = kpis.Select(c => (Ctx: c, Sql: KpiComparisonSql.Build(c, context))).Where(j => j.Sql != null).ToList();
            if (jobs.Count == 0) return;
            try
            {
                var payloads = jobs.Select((j, i) => new SqlGenerationPayload { SuggestionTitle = $"__kpi_compare_{i}", Sql = j.Sql, SqlTemplate = j.Sql }).ToList();
                var results = await _parallelExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "queries", payloads } }, context) as List<ExecutedQueryContext>
                              ?? new List<ExecutedQueryContext>();
                for (int i = 0; i < jobs.Count; i++)
                {
                    var r = results.FirstOrDefault(x => x.QueryResult?.Title == $"__kpi_compare_{i}");
                    jobs[i].Ctx.Comparison = KpiComparisonSql.Read(r, jobs[i].Ctx.QueryResult?.Title ?? jobs[i].Ctx.Metrics?.FirstOrDefault()?.Name);
                    if (r?.QueryResult?.Success == false)
                        _logger.LogInformation("KPI comparison skipped for {Title}: {Error}", jobs[i].Ctx.QueryResult?.Title, r.QueryResult.ErrorMessage);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "KPI comparisons failed; KPIs are shown without them.");
            }
        }

        private static readonly System.Text.RegularExpressions.Regex LatName =
            new(@"^(lat|latitude)$|(^|_)lat(itude)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        private static readonly System.Text.RegularExpressions.Regex LonName =
            new(@"^(lon|lng|long|longitude)$|(^|_)(lon|lng|longitude)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // "map" as a word, never inside heatmap/treemap/roadmap
        private static readonly System.Text.RegularExpressions.Regex MapWord =
            new(@"\bgeo|\bmaps?\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // a point map (coordinates added here); choropleths, path maps and seat maps are prepared by GeoWidgets
        private static bool IsMapWidget(DashboardSuggestion w) =>
            w.VisualPattern == Tools.Helpers.GeoWidgets.PointMap
            || (Tools.Helpers.GeoWidgets.Visual(w.VisualPattern) == null
                && (MapWord.IsMatch($"{w.VisualPattern} {w.AnalysisType}") || MapWord.IsMatch(w.Title ?? "")));

        private static (string Lat, string Lon) GeoColumns(ValuePulse.Backend.Models.Graph.Semantic.SemanticViewVertex v, OrchestrationContext context)
        {
            var names = new List<string>();
            names.AddRange((v.TableColumns ?? new()).Select(c => c.Name));
            names.AddRange((v.Dimensions ?? new()).Where(d => string.IsNullOrWhiteSpace(d.Expression) || d.Expression == d.Name).Select(d => d.Name));
            names.AddRange((v.Columns ?? new()).Select(c => c.Name));
            var meta = context.ScopedMetadata?.FirstOrDefault(t => string.Equals(t.TableVertex?.Key, v.TableId, StringComparison.OrdinalIgnoreCase));
            names.AddRange(meta?.ColumnsWithProfiles?.Where(c => c?.Column != null).Select(c => c.Column.Name) ?? Enumerable.Empty<string>());
            names = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return (names.FirstOrDefault(n => LatName.IsMatch(n)), names.FirstOrDefault(n => LonName.IsMatch(n)));
        }

        /// <summary>
        /// A map widget is only drawn from real coordinates. When the widget's own table has latitude/longitude,
        /// they are added; otherwise the related table that has them (e.g. Flight -> Airport on the departure
        /// airport code) is joined in through the schema's relationships. With no coordinates anywhere in scope, the
        /// widget becomes a ranked bar chart rather than a map of guessed points.
        /// </summary>
        private static readonly System.Text.RegularExpressions.Regex RegionField =
            new(@"(?i)(^|[_\s·|])(state|province|prefecture|country|nation|county|fips|zip|zip_code|postal_code|postcode|zcta)$");

        public static void EnforceMapCoordinates(List<DashboardSuggestion> suggestions, OrchestrationContext context)
        {
            var views = context.SemanticViews ?? new();
            // coordinates only mean something on a map: grouping a breakdown by them splits it into one row per location
            foreach (var w in suggestions.Where(x => x != null && !IsMapWidget(x) && x.Dimensions != null))
                w.Dimensions.RemoveAll(d => d != null && (LatName.IsMatch(d.SqlAlias ?? d.Id ?? "") || LonName.IsMatch(d.SqlAlias ?? d.Id ?? "")));
            foreach (var w in suggestions.Where(x => x != null && IsMapWidget(x)))
            {
                w.Dimensions ??= new List<DimensionInfo>();
                bool hasLat = w.Dimensions.Any(d => LatName.IsMatch(d?.SqlAlias ?? d?.Id ?? "")),
                     hasLon = w.Dimensions.Any(d => LonName.IsMatch(d?.SqlAlias ?? d?.Id ?? ""));
                if (hasLat && hasLon) continue;

                var location = w.Dimensions.FirstOrDefault(d => d != null && !LatName.IsMatch(d.Id ?? "") && !LonName.IsMatch(d.Id ?? ""));
                // a state / country / county / ZIP is placed at the region's centre by the map (geographic role):
                // borrowing a looked-up place's coordinates would draw one point per airport, not per state
                if (location != null && RegionField.IsMatch($"{location.SqlAlias} {location.Id} {location.Name}"))
                {
                    w.VisualPattern = "Geospatial";
                    continue;
                }
                var baseTable = location?.SourceTableId ?? w.Metrics?.FirstOrDefault()?.SourceTableId;

                // first choice: the coordinates through a metric view's lookup, with the join declared (not hinted)
                if (Tools.Helpers.MetricViews.MapCoordinates(context, location, w.Metrics?.FirstOrDefault()?.SourceTableId) is { } coords)
                {
                    w.Dimensions.RemoveAll(d => d != null && (LatName.IsMatch(d.SqlAlias ?? d.Id ?? "") || LonName.IsMatch(d.SqlAlias ?? d.Id ?? "")));
                    w.Dimensions.AddRange(coords);
                    w.VisualPattern = "Geospatial";
                    continue;
                }
                var baseView = views.FirstOrDefault(v => string.Equals(v.TableId, baseTable, StringComparison.OrdinalIgnoreCase));
                var locCol = (location?.Expression ?? location?.Id ?? "").Split('.').Last().Trim('`', '"');

                string geoTable = null, lat = null, lon = null, via = null;
                if (baseView != null)
                {
                    var own = GeoColumns(baseView, context);
                    if (own.Lat != null && own.Lon != null) { geoTable = baseView.TableId; (lat, lon) = own; }
                }
                if (geoTable == null && baseView != null)
                {
                    foreach (var v in views.Where(v => v.TableId != baseView.TableId))
                    {
                        var g = GeoColumns(v, context);
                        if (g.Lat == null || g.Lon == null) continue;
                        // a relationship in either direction, preferring the one on the widget's location column
                        var rels = (baseView.Relationships ?? new()).Where(r => string.Equals(r.TargetTableId, v.TableId, StringComparison.OrdinalIgnoreCase)).Select(r => r.JoinExpression)
                            .Concat((v.Relationships ?? new()).Where(r => string.Equals(r.TargetTableId, baseView.TableId, StringComparison.OrdinalIgnoreCase)).Select(r => r.JoinExpression))
                            .Where(j => !string.IsNullOrWhiteSpace(j)).ToList();
                        var join = rels.FirstOrDefault(j => locCol.Length > 0 && j.Contains(locCol, StringComparison.OrdinalIgnoreCase)) ?? rels.FirstOrDefault();
                        if (join == null) continue;
                        geoTable = v.TableId; (lat, lon) = g; via = join;
                        break;
                    }
                }

                if (geoTable == null)
                {
                    // nothing to place points with: rank the same measure by the location instead
                    w.VisualPattern = "Ranking";
                    w.Title = System.Text.RegularExpressions.Regex.Replace(w.Title ?? "", @"\s*\(map\)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                    continue;
                }
                if (!hasLat) w.Dimensions.Add(new DimensionInfo { Id = lat, Name = "Latitude", SqlAlias = "latitude", Expression = lat, Type = "geo", SourceTableId = geoTable });
                if (!hasLon) w.Dimensions.Add(new DimensionInfo { Id = lon, Name = "Longitude", SqlAlias = "longitude", Expression = lon, Type = "geo", SourceTableId = geoTable });
                w.VisualPattern = "Geospatial";
                if (via != null)
                    w.Description = $"{w.Description} [sql-hint] Coordinates come from the related table joined as: {via}. Aggregate per location and return latitude and longitude for each.".Trim();
            }
        }

        /// <summary>Adds latitude/longitude as plain dimensions on views whose tables have them (idempotent).</summary>
        internal static void ExposeCoordinates(OrchestrationContext context)
        {
            foreach (var v in context.SemanticViews ?? new())
            {
                var (lat, lon) = GeoColumns(v, context);
                if (lat == null || lon == null) continue;
                v.Dimensions ??= new();
                foreach (var (col, label) in new[] { (lat, "Latitude"), (lon, "Longitude") })
                    if (!v.Dimensions.Any(d => string.Equals(d.Name, col, StringComparison.OrdinalIgnoreCase)))
                        v.Dimensions.Add(new ValuePulse.Backend.Models.Graph.Semantic.Dimension
                        {
                            Name = col,
                            Label = label,
                            Expression = col,
                            DataType = "double",
                            Description = $"{label} of the location (for maps)",
                            IsValid = true,
                        });
            }
        }

        private static readonly System.Text.RegularExpressions.Regex MapRequest =
            new(@"\b(map|maps|geo|geographic|geospatial|on a map)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// The user asked for a map but the plan has none: add one built from the plan's own location breakdown
        /// (the first ranking by a location such as airport or city), so the request is honoured. Coordinates are
        /// attached by <see cref="EnforceMapCoordinates"/>.
        /// </summary>
        internal static void EnsureRequestedMap(List<DashboardSuggestion> suggestions, OrchestrationContext context)
        {
            if (!MapRequest.IsMatch(context.Message ?? "")
                || suggestions.Any(w => w != null && (IsMapWidget(w) || Tools.Helpers.GeoWidgets.Visual(w.VisualPattern) != null))) return;
            var views = context.SemanticViews ?? new();
            bool Locatable(DimensionInfo d)
            {
                if (d == null || LatName.IsMatch(d.Id ?? "") || LonName.IsMatch(d.Id ?? "")) return false;
                if (!System.Text.RegularExpressions.Regex.IsMatch($"{d.Id} {d.Name}", "airport|city|station|site|store|location|branch|country|state|region|port|facility|warehouse|hub", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    return false;
                return views.Any(v => string.Equals(v.TableId, d.SourceTableId, StringComparison.OrdinalIgnoreCase));
            }
            // prefer the most specific location (airport/site over country)
            var source = suggestions.Where(w => w != null && w.Metrics?.Any() == true && w.Dimensions?.Any(Locatable) == true)
                .OrderBy(w => System.Text.RegularExpressions.Regex.IsMatch(string.Join(" ", w.Dimensions.Select(d => d?.Id)), "country|state|region", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? 1 : 0)
                .ThenBy(w => string.Equals(w.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .FirstOrDefault();
            if (source == null) return;
            var location = source.Dimensions.First(Locatable);
            var metric = source.Metrics.First();
            var map = new DashboardSuggestion
            {
                Title = $"{metric.Name} by {location.Name} (Map)",
                Description = $"Each {location.Name?.ToLowerInvariant()} plotted at its location, sized by {metric.Name}.",
                LayoutRole = "Driver",
                VisualPattern = "Geospatial",
                AnalysisType = source.AnalysisType,
                Metrics = new List<MetricInfo> { metric },
                Dimensions = new List<DimensionInfo> { location },
                GlobalFilterCandidates = source.GlobalFilterCandidates ?? new List<GlobalFilterDefinition>(),
            };
            var heroes = suggestions.Count(w => string.Equals(w?.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase));
            suggestions.Insert(Math.Min(heroes, suggestions.Count), map);
        }

        internal static void DropDuplicateHeroes(List<DashboardSuggestion> suggestions)
        {
            static string Norm(string e)
            {
                var x = System.Text.RegularExpressions.Regex.Replace((e ?? "").ToLowerInvariant().Replace("`", "").Replace("\"", ""), @"\s+", "");
                return System.Text.RegularExpressions.Regex.Replace(x, @"coalesce\(([^(),]+),0\)", "$1");
            }
            var seen = new HashSet<string>();
            suggestions.RemoveAll(w =>
            {
                if (w == null || !string.Equals(w.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase) || w.Metrics?.Count != 1) return false;
                var key = Norm(w.Metrics[0].Expression) + "|" + w.Metrics[0].SourceTableId;
                return key.Length > 1 && !seen.Add(key);
            });
        }

        private static readonly System.Text.RegularExpressions.Regex DailyWords =
            new(@"\b(day|days|daily|today|yesterday|hour|hourly|week|weekly)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// Planners keep choosing one point per day for trends, which over months of data is noise to a business
        /// reader. For trend widgets, a day-level date dimension is swapped for the dataset's month dimension
        /// (or DATE_TRUNC('MONTH', date) where the dialect supports it), and "by Day"/"Daily" titles follow.
        /// Skipped when the request itself talks about days or weeks.
        /// </summary>
        internal static void EnforceMonthlyTrends(List<DashboardSuggestion> suggestions, OrchestrationContext context)
        {
            if (DailyWords.IsMatch(context.Message ?? "")) return;
            var dialect = (context.Connection?.PlatformName ?? "databricks").ToLowerInvariant();
            bool canTrunc = dialect.Contains("databricks") || dialect.Contains("postgres") || dialect.Contains("snowflake") || dialect.Contains("redshift");

            foreach (var w in suggestions.Where(x => x != null))
            {
                var isTrend = string.Equals(w.LayoutRole, "Trend", StringComparison.OrdinalIgnoreCase)
                              || (w.VisualPattern ?? "").Contains("Trend", StringComparison.OrdinalIgnoreCase);
                if (!isTrend || w.Dimensions == null) continue;

                for (int i = 0; i < w.Dimensions.Count; i++)
                {
                    var d = w.Dimensions[i];
                    if (d == null || !IsDayLevel(d)) continue;
                    var view = context.SemanticViews?.FirstOrDefault(v => string.Equals(v.TableId, d.SourceTableId, StringComparison.OrdinalIgnoreCase));
                    var month = view?.Dimensions?.FirstOrDefault(x =>
                        System.Text.RegularExpressions.Regex.IsMatch(x.Name ?? "", "month", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                        && !System.Text.RegularExpressions.Regex.IsMatch(x.Name ?? "", "name|of_year|number", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                    if (month != null)
                    {
                        w.Dimensions[i] = new DimensionInfo
                        {
                            Id = month.Name,
                            Name = string.IsNullOrWhiteSpace(month.Label) ? Humanize(month.Name) : month.Label,
                            SqlAlias = month.Name,
                            Expression = string.IsNullOrWhiteSpace(month.Expression) ? month.Name : month.Expression,
                            Type = "date",
                            SourceTableId = d.SourceTableId,
                        };
                    }
                    else if (canTrunc && !string.IsNullOrWhiteSpace(d.Expression ?? d.Id))
                    {
                        var column = string.IsNullOrWhiteSpace(d.Expression) ? d.Id : d.Expression;
                        var baseName = System.Text.RegularExpressions.Regex.Replace((d.Id ?? "date").Split('.').Last(), "[^A-Za-z0-9_]", "");
                        w.Dimensions[i] = new DimensionInfo
                        {
                            Id = baseName + "_month",
                            Name = "Month",
                            SqlAlias = baseName + "_month",
                            Expression = $"DATE_TRUNC('MONTH', {column})",
                            Type = "date",
                            SourceTableId = d.SourceTableId,
                        };
                    }
                    else continue;

                    w.Title = System.Text.RegularExpressions.Regex.Replace(w.Title ?? "", @"\bby Day\b", "by Month", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    w.Title = System.Text.RegularExpressions.Regex.Replace(w.Title, @"\bDaily\b", "Monthly", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                }
            }
        }

        private static bool IsDayLevel(DimensionInfo d)
        {
            // judge the column, not the label: a planner may title a daily `flight_date` "Month"
            var column = (string.IsNullOrWhiteSpace(d.Expression) ? d.Id : d.Expression)?.Trim().Trim('`', '"').ToLowerInvariant() ?? "";
            if (System.Text.RegularExpressions.Regex.IsMatch(column, @"^[a-z0-9_.`""]+$"))
            {
                var bare = column.Split('.').Last().Trim('`', '"');
                if (System.Text.RegularExpressions.Regex.IsMatch(bare, "month|week|quarter|year")) return false;
                if (System.Text.RegularExpressions.Regex.IsMatch(bare, @"(^|_)(date|day)($|_)")) return true;
            }
            var text = $"{d.Id} {d.Name} {d.SqlAlias}".ToLowerInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(text, "month|week|quarter|year")) return false;
            var expr = (d.Expression ?? "").ToLowerInvariant();
            if (expr.Contains("date_trunc") || expr.Contains("trunc(")) return false;
            return text.Contains("date") || text.Contains("day") || string.Equals(d.Type, "date", StringComparison.OrdinalIgnoreCase) && !text.Contains("time");
        }

        /// <summary>
        /// Widgets whose SQL failed on the database, or for which the model returned no SQL, get one repair attempt
        /// (a single LLM call for all of them, with the database error). Repaired SQL is run again; whatever still
        /// fails is reported by <see cref="ReportSkippedAsync"/>.
        /// </summary>
        private async Task<List<ExecutedQueryContext>> RepairFailedWidgetsAsync(
            List<DashboardSuggestion> suggestions,
            List<SqlGenerationPayload> payloads,
            List<ExecutedQueryContext> executed,
            OrchestrationContext context)
        {
            var byTitle = suggestions.Where(s => !string.IsNullOrEmpty(s?.Title))
                .GroupBy(s => s.Title).ToDictionary(g => g.Key, g => g.First());
            var produced = payloads.Select(p => p.SuggestionTitle).ToHashSet();

            var failures = new List<(DashboardSuggestion, string, string)>();
            foreach (var e in executed.Where(e => !e.QueryResult.Success))
                if (byTitle.TryGetValue(e.QueryResult.Title ?? "", out var sug))
                    failures.Add((sug, e.SqlTemplate ?? e.QueryResult.ExecutedSql, e.QueryResult.ErrorMessage));
            foreach (var sug in byTitle.Values.Where(s => !produced.Contains(s.Title)))
                failures.Add((sug, null, null));

            if (failures.Count == 0) return executed;

            await context.ReportProgressAsync($"Fixing {failures.Count} view{(failures.Count == 1 ? "" : "s")} that didn't load...", "working", null);
            var repaired = await _sqlGenerationTool.RepairAsync(failures, context);
            if (repaired.Count == 0) return executed;

            var rerun = await _parallelExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "queries", repaired } }, context) as List<ExecutedQueryContext>
                        ?? new List<ExecutedQueryContext>();
            var fixedTitles = rerun.Where(r => r.QueryResult.Success).Select(r => r.QueryResult.Title).ToHashSet();
            _logger.LogInformation("Dashboard repair: {Fixed} of {Failed} widgets fixed.", fixedTitles.Count, failures.Count);

            // Successful reruns replace the failed attempt; a failed rerun keeps its newer error.
            var result = executed.Where(e => e.QueryResult.Success || !rerun.Any(r => r.QueryResult.Title == e.QueryResult.Title)).ToList();
            result.AddRange(rerun);
            return result;
        }

        /// <summary>
        /// Tells the user what was built: every planned view that is missing from the board, with the reason, and
        /// how many were repaired. Sent as the "results" trace stage (and as a plain step for older clients).
        /// </summary>
        private static async Task ReportSkippedAsync(
            List<DashboardSuggestion> suggestions,
            List<ExecutedQueryContext> executed,
            List<ChartComponent> layout,
            OrchestrationContext context,
            int repaired = 0)
        {
            var built = layout.Select(c => c.Title).ToHashSet();
            var planned = suggestions.Where(s => s != null && !string.IsNullOrEmpty(s.Title)).GroupBy(s => s.Title).Select(g => g.First()).ToList();
            var skipped = new List<TraceSkipped>();
            foreach (var s in planned.Where(s => !built.Contains(s.Title)))
            {
                var run = executed.LastOrDefault(e => e.QueryResult.Title == s.Title);
                var why = run == null
                    ? "no query could be written for it"
                    : !run.QueryResult.Success
                        ? "its query failed: " + Shorten(run.QueryResult.ErrorMessage, 160)
                        : "its data couldn't be shown as a chart";
                skipped.Add(new TraceSkipped { Title = s.Title, Reason = why });
            }
            var builtCount = planned.Count - skipped.Count;
            await DashboardTrace.EmitAsync(context, "Built your dashboard", new TraceResults
            {
                Stage = "results",
                Summary = skipped.Count == 0
                    ? $"All {builtCount} views loaded with live data" + (repaired > 0 ? $" ({repaired} fixed automatically)" : "")
                    : $"{builtCount} of {planned.Count} views loaded; {skipped.Count} couldn't be built",
                Built = builtCount,
                Planned = planned.Count,
                Fixed = repaired,
                Skipped = skipped,
            });
            if (skipped.Count > 0)
                await context.ReportProgressAsync(
                    $"{skipped.Count} of {planned.Count} planned views couldn't be built", "info",
                    skipped.Select(x => $"{x.Title}: {x.Reason}").ToList());
        }

        /// <summary>The request as the business reader would say it, with ids turned into business names.</summary>
        private static TraceRequest BuildRequestTrace(RefinedAnalyticBrief brief, OrchestrationContext context)
        {
            string MeasureName(string id)
            {
                if (string.IsNullOrWhiteSpace(id)) return null;
                var m = context.SemanticViews?.SelectMany(v => v.Measures ?? new List<ValuePulse.Backend.Models.Graph.Semantic.Measure>())
                    .FirstOrDefault(x => string.Equals(x.Name, id, StringComparison.OrdinalIgnoreCase));
                return m?.Label ?? Humanize(id);
            }
            string DimensionName(string id)
            {
                var d = context.SemanticViews?.SelectMany(v => (v.Dimensions ?? new List<ValuePulse.Backend.Models.Graph.Semantic.Dimension>()).Concat(v.TableColumns ?? new List<ValuePulse.Backend.Models.Graph.Semantic.Dimension>()))
                    .FirstOrDefault(x => string.Equals(x.Name, id, StringComparison.OrdinalIgnoreCase));
                return string.IsNullOrWhiteSpace(d?.Label) || d.Label == d.Name ? Humanize(id) : d.Label;
            }
            var period = string.IsNullOrWhiteSpace(brief.TimeHorizon) ? null : brief.TimeHorizon;
            var metric = MeasureName(brief.PrimaryMetric);
            return new TraceRequest
            {
                Stage = "request",
                Summary = brief.Goal ?? brief.Title,
                Goal = brief.Goal ?? brief.Title,
                Audience = brief.Audience,
                Metric = metric,
                Breakdowns = (brief.Dimensions ?? new List<string>()).Where(d => !string.IsNullOrWhiteSpace(d)).Select(DimensionName).Distinct().ToList(),
                Period = period ?? "All available data",
                PeriodAssumed = period == null,
                Filters = brief.Filters ?? new List<string>(),
                Assumptions = brief.Assumptions ?? new List<string>(),
            };
        }

        /// <summary>"departure_airport" -> "Departure airport".</summary>
        internal static string Humanize(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return id;
            var t = System.Text.RegularExpressions.Regex.Replace(id.Replace('_', ' '), "([a-z])([A-Z])", "$1 $2").Trim();
            return t.Length == 0 ? id : char.ToUpperInvariant(t[0]) + t[1..].ToLowerInvariant();
        }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return "unknown error";
            var t = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return t.Length <= max ? t : t[..(max - 1)] + "…";
        }

        // -------------------------------------------------------------------------
        // DEBUGGING HELPERS
        // -------------------------------------------------------------------------

        private void LogQueryContexts(string stageName, List<ExecutedQueryContext> contexts)
        {
            Console.WriteLine($"\n========== {stageName} ==========");
            if (contexts == null)
            {
                Console.WriteLine("Context List is NULL.");
                return;
            }

            foreach (var ctx in contexts)
            {
                var q = ctx.QueryResult;
                Console.WriteLine($"--- [{q.Title}] ---");
                Console.WriteLine($"   Pattern Intent: {ctx.VisualPattern}");

                if (ctx.Directive != null)
                {
                    Console.WriteLine($"   [AI] Chart Directive: {ctx.Directive.ChartType}");
                }
                else
                {
                    Console.WriteLine($"   [Legacy] Rec. Chart:  {q.RecommendedChartType}");
                }

                Console.WriteLine($"   Layout Role:    {ctx.LayoutRole}");
                Console.WriteLine($"   Success:        {q.Success}");

                if (q.Output?.Rows?.Data != null)
                {
                    Console.WriteLine($"   Total Rows:     {q.Output.Rows.Data.Count}");
                }
                Console.WriteLine("");
            }
            Console.WriteLine("=========================================\n");
        }

        /// <summary>
        /// Compact lines for the suggestion prompt: identifiers, type, layout role, semantic table,
        /// dimensions, measures/KPIs, optional chart hint, truncated note/insight.
        /// </summary>
        private static string BuildExistingWidgetsSummary(BoardFull board)
        {
            if (board?.Widgets == null || !board.Widgets.Any())
                return null;

            const int maxNoteChars = 140;
            var lines = new List<string>();
            foreach (var w in board.Widgets)
            {
                var measures = CollectMeasureLabels(w).Distinct().ToList();
                var mPart = measures.Count > 0 ? string.Join(", ", measures) : "(no measure names)";

                var dims = CollectDimensionLabels(w).Distinct().ToList();
                var dPart = dims.Count > 0 ? string.Join(", ", dims.Take(12)) : "(no dimension names)";
                if (dims.Count > 12)
                    dPart += ", …";

                var parts = new List<string>
                {
                    $"id={w.Id ?? "?"}",
                    $"title: {w.Name ?? "(untitled)"}",
                    $"type: {w.Type ?? "?"}",
                    $"layoutRole: {w.LayoutRole ?? "-"}",
                };

                if (!string.IsNullOrEmpty(w.Config?.ChartType))
                    parts.Add($"chartType: {w.Config.ChartType}");
                if (!string.IsNullOrEmpty(w.Semantic))
                    parts.Add($"semanticTableId: {w.Semantic}");
                parts.Add($"dimensions: {dPart}");
                parts.Add($"measures: {mPart}");

                var note = TruncateForPrompt(
                    !string.IsNullOrWhiteSpace(w.Description) ? w.Description : w.Insight,
                    maxNoteChars);
                if (!string.IsNullOrEmpty(note))
                    parts.Add($"note: {note}");

                lines.Add("- " + string.Join(" | ", parts));
            }

            return string.Join("\n", lines);
        }

        private static string TruncateForPrompt(string text, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(text) || maxLen < 4)
                return null;
            var t = text.Trim().Replace('\r', ' ').Replace('\n', ' ');
            if (t.Length <= maxLen)
                return t;
            return t.Substring(0, maxLen - 1) + "…";
        }

        private static IEnumerable<string> CollectDimensionLabels(WidgetCommon w)
        {
            if (w?.Dimensions == null)
                yield break;
            foreach (var d in w.Dimensions)
            {
                if (!string.IsNullOrEmpty(d?.Name))
                    yield return d.Name;
            }
        }

        private static IEnumerable<string> CollectMeasureLabels(WidgetCommon w)
        {
            if (w?.Measures != null)
            {
                foreach (var m in w.Measures)
                {
                    if (!string.IsNullOrEmpty(m?.Name))
                        yield return m.Name;
                }
            }

            if (w?.Metrics == null)
                yield break;

            foreach (var list in new[] { w.Metrics.Single, w.Metrics.X, w.Metrics.Y })
            {
                if (list == null) continue;
                foreach (var sv in list)
                {
                    if (!string.IsNullOrEmpty(sv?.Name))
                        yield return sv.Name;
                }
            }
        }

        private void LogVizComponents(string stageName, object componentsObj)
        {
            Console.WriteLine($"\n========== {stageName} ==========");
            if (componentsObj is not List<ChartComponent> list)
            {
                Console.WriteLine($"Output is null or not a List<ChartComponent>. Type is: {componentsObj?.GetType().Name}");
                return;
            }

            foreach (var comp in list)
            {
                Console.WriteLine($"--- Component: {comp.Title} ---");
                Console.WriteLine($"   Final Type:     {comp.Type}");
                Console.WriteLine($"   Size:           {comp.Size}");
                Console.WriteLine($"   Option:         {(comp.Option == null ? "NULL" : "Present")}");
                Console.WriteLine($"   Series Count:   {comp.Series?.Count ?? 0}");
                Console.WriteLine("");
            }
            Console.WriteLine("=========================================\n");
        }
    }

    /// <summary>
    /// The final DTO sent to the UI, combining the dashboard layout and available filters.
    /// </summary>
    public class DashboardResponse
    {
        public string Title { get; set; }
        public List<HydratedFilter> Filters { get; set; }
        public object Layout { get; set; } // This will be the List<ChartComponent>
        public DashboardAnalysis Analysis { get; set; }
        /// <summary>The brief's goal and audience, and the user's own words, for the page headers.</summary>
        public string? Goal { get; set; }
        public string? Audience { get; set; }
        public string? Prompt { get; set; }
    }
}