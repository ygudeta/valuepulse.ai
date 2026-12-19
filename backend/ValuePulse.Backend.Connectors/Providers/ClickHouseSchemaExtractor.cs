using System.Data.Common;
using ClickHouse.Client.ADO;

namespace DatabaseSchemaExtractor
{
    /// <summary>
    /// Reads tables, columns, sizes and the primary key of one ClickHouse database from system.tables / system.columns.
    /// Read-only: it only SELECTs. ClickHouse has no foreign keys, so the only constraint reported is PRIMARY KEY.
    /// </summary>
    public class ClickHouseSchemaExtractor : IDisposable
    {
        private readonly ClickHouseConnection _connection;
        private readonly string _databaseName;

        public ClickHouseSchemaExtractor(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString)) throw new ArgumentNullException(nameof(connectionString));
            _connection = new ClickHouseConnection(connectionString);
            _connection.Open();
            _databaseName = _connection.Database;
        }

        /// <summary>A ClickHouse string literal: backslash and single quote escaped, so a name can't end the literal.</summary>
        public static string Lit(string? value) => "'" + (value ?? "").Replace("\\", "\\\\").Replace("'", "\\'") + "'";

        private async Task<List<Dictionary<string, object?>>> QueryAsync(string sql)
        {
            var rows = new List<Dictionary<string, object?>>();
            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }

        public async Task<string> GetServerVersionAsync() => _connection.ServerVersion ?? "";

        public async Task<List<string>> GetTablesAsync()
        {
            var rows = await QueryAsync($"SELECT name FROM system.tables WHERE database = {Lit(_databaseName)} AND engine NOT IN ('View','MaterializedView','LiveView','WindowView') AND NOT is_temporary ORDER BY name");
            return rows.Select(r => r["name"]?.ToString() ?? "").Where(n => n.Length > 0).ToList();
        }

        public async Task<List<ColumnInfo>> GetColumnsAsync(string tableName)
        {
            var rows = await QueryAsync(
                "SELECT name, type, position, default_expression, numeric_precision, numeric_scale, is_in_primary_key " +
                $"FROM system.columns WHERE database = {Lit(_databaseName)} AND table = {Lit(tableName)} ORDER BY position");
            var columns = new List<ColumnInfo>();
            foreach (var r in rows)
            {
                var full = r["type"]?.ToString() ?? "";
                var (baseType, nullable) = ValuePulse.Backend.Connectors.Providers.ColumnTypeNotes.ClickHouseBase(full);
                columns.Add(new ColumnInfo
                {
                    ColumnName = r["name"]?.ToString(),
                    OrdinalPosition = Convert.ToInt32(r["position"] ?? 0),
                    // the full type is kept (Nullable(Decimal(12, 2)), Array(String)) so scale, nullability and arrays stay visible
                    DataType = full,
                    ColumnType = full,
                    IsNullable = nullable ? "YES" : "NO",
                    ColumnDefault = r["default_expression"]?.ToString(),
                    NumericPrecision = r["numeric_precision"] == null ? null : Convert.ToInt32(r["numeric_precision"]),
                    NumericScale = r["numeric_scale"] == null ? null : Convert.ToInt32(r["numeric_scale"]),
                    ExtraInfo = baseType,
                });
            }
            return columns;
        }

        public async Task<TableMetrics?> GetTableMetricsAsync(string tableName)
        {
            var rows = await QueryAsync(
                "SELECT total_rows, total_bytes, metadata_modification_time " +
                $"FROM system.tables WHERE database = {Lit(_databaseName)} AND name = {Lit(tableName)}");
            if (rows.Count == 0) return null;
            var r = rows[0];
            return new TableMetrics
            {
                TableRows = r["total_rows"] == null ? null : Convert.ToInt64(r["total_rows"]),
                DataLength = r["total_bytes"] == null ? null : Convert.ToInt64(r["total_bytes"]),
                UpdateTime = r["metadata_modification_time"] == null ? null : Convert.ToDateTime(r["metadata_modification_time"]),
            };
        }

        public async Task<Dictionary<string, List<ConstraintInfo>>> GetConstraintsAsync(string tableName)
        {
            var rows = await QueryAsync(
                $"SELECT name FROM system.columns WHERE database = {Lit(_databaseName)} AND table = {Lit(tableName)} AND is_in_primary_key = 1 ORDER BY position");
            var result = new Dictionary<string, List<ConstraintInfo>>();
            if (rows.Count == 0) return result;
            var pk = new ConstraintInfo { ConstraintName = "PRIMARY", ConstraintType = "PRIMARY KEY" };
            pk.Columns.AddRange(rows.Select(r => r["name"]?.ToString() ?? ""));
            result["PRIMARY KEY"] = new List<ConstraintInfo> { pk };
            return result;
        }

        public void Dispose() => _connection.Dispose();
    }
}
