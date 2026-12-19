using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.AspNetCore.Mvc;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.Logging;
using ValuePulse.Backend.Services;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>What a drill, records or export call may carry: the widget (in the URL), the drill path, page, sort, format and the
    /// board's filters. Nothing else is accepted: SQL text or an unknown field is refused.</summary>
    public sealed class DrillRequest
    {
        public Dictionary<string, List<string>>? Filters { get; set; }
        public List<DrillStepInput>? Path { get; set; }
        public string? Level { get; set; }
        public int? Page { get; set; }
        public int? PageSize { get; set; }
        public string? Sort { get; set; }
        public string? Dir { get; set; }
        public string? Format { get; set; }
        /// <summary>Development and test runs only: added to the tile's number so the mismatch warning can be shown.</summary>
        public double? DebugTileOffset { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    public sealed class DrillStepInput
    {
        public string? Column { get; set; }
        public string? Value { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    public partial class BiController
    {
        /// <summary>The most rows the records view, a records export or a widget export holds (stated in the panel and in the file).</summary>
        public const int RecordsCap = 10_000;
        private const int DrillLevelMax = 500;

        private sealed record DrillContext(BoardFilteringService.WidgetDrillTarget Target, WidgetDrillSql Sql, Dictionary<string, IReadOnlyCollection<string>> Readable,
            HashSet<string> Protected, List<DrillStep> Path, Func<string, string?> ExprOf);

        private static string Dash(string? text) => string.IsNullOrWhiteSpace(text) ? "" : text;

        /// <summary>Opens the widget for drill-down: board access first (as the widget's own run), then the table and column checks the
        /// number popover uses, then the path. Anything refused is refused whole, with the reason.</summary>
        private async Task<(DrillContext? Ctx, IActionResult? Error)> OpenDrillAsync(string id, string widgetId, DrillRequest? body, ITableAccessGuard guard, bool wholeRows, CancellationToken ct)
        {
            if (body?.Extra is { Count: > 0 } || body?.Path?.Any(p => p.Extra is { Count: > 0 }) == true)
                return (null, BadRequest(new { message = "Only the widget, the drill path, page, sort and format can be sent. SQL and other fields are not accepted." }));
            var (target, readable, refused) = await OpenWidgetDataAsync(id, widgetId, body?.Filters, guard, "This widget has no data query to drill into.", exportSql: false, ct);
            if (refused != null) return (null, refused);
            var tablesRead = target.SourceColumns.Select(c => c.Table).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var hidden = new HashSet<string>(tablesRead.Where(readable.ContainsKey).SelectMany(t => readable[t]), StringComparer.OrdinalIgnoreCase);
            var parsed = WidgetDrillSql.Parse(target.Sql);
            if (parsed == null)
                return (null, UnprocessableEntity(new { message = "This widget's query can't be drilled (it isn't a plain grouped query)." }));

            // every level asked for (path steps and the next level) is the widget's own dimension or a column of the tables it reads
            var wanted = (body?.Path ?? new()).Select(p => p.Column ?? "").Append(body?.Level ?? "").Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
            var extras = new List<(string Column, string Qualified)>();
            foreach (var column in wanted)
            {
                if (parsed.ExprOf(column) != null) continue;
                var src = target.SourceColumns.FirstOrDefault(c => string.Equals(c.Column, column, StringComparison.OrdinalIgnoreCase));
                var tableRef = src.Column == null ? null : parsed.TableRef(src.Table);
                if (src.Column == null || tableRef == null || !WidgetDrillSql.IsPlainName(src.Column) || hidden.Contains(src.Column))
                    return (null, BadRequest(new { message = $"'{LogSafe.Clean(column)}' is not a column of this widget's data." }));
                extras.Add((src.Column, tableRef + "." + WidgetDrillSql.Quote(src.Column, target.Dialect)));
            }
            var extended = parsed.Extend(extras, target.Dialect);
            if (extended == null)
                return (null, UnprocessableEntity(new { message = "This widget's query can't be drilled to that level." }));

            var path = new List<DrillStep>();
            foreach (var step in body?.Path ?? new())
            {
                if (string.IsNullOrWhiteSpace(step.Column) || extended.ExprOf(step.Column) == null)
                    return (null, BadRequest(new { message = $"'{LogSafe.Clean(step.Column ?? "")}' is not a column of this widget's data." }));
                path.Add(new DrillStep(step.Column, step.Value));
            }
            return (new DrillContext(target, extended, readable, hidden, path, extended.ExprOf), null);
        }

        /// <summary>The one gate in front of every drill, records and export endpoint: board access (as the widget's own run), the
        /// dashboard's company, then the same judgement as the number popover on the widget's saved query. With
        /// <paramref name="exportSql"/> the SQL that will be run and written to the file is judged too. A refusal is the same 403
        /// 'restricted' answer everywhere, so data refused in the panel is refused in a download.</summary>
        private async Task<(BoardFilteringService.WidgetDrillTarget Target, Dictionary<string, IReadOnlyCollection<string>> Readable, IActionResult? Error)> OpenWidgetDataAsync(
            string id, string widgetId, Dictionary<string, List<string>>? filters, ITableAccessGuard guard, string noQueryMessage, bool exportSql, CancellationToken ct)
        {
            if (!await _resourceAccess.HasBiBoardPermissionAsync(id, "biBoardDetailsRead", User))
                return (null!, null!, StatusCode(403, new { message = "You can't open this dashboard." }));
            var target = await _boardFilteringService.OpenWidgetForDrillAsync(id, widgetId, filters);
            if (target == null) return (null!, null!, NotFound(new { message = noQueryMessage }));
            if (target.Board.CompanyId != _currentUser.CompanyId) return (null!, null!, StatusCode(403, new { message = "You can't open this dashboard." }));
            var widget = target.Board.Widgets?.FirstOrDefault(w => w.Id == widgetId);
            var readable = await ReadableTablesAsync(target.Board, guard, ct);
            if (widget == null || !WidgetDrillSql.MayReadWidgetData(widget.Query, widget.QueryTemplate, readable, exportSql ? target.Sql : null))
                return (null!, null!, StatusCode(403, new { code = "restricted", message = "Some of this data is restricted for you, so its drill levels, records and export aren't available." }));
            return (target, readable, null);
        }

        /// <summary>A built query is judged like the number popover judges a widget's: it may read only tables the person can read, name no
        /// protected column and read none through a wildcard. Anything else is refused whole, with the reason (never silently trimmed).</summary>
        private IActionResult? RefuseIfProtected(DrillContext d, string sql) =>
            AnswerProvenanceBuilder.MayShowQuery(sql, d.Readable)
                ? null
                : StatusCode(403, new { code = "masked", message = d.Protected.Count > 0
                    ? "Some columns of this data are masked for you (" + string.Join(", ", d.Protected.Take(5)) + "), so this view isn't shown."
                    : "Some of this data is restricted for you, so this view isn't shown." });

        private async Task<(List<string> Columns, List<List<object?>> Rows, string? Error)> RunOneAsync(DrillContext d, string title, string sql)
        {
            var results = await _boardFilteringService.RunQueriesAsync(d.Target.Context, new[] { (title, sql) });
            var q = results.FirstOrDefault()?.QueryResult;
            if (q == null || !q.Success) return (new(), new(), string.IsNullOrWhiteSpace(q?.ErrorMessage) ? "The query didn't run." : q!.ErrorMessage);
            var cols = (q.Output?.Columns?.Data ?? new()).Select(c => c.Name ?? "").ToList();
            var rows = (q.Output?.Rows?.Data ?? new()).Select(r => r.Cast<object?>().ToList()).ToList();
            return (cols, rows, null);
        }

        private async Task<Dictionary<string, (List<string> Columns, List<List<object?>> Rows, string? Error)>> RunManyAsync(DrillContext d, IEnumerable<(string Title, string Sql)> queries)
        {
            var list = queries.ToList();
            var results = await _boardFilteringService.RunQueriesAsync(d.Target.Context, list);
            var map = new Dictionary<string, (List<string>, List<List<object?>>, string?)>();
            foreach (var (title, _) in list)
            {
                var q = results.FirstOrDefault(r => r.QueryResult?.Title == title)?.QueryResult;
                if (q == null || !q.Success) { map[title] = (new(), new(), string.IsNullOrWhiteSpace(q?.ErrorMessage) ? "The query didn't run." : q!.ErrorMessage); continue; }
                map[title] = ((q.Output?.Columns?.Data ?? new()).Select(c => c.Name ?? "").ToList(), (q.Output?.Rows?.Data ?? new()).Select(r => r.Cast<object?>().ToList()).ToList(), null);
            }
            return map;
        }

        /// <summary>The levels a viewer can drill the widget to. The semantic model keeps no hierarchy object, so the levels offered are the
        /// model's dimensions (and the plain text columns) of the tables the widget reads; the viewer picks the order.</summary>
        [HttpPost("{id}/widgets/{widgetId}/drill/levels")]
        public async Task<IActionResult> DrillLevels(string id, string widgetId, [FromBody] DrillRequest? body, [FromServices] ITableAccessGuard guard, CancellationToken ct)
        {
            var (d, error) = await OpenDrillAsync(id, widgetId, body, guard, wholeRows: false, ct);
            if (error != null) return error;
            var used = d!.Path.Select(p => WidgetDrillSql.Key(p.Column)).ToHashSet();
            foreach (var dim in d.Sql.Dimensions) used.Add(WidgetDrillSql.Key(dim.Alias));
            bool Text(string t) => Regex.IsMatch(t ?? "", "char|string|text|varchar", RegexOptions.IgnoreCase);
            var levels = d.Target.SourceColumns
                .Where(c => WidgetDrillSql.IsPlainName(c.Column) && !d.Protected.Contains(c.Column) && !used.Contains(WidgetDrillSql.Key(c.Column)) && d.Sql.TableRef(c.Table) != null)
                .Where(c => c.Dimension || Text(c.Type))
                .Where(c => !Regex.IsMatch(c.Column, "(^id$|_id$|_key$|url$|email|phone|description|comment|note)", RegexOptions.IgnoreCase))
                .DistinctBy(c => c.Column.ToLowerInvariant())
                .OrderByDescending(c => c.Dimension).ThenBy(c => c.Column)
                .Take(60)
                .Select(c => new { id = c.Column, label = (string.IsNullOrWhiteSpace(c.Label) ? c.Column : c.Label) + " · " + c.Table, type = c.Type, fromModel = c.Dimension })
                .ToList();
            var first = d.Sql.Dimensions.FirstOrDefault();
            return Ok(new
            {
                hierarchy = false,
                note = "The semantic model defines no hierarchy for this data: pick the level to go to next.",
                dimension = first == null ? null : new { id = first.Alias, label = first.Alias },
                measures = d.Sql.Measures.Select(m => m.Alias).Where(a => a.Length > 0),
                levels,
            });
        }

        /// <summary>One level down: the values of the chosen level, with the widget's own measures, for the rows the path selects.</summary>
        [HttpPost("{id}/widgets/{widgetId}/drill")]
        public async Task<IActionResult> Drill(string id, string widgetId, [FromBody] DrillRequest? body, [FromServices] ITableAccessGuard guard, CancellationToken ct)
        {
            var (d, error) = await OpenDrillAsync(id, widgetId, body, guard, wholeRows: false, ct);
            if (error != null) return error;
            if (string.IsNullOrWhiteSpace(body?.Level)) return BadRequest(new { message = "Choose the level to drill to." });
            var levelExpr = d!.ExprOf(body.Level);
            if (levelExpr == null || d.Path.Any(p => WidgetDrillSql.Key(p.Column) == WidgetDrillSql.Key(body.Level)))
                return BadRequest(new { message = $"'{LogSafe.Clean(body.Level)}' is not a level this widget can drill to." });
            string sql;
            try { sql = d.Sql.Level(body.Level, levelExpr, d.Path, d.ExprOf, d.Target.Dialect, DrillLevelMax + 1); }
            catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
            if (RefuseIfProtected(d, sql) is { } refused) return refused;
            var (cols, rows, err) = await RunOneAsync(d, "drill", sql);
            if (err != null) return StatusCode(422, new { message = "The next level couldn't be read: " + Short(err) });
            var truncated = rows.Count > DrillLevelMax;
            return Ok(new { level = body.Level, columns = cols, rows = rows.Take(DrillLevelMax), truncated, max = DrillLevelMax, path = d.Path });
        }

        /// <summary>The rows behind a number: for the whole widget, a mark or a KPI (the drill path as the filter), paged, sorted on the
        /// server, capped, with the total reconciled against the tile.</summary>
        [HttpPost("{id}/widgets/{widgetId}/records")]
        public async Task<IActionResult> Records(string id, string widgetId, [FromBody] DrillRequest? body, [FromServices] ITableAccessGuard guard, [FromServices] IWebHostEnvironment env, CancellationToken ct)
        {
            var (d, error) = await OpenDrillAsync(id, widgetId, body, guard, wholeRows: true, ct);
            if (error != null) return error;
            DrillQuery inner;
            try { inner = d!.Sql.Records(d.Path, d.ExprOf, d.Target.Dialect); }
            catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
            if (RefuseIfProtected(d, inner.Sql) is { } refused) return refused;

            var pageSize = Math.Clamp(body?.PageSize ?? 50, 1, 200);
            var page = Math.Max(1, body?.Page ?? 1);
            var offset = (page - 1) * pageSize;

            var queries = new List<(string, string)>
            {
                ("probe", WidgetDrillSql.Probe(inner, d.Target.Dialect)),
                ("count", WidgetDrillSql.Count(inner)),
                ("sum", d.Sql.RecordsMeasure(d.Path, d.ExprOf, d.Target.Dialect)),
                ("tile", d.Path.Count > 0 ? d.Sql.TileMeasure(d.Path, d.ExprOf, d.Target.Dialect) : d.Target.Sql),
            };
            var first = await RunManyAsync(d, queries);
            if (first["probe"].Error != null) return StatusCode(422, new { message = "The records couldn't be read: " + Short(first["probe"].Error!) });
            var columns = first["probe"].Columns;
            if (!string.IsNullOrWhiteSpace(body?.Sort) && !columns.Contains(body.Sort, StringComparer.Ordinal))
                return BadRequest(new { message = $"'{LogSafe.Clean(body.Sort)}' is not a column of the records." });
            var total = (long)(WidgetDrillSql.ToNumber(first["count"].Rows.FirstOrDefault()?.FirstOrDefault()) ?? 0);
            var cap = RecordsCap;
            var capped = total > cap;
            var take = Math.Max(0, Math.Min(pageSize, cap - offset));
            var rows = new List<List<object?>>();
            if (take > 0)
            {
                var desc = string.Equals(body?.Dir, "desc", StringComparison.OrdinalIgnoreCase);
                var pageRes = await RunOneAsync(d, "page", WidgetDrillSql.Page(inner, columns, body?.Sort, desc, offset, take, d.Target.Dialect));
                if (pageRes.Error != null) return StatusCode(422, new { message = "The records couldn't be read: " + Short(pageRes.Error) });
                rows = pageRes.Rows;
            }

            // reconcile: the first measure over these rows against the number the tile shows
            var records = first["sum"].Error == null ? WidgetDrillSql.ToNumber(first["sum"].Rows.FirstOrDefault()?.FirstOrDefault()) : null;
            double? tile = null;
            if (first["tile"].Error == null) tile = TileNumber(d, first["tile"].Columns, first["tile"].Rows);
            if (tile != null && body?.DebugTileOffset is { } off && env.IsDevelopment()) tile += off;
            var status = records == null || tile == null ? "unknown" : WidgetDrillSql.Same(records.Value, tile.Value) ? "match" : "mismatch";
            var firstMeasure = d.Sql.Measures.FirstOrDefault();
            var measureName = firstMeasure == null ? "Records" : firstMeasure.Alias.Length > 0 ? firstMeasure.Alias : firstMeasure.Expr;
            return Ok(new
            {
                columns,
                rows,
                page,
                pageSize,
                totalRows = total,
                cap,
                capped,
                note = capped ? $"Showing first {cap.ToString("N0", CultureInfo.InvariantCulture)} of {total.ToString("N0", CultureInfo.InvariantCulture)} rows" : null,
                sql = inner.Sql,
                reconcile = new { status, records, tile, measure = measureName },
                restricted = false,
                source = SourceOf(d.Target.Board),
            });
        }

        /// <summary>The one product or table the board reads, for opening its records as SQL in Explorer.</summary>
        private static object? SourceOf(ValuePulse.Backend.Models.Graph.BoardVertex board)
        {
            var s = board.Sources?.FirstOrDefault();
            if (s == null) return null;
            var from = (s.ContainsKey("from") ? s["from"]?.ToString() : null)?.ToLowerInvariant();
            var entity = s.ContainsKey("entity") ? s["entity"]?.ToString() : null;
            return from is "product" or "repository" or "connection" && !string.IsNullOrWhiteSpace(entity) ? new { from, entity } : null;
        }

        private static string Short(string text) => text.Length > 300 ? text[..300] : text;

        /// <summary>The number the tile shows for what was clicked: the measure of the one row the widget's own query gives, or (a chart
        /// with no mark chosen) the total of an additive measure. Null when it can't be said.</summary>
        private static double? TileNumber(DrillContext d, List<string> columns, List<List<object?>> rows)
        {
            if (rows.Count == 0) return null;
            var measure = d.Sql.Measures.FirstOrDefault();
            var index = d.Path.Count > 0 ? 0 : measure != null && measure.Alias.Length > 0
                ? columns.FindIndex(c => WidgetDrillSql.Key(c) == WidgetDrillSql.Key(measure.Alias)) : -1;
            if (index < 0) index = rows[0].FindIndex(v => WidgetDrillSql.ToNumber(v) != null && v is not string);
            if (index < 0) return null;
            if (rows.Count == 1) return WidgetDrillSql.ToNumber(rows[0].ElementAtOrDefault(index));
            if (d.Path.Count > 0) return null;
            // a chart cut to its top N marks adds up to less than the rows behind it: that is not a mismatch, it can't be compared
            if (Regex.IsMatch(d.Target.Sql, @"\b(LIMIT\s+\d+|FETCH\s+(FIRST|NEXT)\s+\d+|SELECT\s+TOP\s+\d+)", RegexOptions.IgnoreCase)) return null;
            var additive = measure != null && Regex.IsMatch(measure.Expr, @"^\s*(SUM|COUNT)\s*\(", RegexOptions.IgnoreCase) && !Regex.IsMatch(measure.Expr, @"DISTINCT", RegexOptions.IgnoreCase);
            return additive ? rows.Sum(r => WidgetDrillSql.ToNumber(r.ElementAtOrDefault(index)) ?? 0) : null;
        }

        /// <summary>The records as a file (CSV or XLSX): the same rows in the same order as the panel, up to the cap, with the cap said in the file.</summary>
        [HttpPost("{id}/widgets/{widgetId}/records/export")]
        public async Task<IActionResult> ExportRecords(string id, string widgetId, [FromBody] DrillRequest? body, [FromServices] ITableAccessGuard guard, CancellationToken ct)
        {
            var (d, error) = await OpenDrillAsync(id, widgetId, body, guard, wholeRows: true, ct);
            if (error != null) return error;
            if (body?.Format is not ("csv" or "xlsx")) return BadRequest(new { message = "The format is csv or xlsx." });
            DrillQuery inner;
            try { inner = d!.Sql.Records(d.Path, d.ExprOf, d.Target.Dialect); }
            catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
            if (RefuseIfProtected(d, inner.Sql) is { } refused) return refused;
            var queries = new[] { ("probe", WidgetDrillSql.Probe(inner, d.Target.Dialect)), ("count", WidgetDrillSql.Count(inner)) };
            var first = await RunManyAsync(d, queries);
            if (first["probe"].Error != null) return StatusCode(422, new { message = "The records couldn't be read: " + Short(first["probe"].Error!) });
            var columns = first["probe"].Columns;
            if (!string.IsNullOrWhiteSpace(body.Sort) && !columns.Contains(body.Sort, StringComparer.Ordinal))
                return BadRequest(new { message = $"'{LogSafe.Clean(body.Sort)}' is not a column of the records." });
            var total = (long)(WidgetDrillSql.ToNumber(first["count"].Rows.FirstOrDefault()?.FirstOrDefault()) ?? 0);
            var desc = string.Equals(body.Dir, "desc", StringComparison.OrdinalIgnoreCase);
            var res = await RunOneAsync(d, "export", WidgetDrillSql.Page(inner, columns, body.Sort, desc, 0, RecordsCap, d.Target.Dialect));
            if (res.Error != null) return StatusCode(422, new { message = "The records couldn't be read: " + Short(res.Error) });
            var note = total > RecordsCap ? $"Showing first {RecordsCap.ToString("N0", CultureInfo.InvariantCulture)} of {total.ToString("N0", CultureInfo.InvariantCulture)} rows" : null;
            return FileOf(body.Format, "records-" + FileSlug(d.Target.WidgetName), columns, res.Rows, note);
        }

        /// <summary>The widget's own data as a file (no drill filter), after the same board access, table and protected-column checks as
        /// drill-down and the records: a widget the panel refuses is refused here too, before any query runs.</summary>
        [HttpPost("{id}/widgets/{widgetId}/export")]
        public async Task<IActionResult> ExportWidget(string id, string widgetId, [FromBody] DrillRequest? body, [FromServices] ITableAccessGuard guard, CancellationToken ct)
        {
            if (body?.Extra is { Count: > 0 }) return BadRequest(new { message = "Only the format and the board's filters can be sent." });
            if (body?.Format is not ("csv" or "xlsx")) return BadRequest(new { message = "The format is csv or xlsx." });
            var (target, _, refused) = await OpenWidgetDataAsync(id, widgetId, body.Filters, guard, "This widget has no data query to export.", exportSql: true, ct);
            if (refused != null) return refused;
            var results = await _boardFilteringService.RunQueriesAsync(target.Context, new[] { ("export", target.Sql) });
            var q = results.FirstOrDefault()?.QueryResult;
            if (q == null || !q.Success) return StatusCode(422, new { message = "The data couldn't be read: " + Short(q?.ErrorMessage ?? "") });
            var cols = (q.Output?.Columns?.Data ?? new()).Select(c => c.Name ?? "").ToList();
            var all = (q.Output?.Rows?.Data ?? new()).Select(r => r.Cast<object?>().ToList()).ToList();
            var note = all.Count > RecordsCap ? $"Showing first {RecordsCap.ToString("N0", CultureInfo.InvariantCulture)} of {all.Count.ToString("N0", CultureInfo.InvariantCulture)} rows" : null;
            return FileOf(body.Format, "widget-" + FileSlug(target.WidgetName), cols, all.Take(RecordsCap).ToList(), note);
        }

        private static string FileSlug(string name)
        {
            var s = Regex.Replace(name ?? "", "[^A-Za-z0-9]+", "-").Trim('-');
            return (s.Length == 0 ? "data" : s.Length > 40 ? s[..40] : s).ToLowerInvariant();
        }

        private FileContentResult FileOf(string format, string name, List<string> columns, List<List<object?>> rows, string? note)
        {
            Response.Headers["Cache-Control"] = "no-store";
            if (format == "csv")
            {
                var sb = new StringBuilder();
                if (note != null) sb.Append("# ").Append(note).Append("\r\n");
                sb.Append(string.Join(",", columns.Select(Csv))).Append("\r\n");
                foreach (var r in rows) sb.Append(string.Join(",", columns.Select((_, i) => Csv(r.ElementAtOrDefault(i))))).Append("\r\n");
                return File(new UTF8Encoding(false).GetBytes(sb.ToString()), "text/csv; charset=utf-8", name + ".csv");
            }
            return File(Xlsx(columns, rows, note), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
        }

        private static string CellText(object? v) => v switch
        {
            null => "",
            double dv => dv.ToString("R", CultureInfo.InvariantCulture),
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            JsonElement j => j.ToString(),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString() ?? "",
        };

        /// <summary>One CSV cell: quoted when needed; text that a spreadsheet would run as a formula is made plain text.</summary>
        private static string Csv(object? v)
        {
            var text = CellText(v);
            if (v is string && text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
            return text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
        }

        private static byte[] Xlsx(List<string> columns, List<List<object?>> rows, string? note)
        {
            using var ms = new MemoryStream();
            using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
            {
                var wb = doc.AddWorkbookPart();
                wb.Workbook = new Workbook();
                var sheets = wb.Workbook.AppendChild(new Sheets());
                static string Letter(int n) { var s = ""; for (; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s; return s; }
                Cell Str(string reference, string text) => new() { CellReference = reference, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }) };

                var ws = wb.AddNewPart<WorksheetPart>();
                var data = new SheetData();
                ws.Worksheet = new Worksheet(data);
                var head = new Row { RowIndex = 1 };
                for (var c = 0; c < columns.Count; c++) head.Append(Str(Letter(c + 1) + "1", columns[c]));
                data.Append(head);
                for (var r = 0; r < rows.Count; r++)
                {
                    var row = new Row { RowIndex = (uint)r + 2 };
                    for (var c = 0; c < columns.Count; c++)
                    {
                        var v = rows[r].ElementAtOrDefault(c);
                        var reference = Letter(c + 1) + (r + 2);
                        if (v == null) continue;
                        if (WidgetDrillSql.ToNumber(v) is { } n && v is not string)
                            row.Append(new Cell { CellReference = reference, DataType = CellValues.Number, CellValue = new CellValue(n.ToString("R", CultureInfo.InvariantCulture)) });
                        else row.Append(Str(reference, CellText(v)));
                    }
                    data.Append(row);
                }
                sheets.Append(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = "Data" });
                if (note != null)
                {
                    var ns = wb.AddNewPart<WorksheetPart>();
                    ns.Worksheet = new Worksheet(new SheetData(new Row(Str("A1", note)) { RowIndex = 1 }));
                    sheets.Append(new Sheet { Id = wb.GetIdOfPart(ns), SheetId = 2, Name = "Note" });
                }
                wb.Workbook.Save();
            }
            return ms.ToArray();
        }
    }
}
