using Microsoft.Extensions.Logging;
using System;
using ValuePulse.Backend.API.Hubs.Dashboard;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.Graph;
using SemanticViewVertex = ValuePulse.Backend.Models.Graph.Semantic.SemanticViewVertex;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.Services
{
    public class BoardFilteringService
    {
        private readonly ArangoGraphService _graphService;
        private readonly ParallelSqlExecutionTool _sqlTool;
        private readonly VisualizationTool _vizTool;
        private readonly ViewHydrationTool _viewHydrationTool; // Added
        private readonly ISessionManager _sessionManager;
        private readonly ILogger<BoardFilteringService> _logger;

        public BoardFilteringService(
            ArangoGraphService graphService,
            ParallelSqlExecutionTool sqlTool,
            VisualizationTool vizTool,
            ViewHydrationTool viewHydrationTool, // Added
            ISessionManager sessionManager,
            ILogger<BoardFilteringService> logger)
        {
            _graphService = graphService;
            _sqlTool = sqlTool;
            _vizTool = vizTool;
            _viewHydrationTool = viewHydrationTool; // Added
            _sessionManager = sessionManager;
            _logger = logger;
        }

        /// <summary>
        /// Applies filters to query templates, executes them, updates the widgets, and returns the FULL board.
        /// </summary>
        /// <summary>One widget's SQL as the filter path would run it (the board's filters and page scope applied, saved-query CTEs
        /// added), with the connection it runs on: the browser streams it as Arrow into DuckDB-WASM instead of the whole board
        /// coming back as JSON.</summary>
        public async Task<(BoardVertex Board, string Sql, ValuePulse.Backend.Models.DB.ConnectionDB Connection)?> PrepareWidgetQueryAsync(string boardId, string widgetId, Dictionary<string, List<string>>? activeFilters)
        {
            string dbId = boardId.Contains("/") ? boardId : $"Board/{boardId}";
            var board = await _graphService.GetBoardByIdAsync(dbId);
            if (board == null) return null;
            var w = board.Widgets?.FirstOrDefault(x => x.Id == widgetId);
            if (w == null || (string.IsNullOrWhiteSpace(w.Query) && string.IsNullOrWhiteSpace(w.QueryTemplate))) return (board, "", null!);
            var context = await RehydrateContextForBoard(board);
            if (context?.Connection == null) return (board, "", null!);
            var raw = !string.IsNullOrWhiteSpace(w.QueryTemplate) ? w.QueryTemplate : w.Query;
            raw = DashboardSqlGenerationTool.WithVirtualCtes(raw, context);
            var sql = TokenReplacementHelper.HydrateTokens(raw, DashboardPages.ScopeFilters(board, w, activeFilters ?? new(), DashboardPages.FilterPages(board)));
            return (board, sql, context.Connection);
        }

        /// <summary>A saved widget opened for drill-down, records and export: its own SQL as the board runs it (filters applied), the
        /// connection it runs on, and the columns of the tables it reads (the only columns a level may be).</summary>
        public sealed record WidgetDrillTarget(BoardVertex Board, string WidgetId, string WidgetName, string WidgetType, string Sql, OrchestrationContext Context,
            string Dialect, List<(string Table, string Column, string Type, string? Label, bool Dimension)> SourceColumns);

        public async Task<WidgetDrillTarget?> OpenWidgetForDrillAsync(string boardId, string widgetId, Dictionary<string, List<string>>? activeFilters)
        {
            var prepared = await PrepareWidgetQueryAsync(boardId, widgetId, activeFilters);
            if (prepared == null) return null;
            var (board, sql, connection) = prepared.Value;
            var w = board.Widgets?.FirstOrDefault(x => x.Id == widgetId);
            if (w == null || connection == null || string.IsNullOrWhiteSpace(sql)) return null;
            var context = await RehydrateContextForBoard(board);
            if (context?.Connection == null) return null;
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks") ?? "databricks";
            var columns = new List<(string, string, string, string?, bool)>();
            foreach (var table in context.ScopedMetadata ?? new())
            {
                var name = table.TableVertex?.Name;
                if (string.IsNullOrWhiteSpace(name) || !Regex.IsMatch(sql, @"(?<![A-Za-z0-9_])" + Regex.Escape(name) + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase)) continue;
                var views = (context.AllSemanticViews ?? context.SemanticViews ?? new())
                    .Where(v => v.TableId == table.TableVertex!.Id || v.TableId == table.TableVertex.Key || "Table/" + table.TableVertex.Key == v.TableId).ToList();
                var dimensionNames = views.SelectMany(v => v.Dimensions ?? new()).Where(d => string.IsNullOrWhiteSpace(d.Expression) || d.Expression.Trim().Trim('`', '"').Equals(d.Name, StringComparison.OrdinalIgnoreCase))
                    .Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var c in CatalogColumns(table, views))
                    columns.Add((name, c.Name, c.Type, c.Label, dimensionNames.Contains(c.Name)));
            }
            return new WidgetDrillTarget(board, widgetId, w.Name ?? "", w.Type ?? "", sql, context, dialect, columns);
        }

        /// <summary>Runs queries on the widget's connection the way the board does (same executor, same timeouts).</summary>
        public async Task<List<ExecutedQueryContext>> RunQueriesAsync(OrchestrationContext context, IEnumerable<(string Title, string Sql)> queries)
        {
            var payloads = queries.Select(q => new SqlGenerationPayload { SuggestionTitle = q.Title, Sql = q.Sql, VisualPattern = "Refresh" }).ToList();
            return await _sqlTool.ExecuteAsync(new Dictionary<string, object> { { "queries", payloads } }, context) as List<ExecutedQueryContext> ?? new();
        }

        /// <param name="onlyWidget">re-run just this widget (a map refreshed beside widgets that stream as Arrow)</param>
        public async Task<BoardVertex> ApplyFiltersAndGetBoardAsync(string boardId, Dictionary<string, List<string>> activeFilters, string? onlyWidget = null)
        {
            string dbId = boardId.Contains("/") ? boardId : $"Board/{boardId}";

            // 1. Fetch Board
            var board = await _graphService.GetBoardByIdAsync(dbId);
            if (board == null) throw new KeyNotFoundException($"Board {boardId} not found.");

            // 2. Rehydrate Context (Datasets/Semantics)
            var context = await RehydrateContextForBoard(board);
            if (context == null)
            {
                _logger.LogWarning("Could not rehydrate context for board {BoardId}. Returning original board.", LogSafe.Clean(boardId));
                return board;
            }

            // 3. Identify & Hydrate Widgets
            var widgetsToProcess = board.Widgets?
                .Where(w => !string.IsNullOrWhiteSpace(w.Query) || !string.IsNullOrWhiteSpace(w.QueryTemplate))
                .Where(w => onlyWidget == null || w.Id == onlyWidget)
                .ToList();

            if (widgetsToProcess == null || !widgetsToProcess.Any())
            {
                return board;
            }

            try
            {
                // A. Prepare Payloads with Token Replacement
                var sqlPayloads = new List<SqlGenerationPayload>();
                // a page filter only filters its own page's widgets
                var filterPages = DashboardPages.FilterPages(board);
                foreach (var w in widgetsToProcess)
                {
                    string rawTemplate = !string.IsNullOrWhiteSpace(w.QueryTemplate) ? w.QueryTemplate : w.Query;
                    // widgets over a saved query: older boards stored the template without the query's WITH clause
                    rawTemplate = DashboardSqlGenerationTool.WithVirtualCtes(rawTemplate, context);
                    string executableSql = TokenReplacementHelper.HydrateTokens(rawTemplate, DashboardPages.ScopeFilters(board, w, activeFilters, filterPages));
                    w.Query = executableSql;

                    sqlPayloads.Add(new SqlGenerationPayload
                    {
                        SuggestionTitle = w.Name,
                        Sql = executableSql,
                        LayoutRole = w.LayoutRole,
                        Description = w.Description,
                        VisualPattern = "Refresh",
                        Metrics = w.Measures?.Select(m => new MetricInfo { Id = m.Id, Name = m.Name }).ToList(),
                        Dimensions = w.Dimensions?.Select(d => new DimensionInfo { Id = d.Id, Name = d.Name }).ToList()
                    });
                }

                // B. SQL Execution (Batch)
                var queryResults = await _sqlTool.ExecuteAsync(
                    new Dictionary<string, object> { { "queries", sqlPayloads } },
                    context
                ) as List<ExecutedQueryContext>;

                // C. Post-Process & Context Enrichment
                foreach (var execCtx in queryResults)
                {
                    var widget = widgetsToProcess.FirstOrDefault(w => w.Name == execCtx.QueryResult.Title);
                    if (widget != null)
                    {
                        execCtx.Metrics = widget.Measures?.Select(m => new MetricInfo { Id = m.Id, Name = m.Name, SqlAlias = m.Name }).ToList() ?? new List<MetricInfo>();
                        execCtx.Dimensions = widget.Dimensions?.Select(d => new DimensionInfo { Id = d.Id, Name = d.Name, SqlAlias = d.Name }).ToList() ?? new List<DimensionInfo>();

                        if (widget.Config != null)
                        {
                            execCtx.Directive = MapConfigToDirective(widget.Config);
                            execCtx.QueryResult.RecommendedChartType = widget.Config.ChartType;
                        }
                        else
                        {
                            execCtx.Directive = MapWidgetToDirective_Heuristic(widget, execCtx);
                            execCtx.QueryResult.RecommendedChartType = widget.Type;
                        }
                    }
                }

                // D. Visualization (Generate ECharts Options)
                var vizComponents = await _vizTool.ExecuteAsync(
                    new Dictionary<string, object> { { "query_contexts", queryResults } },
                    context
                ) as List<ChartComponent>;

                // D.5 HYDRATION STEP: Generate strict views (TableView, ChartView, etc.)
                // This maps the raw SQL results into the specific View objects your UI expects
                var hydratedComponents = await _viewHydrationTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "query_contexts", queryResults },
                    //{ "chart_components", vizComponents }
                }, context) as List<ChartComponent>;

                var vizComponentsList = vizComponents as List<ChartComponent> ?? new List<ChartComponent>();

                for (int i = 0; i < hydratedComponents.Count; i++)
                {
                    // maps keep the hydrated component: ViewBuilderHelper builds the map view the widget draws (layer, regions,
                    // points, flows); the visualization tool's map is an older {columns, rows} shape the map shows as "no locations"
                    if (i < vizComponentsList.Count && string.Equals(vizComponentsList[i].Type, "kpi", StringComparison.OrdinalIgnoreCase))
                    {
                        // Replace the entire hydrated component with the one from the visualization tool for maps
                        hydratedComponents[i] = vizComponentsList[i];
                    }
                }

                // E. Update Board Object (Using the hydrated components)
                if (hydratedComponents != null && hydratedComponents.Any())
                {
                    UpdateBoardWidgetsWithLiveData(board, hydratedComponents, queryResults,
                        activeFilters.Count(kv => kv.Value?.Any(v => !string.IsNullOrWhiteSpace(v)) == true));
                }

                // F. Update Metadata (Semantics)
                board.Semantics = GetEnrichedDatasets(context);

                return board;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error applying filters to board {BoardId}", LogSafe.Clean(boardId));
                throw;
            }
        }
        /// <summary>The catalog's column list (moved out unchanged so it can be tested): the metadata's columns, else the semantic view's copy of them.</summary>
        public static List<(string Name, string Type, string? Label, string? Description)> CatalogColumns(TableEmbeddingDto table, List<SemanticViewVertex> views) =>
            (table.ColumnVertices is { Count: > 0 } cv
                    ? cv.Select(c => (Name: c.Name, Type: c.DataType ?? "", Label: (string?)null, Description: (string?)c.Description))
                    : views.SelectMany(v => (v.TableColumns ?? new()).Select(c => (Name: c.Name, Type: c.DataType ?? "", Label: (string?)c.Label, Description: (string?)c.Description)))
                        .Concat(views.SelectMany(v => (v.Columns ?? new()).Select(c => (Name: c.Name, Type: c.DataType ?? "", Label: (string?)null, Description: (string?)c.Description))))
                        // a breakdown that is a plain column (status = status) is that column
                        .Concat(views.SelectMany(v => (v.Dimensions ?? new()).Where(d => string.IsNullOrWhiteSpace(d.Expression) || d.Expression.Trim().Trim('`', '"').Equals(d.Name, StringComparison.OrdinalIgnoreCase))
                            .Select(d => (Name: d.Name, Type: d.DataType ?? "", Label: (string?)d.Label, Description: (string?)d.Description)))))
                .Where(c => !string.IsNullOrWhiteSpace(c.Name)).DistinctBy(c => c.Name.ToLowerInvariant()).ToList();

        /// <summary>
        /// The fields a calculated field can use on this dataset, for the formula assistant: each column with its type and
        /// description, the semantic-layer breakdowns, and the most common values of the text columns the request is about
        /// (one small query each, in parallel), so "cancelled flights" becomes [status] = 'Cancelled' with the real value.
        /// </summary>
        public async Task<(List<(string Name, string Type, string? Label, string? Description, List<string> Values)> Fields, string Dataset)?> CalcCatalogAsync(string boardId, string semantic, string ask)
        {
            var board = await _graphService.GetBoardByIdAsync(boardId.Contains('/') ? boardId : $"Board/{boardId}");
            if (board == null) return null;
            var context = await RehydrateContextForBoard(board);
            if (context?.Connection == null) return null;
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks") ?? "databricks";
            var tableId = semantic?.StartsWith(MetricView.Prefix) == true ? semantic[MetricView.Prefix.Length..] : semantic;
            var table = context.ScopedMetadata?.FirstOrDefault(t => t.TableVertex != null && (t.TableVertex.Id == tableId || t.TableVertex.Key == tableId || "Table/" + t.TableVertex.Key == tableId));
            if (table?.TableVertex == null) return null;
            var views = (context.AllSemanticViews ?? context.SemanticViews ?? new()).Where(v => v.TableId == tableId || v.TableId == table.TableVertex.Id || v.TableId == table.TableVertex.Key).ToList();
            // the table's columns: from the scoped metadata, else the semantic view's copy of them
            var columns = CatalogColumns(table, views);
            var words = Regex.Matches(ask.ToLowerInvariant(), "[a-z]{3,}").Select(m => m.Value.TrimEnd('s')).ToHashSet();
            bool Text(string? t) => Regex.IsMatch(t ?? "", "char|string|text|varchar", RegexOptions.IgnoreCase);
            // the text columns the request is about first (status for "cancelled"), then short categorical-looking ones
            var probe = columns.Where(c => Text(c.Type) && !Regex.IsMatch(c.Name, "(_id|_key|name|date|time|file)$", RegexOptions.IgnoreCase))
                .OrderByDescending(c => c.Name.ToLowerInvariant().Split('_').Any(w => words.Contains(w.TrimEnd('s'))) ? 1 : 0)
                .ThenBy(c => c.Name.Length).Take(8).ToList();
            var from = SqlIdentifierHelper.BuildQuotedFullName(table.TableVertex, dialect);
            var tsql = dialect.Contains("tsql", StringComparison.OrdinalIgnoreCase);
            var oracle = dialect.Contains("oracle", StringComparison.OrdinalIgnoreCase);
            var payloads = probe.Select(c =>
            {
                var col = SqlIdentifierHelper.QuoteIdentifier(c.Name, dialect);
                var sql = tsql ? $"SELECT TOP 8 {col} AS v, COUNT(*) AS n FROM {from} GROUP BY {col} ORDER BY COUNT(*) DESC"
                    : oracle ? $"SELECT {col} AS v, COUNT(*) AS n FROM {from} GROUP BY {col} ORDER BY COUNT(*) DESC FETCH FIRST 8 ROWS ONLY"
                    : $"SELECT {col} AS v, COUNT(*) AS n FROM {from} GROUP BY {col} ORDER BY COUNT(*) DESC LIMIT 8";
                return new SqlGenerationPayload { SuggestionTitle = "values:" + c.Name, Sql = sql, VisualPattern = "Refresh" };
            }).ToList();
            var values = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (payloads.Count > 0)
            {
                var results = await _sqlTool.ExecuteAsync(new Dictionary<string, object> { { "queries", payloads } }, context) as List<ExecutedQueryContext>;
                foreach (var r in results ?? new())
                    if (r?.QueryResult is { Success: true } q && q.Title?.StartsWith("values:") == true)
                        values[q.Title[7..]] = (q.Output?.Rows?.Data ?? new()).Select(row => row.FirstOrDefault()?.ToString() ?? "").Where(v => v.Length > 0 && v.Length < 60).ToList();
            }
            _logger.LogInformation("Calc catalog: probed {Probe}; values for {Found}", string.Join(",", probe.Select(c => $"{c.Name}:{c.Type}")), string.Join(",", values.Keys));
            var fields = columns.Select(c => (c.Name, c.Type, c.Label, c.Description, values.TryGetValue(c.Name, out var v) ? v : new List<string>())).ToList();
            foreach (var d in views.SelectMany(v => v.Dimensions ?? new()).Where(d => !string.IsNullOrWhiteSpace(d.Name) && !columns.Any(c => c.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase))))
                fields.Add((d.Name, "derived", (string?)null, (string?)$"semantic breakdown = {d.Expression}", new List<string>()));
            // the defined measures, so the columns they read (delay_minutes, fare…) are visible too
            foreach (var m in views.SelectMany(v => v.Measures ?? new()).Where(m => !string.IsNullOrWhiteSpace(m.Name) && !string.IsNullOrWhiteSpace(m.Expression)).Take(40))
                fields.Add((m.Name, "measure", (string?)null, (string?)$"defined measure = {m.Expression} (reuse its columns, not its name)", new List<string>()));
            return (fields, table.TableVertex.FullName ?? table.TableVertex.Name ?? "");
        }

        /// <summary>
        /// The column names a formula may use on this table: the column list from the metadata, else the profiled columns
        /// (what a dashboard rebuilt through the session loader carries), else the semantic view's copy of them.
        /// </summary>
        public static List<string> TableColumnNames(TableEmbeddingDto table, IEnumerable<SemanticViewVertex> views)
        {
            IEnumerable<string?> names = table.ColumnVertices is { Count: > 0 } cv
                ? cv.Select(c => c.Name)
                : table.ColumnsWithProfiles is { Count: > 0 } cp
                    ? cp.Select(c => c.Column?.Name)
                    : views.SelectMany(v => (v.TableColumns ?? new()).Select(c => c.Name)
                        .Concat((v.Columns ?? new()).Select(c => c.Name))
                        .Concat((v.Dimensions ?? new()).Where(d => string.IsNullOrWhiteSpace(d.Expression) || d.Expression.Trim().Trim('`', '"').Equals(d.Name, StringComparison.OrdinalIgnoreCase)).Select(d => d.Name)));
            return names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToList();
        }

        /// <summary>The real column a formula's [name] means: same name ignoring case, else the same ignoring punctuation and spaces.</summary>
        public static string? MatchColumn(IEnumerable<string> columns, string name)
        {
            static string Key(string x) => Regex.Replace(x ?? "", "[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant();
            var list = columns as IList<string> ?? columns.ToList();
            return list.FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(c => Key(c) == Key(name));
        }

        /// <summary>
        /// Checks a calculated field on the board's data: translated to SQL for the connection's dialect, run once on the
        /// dataset's table (a measure: its value over all rows; a dimension: its most common values), so the editor shows a
        /// real result or the database's own error before the field is used.
        /// </summary>
        public async Task<object> CheckCalculationAsync(string boardId, string semantic, string formula, string? kind = null)
        {
            var board = await _graphService.GetBoardByIdAsync(boardId.Contains('/') ? boardId : $"Board/{boardId}")
                        ?? throw new KeyNotFoundException("Dashboard not found.");
            var context = await RehydrateContextForBoard(board);
            if (context?.Connection == null) return new { ok = false, error = "The dashboard's data source isn't available." };
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks") ?? "databricks";
            var tableId = semantic?.StartsWith(MetricView.Prefix) == true ? semantic[MetricView.Prefix.Length..] : semantic;
            var table = context.ScopedMetadata?.FirstOrDefault(t => t.TableVertex != null && (t.TableVertex.Id == tableId || t.TableVertex.Key == tableId || "Table/" + t.TableVertex.Key == tableId));
            if (table?.TableVertex == null) return new { ok = false, error = "Choose the dataset the field is calculated on." };
            string Norm(string x) => Regex.Replace(x ?? "", "[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant();
            // a semantic-layer dimension (status_group, age_band…) is its definition, in brackets
            var views = (context.AllSemanticViews ?? context.SemanticViews ?? new()).Where(v => v.TableId == tableId || v.TableId == table.TableVertex.Id || v.TableId == table.TableVertex.Key).ToList();
            var columns = TableColumnNames(table, views);
            string? Field(string name) =>
                MatchColumn(columns, name)
                ?? views.SelectMany(v => v.Dimensions ?? new()).Where(d => !string.IsNullOrWhiteSpace(d.Expression) && (string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase) || Norm(d.Name) == Norm(name)))
                    .Select(d => d.Expression.Trim() == d.Name ? d.Name : "(" + d.Expression.Trim() + ")").FirstOrDefault();
            CalcFormula.Result calc;
            try { calc = CalcFormula.Translate(formula, Field, c => SqlIdentifierHelper.QuoteIdentifier(c, dialect)); }
            catch (CalcFormula.FormulaException ex) { return new { ok = false, error = ex.Message }; }
            var asKind = kind is "measure" or "dimension" ? kind : calc.Kind;
            var from = SqlIdentifierHelper.BuildQuotedFullName(table.TableVertex, dialect);
            var tsql = dialect.Contains("tsql", StringComparison.OrdinalIgnoreCase);
            var oracle = dialect.Contains("oracle", StringComparison.OrdinalIgnoreCase);
            var sql = calc.Lod
                // a level of detail: computed on every row first, then read like the widget would
                ? (asKind == "measure"
                    ? CalcFormula.LodQuery(from, new() { new("calc_value", calc.Sql, true, false) }, new(), dialect)
                    : CalcFormula.LodQuery(from, new() { new("calc_value", calc.Sql, false, false), new("calc_rows", "COUNT(*)", true, false) }, new(), dialect, 5))
                : asKind == "measure"
                ? $"SELECT {calc.Sql} AS calc_value FROM {from}"
                : tsql ? $"SELECT TOP 5 {calc.Sql} AS calc_value, COUNT(*) AS calc_rows FROM {from} GROUP BY {calc.Sql} ORDER BY COUNT(*) DESC"
                : oracle ? $"SELECT {calc.Sql} AS calc_value, COUNT(*) AS calc_rows FROM {from} GROUP BY {calc.Sql} ORDER BY COUNT(*) DESC FETCH FIRST 5 ROWS ONLY"
                : $"SELECT {calc.Sql} AS calc_value, COUNT(*) AS calc_rows FROM {from} GROUP BY {calc.Sql} ORDER BY COUNT(*) DESC LIMIT 5";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var results = await _sqlTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "queries", new List<SqlGenerationPayload> { new() { SuggestionTitle = "calc-check", Sql = sql, VisualPattern = "Refresh" } } },
            }, context) as List<ExecutedQueryContext>;
            var q = results?.FirstOrDefault()?.QueryResult;
            if (q == null || !q.Success)
                return new { ok = false, sql = calc.Sql, kind = asKind, error = Plain(q?.ErrorMessage) ?? "The formula didn't run." };
            var rows = q.Output?.Rows?.Data ?? new List<List<object>>();
            return new
            {
                ok = true,
                sql = calc.Sql,
                kind = asKind,
                lod = calc.Lod,
                detected = calc.Kind,
                fields = calc.Fields,
                value = asKind == "measure" ? rows.FirstOrDefault()?.FirstOrDefault() : null,
                top = asKind == "dimension" ? rows.Select(r => new { value = r.ElementAtOrDefault(0), rows = r.ElementAtOrDefault(1) }).ToList() : null,
                ms = sw.ElapsedMilliseconds,
            };

            static string? Plain(string? e) => string.IsNullOrWhiteSpace(e) ? null : e.Length > 400 ? e[..400] : e;
        }

        // ==================================================================================
        // HELPERS (Replicating Logic from DashboardJobService)
        // ==================================================================================

        private async Task<OrchestrationContext> RehydrateContextForBoard(BoardVertex board)
        {
            if (board.Sources == null || !board.Sources.Any()) return null;

            var sourceRequest = new UserMessageRequest
            {
                SessionId = $"bi-filter-{board.Key}-{Guid.NewGuid()}",
                TenantId = board.CompanyId ?? 0,
                RequestType = "Dashboard",
                Sources = board.Sources.Select(s => new SourceRequest
                {
                    From = s.ContainsKey("from") ? s["from"]?.ToString() : "Product",
                    Entity = s.ContainsKey("entity") ? s["entity"]?.ToString() : null
                })
                .Where(s => !string.IsNullOrEmpty(s.Entity))
                .ToList()
            };

            return await _sessionManager.GetActiveContextForRequestAsync(sourceRequest, "system-execution");
        }

        private List<DatasetReference> GetEnrichedDatasets(OrchestrationContext context)
        {
            if (context.Datasets == null) return new List<DatasetReference>();

            foreach (var dataset in context.Datasets)
            {
                var view = context.SemanticViews?.FirstOrDefault(v => v.TableId == dataset.Id);
                if (view != null)
                {
                    dataset.Dimensions = view.Dimensions?.Select(d => new Dimension { Id = d.Name, Name = d.Name, Label = d.Label ?? d.Name, Type = d.DataType, Flag = "dimension" }).ToList() ?? new List<Dimension>();
                    dataset.Measures = view.Measures?.Select(m => new Measure { Id = m.Name, Name = m.Name, Label = m.Label ?? m.Name, Expression = m.Expression, DataType = m.DataType, Flag = "measure" }).ToList() ?? new List<Measure>();
                    dataset.Columns = view.TableColumns?.Select(c => new Dimension { Id = c.Name, Name = c.Name, Label = c.Label ?? c.Name, Type = c.DataType, Flag = "column" }).ToList() ?? new List<Dimension>();
                }
            }
            return context.Datasets;
        }

        private void UpdateBoardWidgetsWithLiveData(BoardVertex board, List<ChartComponent> components, List<ExecutedQueryContext> queryResults, int activeFilterCount = 0)
        {
            var componentMap = components
                .Where(c => !string.IsNullOrEmpty(c.Title))
                .DistinctBy(c => c.Title)
                .ToDictionary(c => c.Title, c => c);

            // Map query results by title so we can find the raw data for the table
            var queryMap = queryResults
                .Where(q => q.QueryResult?.Title != null)
                .GroupBy(q => q.QueryResult.Title)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var widget in board.Widgets)
            {
                if (componentMap.TryGetValue(widget.Name, out var liveComp))
                {
                    try
                    {
                        if (liveComp.Title?.Equals("Error", StringComparison.OrdinalIgnoreCase) == true) continue;

                        // Sync common properties
                        
                        widget.Series = liveComp.Series;
                        // the stored caption describes the unfiltered data; a filtered chart shows none
                        widget.Insight = activeFilterCount > 0 ? null : widget.Insight;

                        if (widget is WidgetTable tableWidget)
                        {
                            // FIX: Call BuildTableOption using the matching query context
                            if (queryMap.TryGetValue(widget.Name, out var ctx))
                            {
                                var tableData = BuildTableOption(ctx);
                                tableWidget.Option = MapToType<ViewTable>(tableData);
                            }
 
                        }
                        else if (widget is WidgetChart chartWidget)
                        {
                            chartWidget.Option = MergeChartOptions(chartWidget.Option, liveComp.Option);
                            chartWidget.View = ViewBuilderHelper.MergeLiveView(chartWidget.View, liveComp.View);
                            widget.Metrics = liveComp.ChartMetrics;
                        }
                        else if (widget is WidgetKpi kpiWidget)
                        {
                            kpiWidget.Option = MergeKpiOptions(kpiWidget.Option, liveComp.Option);
                            // the stored "vs previous 30 days" was computed without these filters
                            if (activeFilterCount > 0 && kpiWidget.Option != null) kpiWidget.Option.Compare = null;
                            widget.Metrics = liveComp.ChartMetrics;
                        }
                        else if (widget is WidgetMap mapWidget)
                        {
                            mapWidget.Option = MapToType<ViewMap>(liveComp.Option);
                            widget.Metrics = liveComp.ChartMetrics;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to map live options to widget {Name}", widget.Name);
                    }
                }
            }
        }
        private object BuildTableOption(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var fmtRows = new List<List<object>>();

            foreach (var r in rows)
            {
                var newRow = new List<object>();
                for (int i = 0; i < cols.Count; i++)
                {
                    if (i >= r.Count) { newRow.Add(""); continue; }
                    var c = cols[i];

                    if (c.Kind == "Metric" || IsNumeric(c.Type))
                        newRow.Add(FormatTableNumber(VizDataHelper.ExtractDouble(r[i]), GetTableFormatString(ctx, c.Name)));
                    else if (c.Kind == "Time" && DateTime.TryParse(r[i]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                        newRow.Add(dt.ToString("yyyy-MM-dd"));
                    else
                        newRow.Add(r[i]?.ToString() ?? "");
                }
                fmtRows.Add(newRow);
            }

            // FIX: Return a Dictionary so MapToType can process it
            return new Dictionary<string, object>
    {
        { "columns", cols.Select(c => c.Name).ToList() },
        { "rows", fmtRows }
    };
        }

        private string GetTableFormatString(ExecutedQueryContext ctx, string name)
        {
            if (ctx.Directive?.FormatRules?.TryGetValue(name, out var f) == true) return f;
            var c = ctx.QueryResult.Output.Columns.Data.FirstOrDefault(x => x.Name == name);
            if (c?.Format == "Currency") return "$#,##0.00";
            if (c?.Format == "Percent") return "0.0%";
            return "#,##0.##";
        }

        private string FormatTableNumber(double val, string f)
        {
            try { return val.ToString(f, CultureInfo.InvariantCulture); }
            catch { return val.ToString("N2", CultureInfo.InvariantCulture); }
        }


        private bool IsNumeric(string type)
        {
            if (string.IsNullOrEmpty(type)) return false;
            var t = type.ToUpper();
            return t.Contains("INT") || t.Contains("DECIMAL") || t.Contains("DOUBLE") || t.Contains("FLOAT") || t.Contains("NUMBER");
        }

        private EChartsInitOpts MergeChartOptions(object existingOptsObj, object newOptsObj)
        {
            // Simple replacement strategy for now, can be enhanced to deep merge if needed
            var fresh = ConvertToDict(newOptsObj) ?? new Dictionary<string, object>();
            var chartOptions = new EChartsInitOpts();
            foreach (var kvp in fresh) chartOptions[kvp.Key] = kvp.Value;
            return chartOptions;
        }

        private WidgetKpi.KpiOption MergeKpiOptions(object existingOptsObj, object newOptsObj)
        {
            var existing = MapToType<WidgetKpi.KpiOption>(existingOptsObj) ?? new WidgetKpi.KpiOption { Value = "N/A" };
            var fresh = ConvertToDict(newOptsObj);

            if (fresh != null)
            {
                if (fresh.TryGetValue("value", out var val)) existing.Value = val?.ToString();
                if (fresh.TryGetValue("trend", out var tr)) existing.Trend = tr?.ToString();
                if (fresh.TryGetValue("sign", out var sn)) existing.Sign = sn?.ToString();
                // We typically preserve color/symbol from existing config unless AI explicitly overrides
            }
            return existing;
        }

        private T MapToType<T>(object option) where T : class, new()
        {
            if (option == null) return new T();

            // If it's already the right type, just return it
            if (option is T typed) return typed;

            // For everything else (Anonymous types, Dictionaries, JsonElements), 
            // Serialize and Deserialize to force it into the Target Type T
            try
            {
                string json = option is JsonElement el ? el.GetRawText() : JsonSerializer.Serialize(option);
                return JsonSerializer.Deserialize<T>(json) ?? new T();
            }
            catch
            {
                return new T();
            }
        }

        private Dictionary<string, object> ConvertToDict(object obj)
        {
            if (obj == null) return null;
            if (obj is Dictionary<string, object> dict) return dict;
            try { return JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(obj)); } catch { return null; }
        }

        private VisualDirective MapConfigToDirective(WidgetConfig config)
        {
            return new VisualDirective
            {
                ChartType = config.ChartType,
                ColorSentiment = config.ColorSentiment,
                FeatureFlags = config.FeatureFlags ?? new List<string>(),
                FormatRules = config.FormatRules ?? new Dictionary<string, string>(),
                AxisMapping = new AxisMapping
                {
                    XAxisColumn = config.AxisMapping?.X,
                    YAxisColumns = config.AxisMapping?.Y ?? new List<string>(),
                    SeriesColumn = config.AxisMapping?.Series,
                    SizeColumn = config.AxisMapping?.Size
                }
            };
        }

        private VisualDirective MapWidgetToDirective_Heuristic(WidgetCommon widget, ExecutedQueryContext ctx)
        {
            return new VisualDirective
            {
                ChartType = widget.Type ?? "table",
                ColorSentiment = "neutral",
                AxisMapping = new AxisMapping(),
                FormatRules = new Dictionary<string, string>(),
                FeatureFlags = new List<string>()
            };
        }
    }

    // ==================================================================================
    // TOKEN HELPER (Included here for completeness)
    // ==================================================================================
    // ==================================================================================
    // TOKEN HELPER (Updated for Boolean Logic & Array Injection)
    // ==================================================================================


    public static class TokenReplacementHelper
    {
        private static readonly Regex ActiveTokenRegex =
            new(@"\{\{(?<key>[A-Za-z0-9_]+)_ACTIVE\}\}", RegexOptions.Compiled);

        private static readonly Regex ValuesTokenRegex =
            new(@"\{\{(?<key>[A-Za-z0-9_]+)_VALUES\}\}", RegexOptions.Compiled);

        public static string HydrateTokens(
            string sqlTemplate,
            Dictionary<string, List<string>> activeFilters)
        {
            if (string.IsNullOrWhiteSpace(sqlTemplate))
                return sqlTemplate;

            activeFilters ??= new();

            var sql = sqlTemplate;

            // 1️⃣ Collect template keys
            var activeKeys = ActiveTokenRegex.Matches(sql)
                .Select(m => m.Groups["key"].Value)
                .Distinct()
                .ToList();

            var valueKeys = ValuesTokenRegex.Matches(sql)
                .Select(m => m.Groups["key"].Value)
                .Distinct()
                .ToList();

            // 2️⃣ Replace per key: ACTIVE and VALUES are independent (templates may use only one side, e.g. ACTIVE + OR TRUE)
            var allKeys = activeKeys.Union(valueKeys).Distinct().ToList();

            foreach (var key in allKeys)
            {
                // Range filter (date range / number range): bounds arrive as ">=x" / "<=y"
                if (activeFilters.TryGetValue(key, out var bounds) && TryReadRange(bounds, out var low, out var high))
                {
                    var inList = new Regex($@"IN\s*\(\s*\{{\{{{key}_VALUES\}}\}}\s*\)", RegexOptions.IgnoreCase);
                    var usable = inList.IsMatch(sql);
                    // the stored condition is "col IN ({{K_VALUES}})": the same column, as a range
                    if (usable) sql = inList.Replace(sql, $"BETWEEN {low} AND {high}");
                    sql = Regex.Replace(sql, $@"\{{\{{{key}_ACTIVE\}}\}}", usable ? "1" : "0");
                    sql = Regex.Replace(sql, $@"\{{\{{{key}_VALUES\}}\}}", "NULL /*inactive*/");
                    continue;
                }

                var hasValues =
                    activeFilters.TryGetValue(key, out var values)
                    && values != null
                    && values.Any()
                    && !values.Contains("All", StringComparer.OrdinalIgnoreCase);

                string activeReplacement = hasValues ? "1" : "0";

                string valuesReplacement;

                if (hasValues)
                {
                    var sanitized = values
                        .Select(v => $"'{Sanitize(v)}'")
                        .ToList();

                    valuesReplacement = string.Join(", ", sanitized);
                }
                else
                {
                    valuesReplacement = "NULL /*inactive*/";
                }

                sql = Regex.Replace(
                    sql,
                    $@"\{{\{{{key}_ACTIVE\}}\}}",
                    activeReplacement);

                sql = Regex.Replace(
                    sql,
                    $@"\{{\{{{key}_VALUES\}}\}}",
                    valuesReplacement);
            }

            return sql;
        }

        private static readonly Regex DateBound = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);
        private static readonly Regex NumberBound = new(@"^-?\d+(\.\d+)?$", RegexOptions.Compiled);

        /// <summary>
        /// Reads [">=2024-01-01", "<=2024-03-31"] (either side optional) into SQL literals. Only plain ISO dates and
        /// numbers are accepted. An open side becomes a far bound; the upper date bound covers the whole last day,
        /// so it also works on timestamp columns.
        /// </summary>
        public static bool TryReadRange(List<string> values, out string low, out string high)
        {
            low = high = null;
            if (values == null || values.Count == 0 || values.Any(v => v == null || !(v.StartsWith(">=") || v.StartsWith("<="))))
                return false;
            string min = values.FirstOrDefault(v => v.StartsWith(">="))?[2..].Trim(),
                max = values.FirstOrDefault(v => v.StartsWith("<="))?[2..].Trim();
            if (min == null && max == null) return false;
            bool isDate(string v) => v == null || DateBound.IsMatch(v);
            bool isNumber(string v) => v == null || NumberBound.IsMatch(v);
            if (isDate(min) && isDate(max))
            {
                low = $"'{min ?? "0001-01-01"}'";
                high = $"'{max ?? "9999-12-31"} 23:59:59'";
                return true;
            }
            if (isNumber(min) && isNumber(max))
            {
                low = min ?? "-1e308";
                high = max ?? "1e308";
                return true;
            }
            return false;
        }

        private static string Sanitize(string input)
        {
            return string.IsNullOrEmpty(input)
                ? ""
                : input.Replace("'", "''");
        }
    }

    //public static class TokenReplacementHelper
    //{
    //    public static string HydrateTokens(string sqlTemplate, Dictionary<string, List<string>> activeFilters)
    //    {
    //        if (string.IsNullOrWhiteSpace(sqlTemplate)) return sqlTemplate;

    //        string currentSql = sqlTemplate;
    //        activeFilters ??= new Dictionary<string, List<string>>();

    //        // 1. Identify all keys expected by the SQL template (looking for {{KEY_ACTIVE}})
    //        // This ensures we handle filters that are in the SQL but NOT in the activeFilters dict (setting them to 0)
    //        var matches = Regex.Matches(currentSql, @"\{\{(.+?)_ACTIVE\}\}");

    //        foreach (Match match in matches)
    //        {
    //            string key = match.Groups[1].Value; // e.g., "state"

    //            string activeToken = $"{{{{{key}_ACTIVE}}}}";
    //            string valuesToken = $"{{{{{key}_VALUES}}}}";

    //            // Check if we have valid values for this key
    //            bool hasValues = activeFilters.ContainsKey(key)
    //                             && activeFilters[key] != null
    //                             && activeFilters[key].Any()
    //                             && !activeFilters[key].Contains("All", StringComparer.OrdinalIgnoreCase);

    //            if (hasValues)
    //            {
    //                // ENABLED: Replace ACTIVE with 1, inject values
    //                currentSql = currentSql.Replace(activeToken, "1");

    //                var sanitizedValues = activeFilters[key]
    //                    .Select(v => $"'{Sanitize(v)}'")
    //                    .ToList();

    //                string inClause = string.Join(", ", sanitizedValues);
    //                currentSql = currentSql.Replace(valuesToken, inClause);
    //            }
    //            else
    //            {
    //                // DISABLED: Replace ACTIVE with 0, dummy 'ALL' to prevent syntax errors
    //                currentSql = currentSql.Replace(activeToken, "0");
    //                currentSql = currentSql.Replace(valuesToken, "'ALL'");
    //            }
    //        }

    //        // 2. Fallback for legacy simple replacements {{Key}} (if any exist mixed in)
    //        foreach (var filter in activeFilters)
    //        {
    //            if (filter.Value == null || !filter.Value.Any()) continue;
    //            string simplePattern = @"\{\{\s*" + Regex.Escape(filter.Key) + @"\s*\}\}";
    //            string val = string.Join(", ", filter.Value.Select(v => $"'{Sanitize(v)}'"));
    //            currentSql = Regex.Replace(currentSql, simplePattern, val, RegexOptions.IgnoreCase);
    //        }

    //        return currentSql;
    //    }

    //    private static string Sanitize(string input)
    //    {
    //        if (string.IsNullOrEmpty(input)) return "";
    //        return input.Replace("'", "''"); // Escape single quotes
    //    }
    //}

    //public static class TokenReplacementHelper
    //{
    //    public static string HydrateTokens(string sqlTemplate, Dictionary<string, List<string>> activeFilters)
    //    {
    //        if (string.IsNullOrWhiteSpace(sqlTemplate)) return sqlTemplate;

    //        string currentSql = sqlTemplate;
    //        activeFilters ??= new Dictionary<string, List<string>>();

    //        // 1. Identify all keys expected by the SQL template (looking for {{KEY_ACTIVE}})
    //        var matches = Regex.Matches(currentSql, @"\{\{(.+?)_ACTIVE\}\}");

    //        foreach (Match match in matches)
    //        {
    //            string key = match.Groups[1].Value;

    //            string activeToken = $"{{{{{key}_ACTIVE}}}}";
    //            string valuesToken = $"{{{{{key}_VALUES}}}}";

    //            // Check if we have valid values for this key
    //            bool hasValues = activeFilters.TryGetValue(key, out var values)
    //                             && values != null
    //                             && values.Any()
    //                             && !values.Contains("All", StringComparer.OrdinalIgnoreCase);

    //            if (hasValues)
    //            {
    //                currentSql = currentSql.Replace(activeToken, "1");

    //                var sanitizedValues = values
    //                    .Select(v => $"'{Sanitize(v)}'")
    //                    .ToList();

    //                string inClause = string.Join(", ", sanitizedValues);
    //                currentSql = currentSql.Replace(valuesToken, inClause);
    //            }
    //            else
    //            {
    //                // FIX: Use 0 and NULL. 
    //                // 0 = 0 is true (short-circuit), and IN (NULL) is type-safe for Numeric/Date columns.
    //                currentSql = currentSql.Replace(activeToken, "0");
    //                currentSql = currentSql.Replace(valuesToken, "NULL");
    //            }
    //        }

    //        // 2. Fallback for legacy simple replacements {{Key}}
    //        foreach (var filter in activeFilters)
    //        {
    //            if (filter.Value == null || !filter.Value.Any()) continue;
    //            string simplePattern = @"\{\{\s*" + Regex.Escape(filter.Key) + @"\s*\}\}";
    //            string val = string.Join(", ", filter.Value.Select(v => $"'{Sanitize(v)}'"));
    //            currentSql = Regex.Replace(currentSql, simplePattern, val, RegexOptions.IgnoreCase);
    //        }

    //        return currentSql;
    //    }

    //    private static string Sanitize(string input)
    //    {
    //        if (string.IsNullOrEmpty(input)) return "";
    //        return input.Replace("'", "''"); // Escape single quotes for SQL safety
    //    }
    //}
}