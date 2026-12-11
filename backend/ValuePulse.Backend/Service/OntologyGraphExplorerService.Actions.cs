using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Ontology actions on the data: read one row's current values and write new ones to the source. Statements are built
    /// here from validated columns and typed literals (never from user text). Tables a source can't update (BigLake Iceberg
    /// read through BigQuery) are written through a composable engine (Trino) on the same Iceberg catalog.
    /// </summary>
    public partial class OntologyGraphExplorerService
    {
        public sealed record ActionTarget(ConnectionDB Connection, string Dialect, string TableId, string TableName, IReadOnlyList<ColumnVertex> Columns, string KeyColumn);

        // one per request scope: an automation proposing an action on 20 rows resolves the table and key column once
        private string _actionProductId;
        private readonly Dictionary<string, ActionTarget> _actionTargets = new(StringComparer.Ordinal);

        public async Task<ActionTarget> ActionTargetAsync(string productId, string entityId, string keyColumn)
        {
            _actionProductId = productId;
            var cacheKey = $"{productId}|{entityId}|{keyColumn}|{EngineKey}";
            if (_actionTargets.TryGetValue(cacheKey, out var cached)) return cached;
            var t = await ResolveActionTargetAsync(productId, entityId, keyColumn);
            _actionTargets[cacheKey] = t;
            return t;
        }

        private async Task<ActionTarget> ResolveActionTargetAsync(string productId, string entityId, string keyColumn)
        {
            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            var entity = ontology?.Content?.Entities?.FirstOrDefault(e => e.Id == entityId)
                         ?? throw new InvalidOperationException("The action's entity is no longer in the ontology.");
            var tableId = entity.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                          ?? throw new InvalidOperationException($"{entity.Name} is not mapped to a table.");
            var connection = await GetProductConnectionAsync(productId) ?? throw new InvalidOperationException("The product has no data connection.");
            var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
            var tableName = await ResolveTableNameAsync(tableId, view);
            var cols = await SafeGetColumnsForTableAsync(tableId) ?? new List<ColumnVertex>();
            var dialect = GetDialect(connection);
            var key = !string.IsNullOrWhiteSpace(keyColumn) ? cols.FirstOrDefault(c => string.Equals(c.Name, keyColumn, StringComparison.OrdinalIgnoreCase))?.Name
                      : cols.FirstOrDefault(c => c.IsPrimaryKey)?.Name;
            if (key == null && string.IsNullOrWhiteSpace(keyColumn))
            {
                // tables without declared keys (Iceberg, most lakehouse tables): the first identifier-like column whose values
                // are unique in the data (tail_number, not carrier_code)
                var baseName = tableName.Split('.').Last().Trim('`', '"', '[', ']');
                var candidates = cols.Where(c => IdentifierLike(c.Name))
                    .OrderBy(c => string.Equals(c.Name, baseName + "_id", StringComparison.OrdinalIgnoreCase) ? 0 : c.Name.StartsWith(baseName, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                    .Take(6).ToList();
                foreach (var c in candidates)
                {
                    var q = QuoteIdentifier(c.Name, dialect);
                    var res = await ExecuteRawSqlAsync(connection, $"SELECT COUNT(*) AS n, COUNT(DISTINCT {q}) AS d FROM {QuoteIdentifier(tableName, dialect)}", dialect, 1, 0);
                    var row = res?.Output?.Rows?.Data?.FirstOrDefault();
                    if (row != null && row.Count >= 2 && row[0]?.ToString() == row[1]?.ToString() && row[0]?.ToString() != "0") { key = c.Name; break; }
                }
            }
            if (key == null) throw new InvalidOperationException($"{entity.Name} has no column that identifies one row; set the action's key column.");
            return new ActionTarget(connection, dialect, tableId, tableName, cols, key);
        }

        /// <summary>The row's current values of <paramref name="columns"/> (null when the row doesn't exist).</summary>
        public async Task<Dictionary<string, object>> ReadActionRowAsync(ActionTarget t, string keyValue, IEnumerable<string> columns)
        {
            var cols = columns.Prepend(t.KeyColumn).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var sql = BuildSelect(t.Dialect, t.TableName, cols, 2, 0, $"{QuoteIdentifier(t.KeyColumn, t.Dialect)} = {ActionLiteral(t, t.KeyColumn, keyValue, t.Dialect)}");
            var res = await ExecuteRawSqlAsync(t.Connection, sql, t.Dialect, 2, 0);
            var data = res?.Output?.Rows?.Data;
            if (data == null || data.Count == 0) return null;
            if (data.Count > 1) throw new InvalidOperationException($"{t.KeyColumn} = {keyValue} matches more than one row, so it can't identify the row to change.");
            var names = res.Output.Columns.Data.Select(c => c.Name).ToList();
            return names.Select((n, i) => (n, v: data[0][i])).ToDictionary(x => x.n, x => x.v is DBNull ? null : x.v, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Writes <paramref name="values"/> to the row; returns the statement that ran and where.</summary>
        public async Task<(string Sql, string Via)> ApplyActionAsync(ActionTarget t, string keyValue, IReadOnlyDictionary<string, string> values, CancellationToken ct)
        {
            var parts = t.TableName.Split('.');
            // BigQuery reads BigLake Iceberg (project.catalog.namespace.table) but can't update it: write through an engine
            if (t.Dialect == "bigquery" && parts.Length == 4)
            {
                var engines = _services.GetRequiredService<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>();
                var writable = (await engines.WritableForTableAsync(t.TableId, ct)).OrderBy(e => e.Type == "trino" ? 0 : e.Type == "spark" ? 1 : 2).FirstOrDefault()
                               ?? throw new InvalidOperationException("This table is a BigLake Iceberg table that BigQuery can't update, and no composable engine with a catalog for it is registered.");
                var target = writable.Type == "spark" ? "spark" : "trino";
                string Qe(string n) => target == "spark" ? $"`{n}`" : $"\"{n.Replace("\"", "\"\"")}\"";
                var set = string.Join(", ", values.Select(kv => $"{Qe(kv.Key)} = {ActionLiteral(t, kv.Key, kv.Value, target)}"));
                var sql = $"UPDATE {writable.Catalog}.{Qe(writable.Namespace)}.{Qe(parts[3])} SET {set} WHERE {Qe(t.KeyColumn)} = {ActionLiteral(t, t.KeyColumn, keyValue, target)}";
                await engines.ExecuteStatementsAsync(writable.Key, t.TableId, new[] { sql }, ct);
                DataChangedForTable(t.TableId);
                return (sql, $"{writable.Name} on the Iceberg table");
            }
            var src = string.Join(", ", values.Select(kv => $"{QuoteIdentifier(kv.Key, t.Dialect)} = {ActionLiteral(t, kv.Key, kv.Value, t.Dialect)}"));
            var stmt = $"UPDATE {QuoteIdentifier(t.TableName, t.Dialect)} SET {src} WHERE {QuoteIdentifier(t.KeyColumn, t.Dialect)} = {ActionLiteral(t, t.KeyColumn, keyValue, t.Dialect)}";
            await _services.GetRequiredService<ValuePulse.Backend.API.Services.Data.WriteBackService>().ExecuteAsync(t.Connection, stmt, ct);
            DataChangedForTable(t.TableId);
            return (stmt, t.Connection.Name);
        }

        /// <summary>Remembered answers about the products reading this table are now stale.</summary>
        private void DataChangedForTable(string tableId)
        {
            if (_actionProductId != null) DataChanged(_actionProductId);
        }

        /// <summary>A typed literal for a column's value (null for an empty value).</summary>
        private static string ActionLiteral(ActionTarget t, string column, string value, string target)
        {
            if (value == null) return "NULL";
            var type = t.Columns.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase))?.DataType;
            if (IsNumericType(type))
                return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString(CultureInfo.InvariantCulture)
                    : throw new InvalidOperationException($"{column} needs a number.");
            var kind = TemporalKind(type);
            if (kind != null)
            {
                if (!TryDay(value, out _)) throw new InvalidOperationException($"{column} needs a date.");
                return target is "trino" or "spark" ? (kind == "date" ? $"DATE '{DateTime.Parse(value, CultureInfo.InvariantCulture):yyyy-MM-dd}'" : $"TIMESTAMP '{DateTime.Parse(value, CultureInfo.InvariantCulture):yyyy-MM-dd HH:mm:ss}'")
                    : TemporalLiteral(value, kind, target);
            }
            return "'" + value.Replace("'", "''") + "'";
        }
    }
}
