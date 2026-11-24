using ValuePulse.Backend.Connectors.SqLGlot;
using DtoColumn = ValuePulse.Backend.Models.Graph.DTO.ColumnInfo;
using DtoTable = ValuePulse.Backend.Models.Graph.DTO.TableInfo;
using ValuePulse.Backend.Models.Graph.DTO;

namespace ValuePulse.Backend.Repository.Helper;

/// <summary>
/// Column-level lineage for warehouses that only give table lineage (Snowflake without ACCOUNT_USAGE, BigQuery job
/// history): the statements that built a table (CREATE … AS SELECT, INSERT … SELECT, a view's DDL) are parsed by SQLGlot,
/// which maps every output column to the source table columns it is computed from. The most recent statement that
/// builds this table wins. Short source names (CUSTOMERS) are resolved against the table's known upstream tables.
/// </summary>
public static class SqlColumnLineage
{
    public static async Task<List<ColumnLineageEntry>> ForTableAsync(SqlGlotClient glot, IEnumerable<string?> statements, string dialect,
        string catalog, string schema, string table, IEnumerable<LineageTableReference>? upstreams, CancellationToken ct)
    {
        var known = (upstreams ?? Enumerable.Empty<LineageTableReference>()).Select(u => u.TableInfo).Where(t => t?.Name != null).ToList();
        foreach (var sql in statements.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(20))
        {
            ValuePulse.Backend.Connectors.SqLGlot.ColumnLineageResponse r;
            try { r = await glot.ColumnLineageAsync(sql!, dialect, ct); }
            catch { continue; }
            if (r == null || !string.IsNullOrEmpty(r.Error) || r.Columns.Count == 0) continue;
            // only a statement that builds this very table (a plain SELECT has no target and is skipped)
            var target = r.Target?.Split('.').LastOrDefault();
            if (target == null || !string.Equals(target.Trim('`', '"', '[', ']'), table, StringComparison.OrdinalIgnoreCase)) continue;

            var entries = new List<ColumnLineageEntry>();
            foreach (var c in r.Columns)
                foreach (var s in c.Sources)
                    entries.Add(new ColumnLineageEntry
                    {
                        SourceColumn = new DtoColumn { Name = s.Column, TableInfo = Resolve(s.Table, catalog, schema, known) },
                        TargetColumn = new DtoColumn { Name = c.Column, TableInfo = new DtoTable { CatalogName = catalog, SchemaName = schema, Name = table } },
                        Direction = "upstream",
                        EntityType = "TABLE",
                        LastSeen = DateTime.UtcNow.ToString("o"),
                    });
            if (entries.Count > 0) return entries;
        }
        return new List<ColumnLineageEntry>();
    }

    private static DtoTable Resolve(string name, string catalog, string schema, List<DtoTable> known)
    {
        var parts = name.Split('.');
        var t = parts[^1];
        var match = known.FirstOrDefault(k => string.Equals(k.Name, t, StringComparison.OrdinalIgnoreCase)
            && (parts.Length < 2 || string.Equals(k.SchemaName, parts[^2], StringComparison.OrdinalIgnoreCase)));
        if (match != null) return new DtoTable { CatalogName = match.CatalogName, SchemaName = match.SchemaName, Name = match.Name };
        return new DtoTable
        {
            CatalogName = parts.Length >= 3 ? parts[^3] : catalog,
            SchemaName = parts.Length >= 2 ? parts[^2] : schema,
            Name = t,
        };
    }
}
