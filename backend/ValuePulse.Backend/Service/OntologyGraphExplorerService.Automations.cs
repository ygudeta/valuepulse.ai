using System.Globalization;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Ontology automations read one number from an entity's table ("count of Flights cancelled for weather today") and
    /// a few of the rows behind it. The statement is built from validated columns, a fixed list of aggregates and typed
    /// literals (never from user text) and runs on the product's source like every other ontology read.
    /// </summary>
    public partial class OntologyGraphExplorerService
    {
        public sealed record AutomationTarget(ConnectionDB Connection, string Dialect, string TableId, string TableName, IReadOnlyList<ColumnVertex> Columns, BusinessEntity Entity, string ProductId = "");

        /// <summary>The filter column that stands for a computed property: "computed:At risk" = true.</summary>
        public const string ComputedPrefix = "computed:";

        public sealed record AutomationEvaluation(double Value, long Rows, string Sql, List<Dictionary<string, object>> Sample, HashSet<string> Hidden);

        public static readonly string[] AutomationMeasures = { "count", "sum", "avg", "min", "max", "count_distinct" };

        public async Task<AutomationTarget> AutomationTargetAsync(string productId, string entityId)
        {
            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            var entity = ontology?.Content?.Entities?.FirstOrDefault(e => e.Id == entityId)
                         ?? throw new InvalidOperationException("The automation's entity is no longer in the ontology.");
            var tableId = entity.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                          ?? throw new InvalidOperationException($"{entity.Name} is not mapped to a table.");
            var connection = await GetProductConnectionAsync(productId) ?? throw new InvalidOperationException("The product has no data connection.");
            var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
            var tableName = await ResolveTableNameAsync(tableId, view);
            var cols = await SafeGetColumnsForTableAsync(tableId) ?? new List<ColumnVertex>();
            return new AutomationTarget(connection, GetDialect(connection), tableId, tableName, cols, entity, productId);
        }

        /// <summary>The aggregate over the rows that match, the matching row count and up to <paramref name="sampleSize"/> rows.</summary>
        public async Task<AutomationEvaluation> EvaluateAutomationAsync(AutomationTarget t, List<(RowFilter F, ColumnVertex Col)> filters,
            string measure, string column, IReadOnlyList<string> sampleColumns, int sampleSize)
        {
            if (filters.Any(f => f.F.Column.StartsWith(ComputedPrefix, StringComparison.OrdinalIgnoreCase)))
                return await EvaluateWithComputedAsync(t, filters, measure, column, sampleColumns, sampleSize);
            var where = RowFilters.Where(filters, t.Dialect);
            var tbl = QuoteIdentifier(t.TableName, t.Dialect);
            var agg = AggregateSql(measure, column, t);
            var sql = $"SELECT {agg} AS v, COUNT(*) AS n FROM {tbl}{(where == null ? "" : " WHERE " + where)}";
            var res = await ExecuteRawSqlAsync(t.Connection, sql, t.Dialect, 1, 0);
            var row = res?.Output?.Rows?.Data?.FirstOrDefault();
            var value = row?.Count > 0 ? Number(row[0]) : 0;
            var rows = row?.Count > 1 ? (long)Number(row[1]) : 0;

            var sample = new List<Dictionary<string, object>>();
            if (sampleSize > 0 && rows > 0 && sampleColumns.Count > 0)
            {
                var sampleSql = BuildSelect(t.Dialect, t.TableName, sampleColumns.ToList(), sampleSize, 0, where);
                var sres = await ExecuteRawSqlAsync(t.Connection, sampleSql, t.Dialect, sampleSize, 0);
                var names = sres?.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new();
                foreach (var r in sres?.Output?.Rows?.Data ?? new())
                    sample.Add(names.Select((n, i) => (n, v: i < r.Count ? r[i] : null)).ToDictionary(x => x.n, x => x.v is DBNull ? null : x.v, StringComparer.OrdinalIgnoreCase));
            }
            // what a reader who isn't an owner may not see (alerts go to people who may not be owners): fail closed
            var wasOwner = _viewerIsOwner;
            _viewerIsOwner = false;
            var hidden = HiddenColumns(t.Entity, t.Columns);
            _viewerIsOwner = wasOwner;
            return new AutomationEvaluation(value, rows, sql, sample, hidden);
        }

        /// <summary>
        /// The same read when a condition is a computed property: it is compiled the same way as in the Data tab, so the rows
        /// that fire are the rows the Data tab shows as true. Runs as the viewer (the person who set it up, for a schedule), so
        /// an input that person can't see counts as unknown.
        /// </summary>
        private async Task<AutomationEvaluation> EvaluateWithComputedAsync(AutomationTarget t, List<(RowFilter F, ColumnVertex Col)> filters,
            string measure, string column, IReadOnlyList<string> sampleColumns, int sampleSize)
        {
            var computed = filters.Where(f => f.F.Column.StartsWith(ComputedPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var plain = filters.Except(computed).ToList();
            var (all, rels, _) = await ExploreOntologyAsync(t.ProductId);
            var entity = all.FirstOrDefault(e => e.Id == t.Entity.Id) ?? throw new InvalidOperationException("The automation's entity is no longer in the ontology.");
            var c = await ExploreCtxAsync(t.ProductId, entity, t.Connection);
            var parts = new List<string>();
            var basic = RowFilters.Where(plain, t.Dialect);
            if (basic != null) parts.Add(basic);
            var wanted = computed.Select(f => new ExploreComputedFilter { Name = f.F.Column[ComputedPrefix.Length..], Value = !string.Equals(f.F.Values.FirstOrDefault(), "false", StringComparison.OrdinalIgnoreCase) }).ToList();
            try { parts.Add("(" + await ComputedWhereAsync(t.ProductId, c, wanted, all, rels) + ")"); }
            catch (ExploreException ex) { throw new InvalidOperationException(ex.Message); }
            var where = " WHERE " + string.Join(" AND ", parts);
            var agg = AggregateSql(measure, column, t);
            var sql = $"SELECT {agg} AS v, COUNT(*) AS n FROM {c.From}{where}";
            var res = await ExecuteRawSqlAsync(t.Connection, sql, t.Dialect, 1, 0);
            var row = res?.Output?.Rows?.Data?.FirstOrDefault();
            var value = row?.Count > 0 ? Number(row[0]) : 0;
            var rows = row?.Count > 1 ? (long)Number(row[1]) : 0;
            var sample = new List<Dictionary<string, object>>();
            if (sampleSize > 0 && rows > 0 && sampleColumns.Count > 0)
            {
                var cols = string.Join(", ", sampleColumns.Select(s => $"r.{QuoteIdentifier(s, t.Dialect)}"));
                var sres = await ExecuteRawSqlAsync(t.Connection, ExplorePage(c, cols, where, "", sampleSize, 0), t.Dialect, sampleSize, 0);
                foreach (var r in sres?.Output?.Rows?.Data ?? new())
                    sample.Add(sampleColumns.Select((n, i) => (n, v: i < r.Count ? r[i] : null)).ToDictionary(x => x.n, x => x.v is DBNull ? null : x.v, StringComparer.OrdinalIgnoreCase));
            }
            var wasOwner = _viewerIsOwner;
            _viewerIsOwner = false;
            var hidden = HiddenColumns(t.Entity, t.Columns);
            _viewerIsOwner = wasOwner;
            return new AutomationEvaluation(value, rows, sql, sample, hidden);
        }

        private static string AggregateSql(string measure, string column, AutomationTarget t)
        {
            if (measure == "count") return "COUNT(*)";
            var col = t.Columns.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase))
                      ?? throw new InvalidOperationException($"{t.Entity.Name} has no column {column}.");
            var q = QuoteIdentifier(col.Name, t.Dialect);
            if (measure == "count_distinct") return $"COUNT(DISTINCT {q})";
            if (!IsNumericType(col.DataType) && measure is "sum" or "avg")
                throw new InvalidOperationException($"{col.Name} isn't a number, so it can't be summed or averaged.");
            return measure switch
            {
                "sum" => $"SUM({q})",
                "avg" => $"AVG({q})",
                "min" => $"MIN({q})",
                "max" => $"MAX({q})",
                _ => throw new InvalidOperationException($"Unknown measure {measure}."),
            };
        }

        private static double Number(object v) => v switch
        {
            null or DBNull => 0,
            double d => d,
            float f => f,
            decimal m => (double)m,
            long l => l,
            int i => i,
            DateTime dt => dt.ToOADate(),
            _ => double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0,
        };
    }
}
