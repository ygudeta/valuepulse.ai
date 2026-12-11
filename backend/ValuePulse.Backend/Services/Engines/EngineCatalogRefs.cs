using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Engines;

/// <summary>
/// Cross-platform queries on a composable engine: which of an engine's catalogs a statement names
/// (<c>dbx_acme_iceberg.sales.orders JOIN sf_valuepulse_dev_v1.acme_sales.customers</c>), and how an engine table
/// (catalog.namespace.table) maps back to the table ValuePulse registered for the catalog's source (connection +
/// database + schema + name), so each one is checked like the table itself.
/// </summary>
public static class EngineCatalogRefs
{
    /// <summary>String literals and comments, which never name a table (blanked before scanning).</summary>
    private static readonly Regex NotCode = new(@"'(?:[^']|'')*'|--[^\n]*|/\*[\s\S]*?\*/", RegexOptions.Compiled);

    /// <summary>The statement without string literals and comments (same length is not kept; only for scanning).</summary>
    public static string Code(string sql) => NotCode.Replace(sql ?? "", " ");

    /// <summary>
    /// The engine catalogs the statement names as the first part of a qualified name (<c>catalog.namespace…</c>,
    /// optionally quoted), in order of first use. Not inside strings or comments, not after another qualifier.
    /// </summary>
    public static List<EngineCatalog> Referenced(string sql, IEnumerable<EngineCatalog> catalogs)
    {
        var code = Code(sql);
        var found = new List<(int At, EngineCatalog Catalog)>();
        foreach (var c in catalogs.Where(c => !string.IsNullOrWhiteSpace(c.Name)))
        {
            var m = Regex.Match(code, $@"(?<![\w.$""`\]])([""`]?){Regex.Escape(c.Name)}\1\s*\.\s*(?=[""`]?[A-Za-z_])", RegexOptions.IgnoreCase);
            if (m.Success) found.Add((m.Index, c));
        }
        return found.OrderBy(f => f.At).Select(f => f.Catalog).DistinctBy(c => c.Name.ToLowerInvariant()).ToList();
    }

    /// <summary>
    /// A statement is a cross-catalog one (written in the engine's dialect, catalogs attached as named) when it names
    /// more than one catalog, or a catalog that doesn't serve the table the query was opened on.
    /// </summary>
    public static bool IsCrossCatalog(IReadOnlyCollection<EngineCatalog> referenced, IReadOnlyCollection<EngineCatalog> serving) =>
        referenced.Count > 1 || referenced.Any(r => !serving.Any(s => string.Equals(s.Name, r.Name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>A dotted name in lower-case parts, quotes removed.</summary>
    public static string[] NameParts(string? full) =>
        (full ?? "").Split('.').Select(p => p.Trim().Trim('"', '`', '[', ']').ToLowerInvariant()).Where(p => p.Length > 0).ToArray();

    /// <summary>BigLake warehouse bl://projects/P/catalogs/C → (P, C).</summary>
    public static (string Project, string Catalog)? BigLake(string? warehouse)
    {
        var m = Regex.Match(warehouse ?? "", @"^bl://projects/([^/]+)/catalogs/([^/]+)$", RegexOptions.IgnoreCase);
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : null;
    }

    /// <summary>
    /// How the source registers engine table <c>catalog.ns.table</c> in ValuePulse (lower-case name parts): Databricks
    /// <c>warehouse.ns.table</c> (warehouse = Unity catalog), Snowflake <c>DATABASE.NS.TABLE</c>, BigLake
    /// <c>project.catalog.ns.table</c>.
    /// </summary>
    public static string[] RegisteredParts(EngineCatalog c, string ns, string table)
    {
        var bl = BigLake(c.Warehouse);
        var head = bl is { } b ? new[] { b.Project, b.Catalog } : new[] { c.Warehouse };
        return head.Concat(new[] { ns, table }).Select(p => p.Trim().Trim('"', '`').ToLowerInvariant()).ToArray();
    }

    /// <summary>True when the registered table name (its full name) is engine table <c>catalog.ns.table</c>.</summary>
    public static bool IsRegisteredAs(string? registeredFullName, EngineCatalog c, string ns, string table)
    {
        var have = NameParts(registeredFullName);
        var want = RegisteredParts(c, ns, table);
        return have.Length >= want.Length && have[^want.Length..].SequenceEqual(want);
    }

    /// <summary>The engine name (namespace, table) of a registered table when the catalog serves it; null otherwise.</summary>
    public static (string Namespace, string Table)? EngineName(EngineCatalog c, string? registeredFullName)
    {
        var parts = (registeredFullName ?? "").Split('.').Select(p => p.Trim().Trim('"', '`')).Where(p => p.Length > 0).ToArray();
        var head = BigLake(c.Warehouse) is { } b ? new[] { b.Project, b.Catalog } : new[] { c.Warehouse };
        if (parts.Length < head.Length + 2) return null;
        var at = parts.Length - head.Length - 2;
        for (var i = 0; i < head.Length; i++)
            if (!string.Equals(parts[at + i], head[i], StringComparison.OrdinalIgnoreCase)) return null;
        return (parts[^2], parts[^1]);
    }

    /// <summary>
    /// Connections that reach the same catalog: the same platform and the same Databricks workspace host, Snowflake
    /// account or Google project (a catalog registered on one connection serves every connection to it).
    /// </summary>
    public static string SourceKey(ConnectionDB c) => (c.PlatformName ?? "").ToLowerInvariant() switch
    {
        "databricks" => "databricks:" + (c.Resource?.Host ?? "").Replace("https://", "").TrimEnd('/').ToLowerInvariant(),
        "snowflake" => "snowflake:" + (c.Resource?.Account ?? "").ToLowerInvariant(),
        "bigquery" or "gcs" => "google:" + (c.Resource?.Project ?? "").ToLowerInvariant(),
        _ => "conn:" + c.Id,
    };

    /// <summary>Applies <paramref name="map"/> to the code only: string literals and comments are kept as they are.</summary>
    public static string MapCode(string sql, Func<string, string> map)
    {
        var sb = new System.Text.StringBuilder();
        var at = 0;
        foreach (Match m in NotCode.Matches(sql ?? ""))
        {
            sb.Append(map(sql![at..m.Index])).Append(m.Value);
            at = m.Index + m.Length;
        }
        return sb.Append(map((sql ?? "")[at..])).ToString();
    }

    /// <summary>
    /// Snowflake semantics for Horizon catalogs on Spark and DuckDB: an unquoted name is upper-case in Snowflake
    /// (<c>sf.acme_sales.customers</c> is <c>ACME_SALES.CUSTOMERS</c>), but those engines look names up as written.
    /// Quoted names are left alone. (Trino matches Horizon names case-insensitively.)
    /// </summary>
    public static string SnowflakeNames(string sql, IEnumerable<EngineCatalog> catalogs)
    {
        foreach (var c in catalogs.Where(c => c.Kind == "snowflake-horizon"))
        {
            var re = new Regex($@"(?<![\w.$""`\]])(""?{Regex.Escape(c.Name)}""?)\s*\.\s*([A-Za-z_][\w$]*)(?:\s*\.\s*([A-Za-z_][\w$]*))?(?![\w$""`])", RegexOptions.IgnoreCase);
            sql = MapCode(sql, code => re.Replace(code, m =>
                m.Groups[3].Success
                    ? $"{m.Groups[1].Value}.{m.Groups[2].Value.ToUpperInvariant()}.{m.Groups[3].Value.ToUpperInvariant()}"
                    : $"{m.Groups[1].Value}.{m.Groups[2].Value.ToUpperInvariant()}"));
        }
        return sql;
    }

    /// <summary>"Databricks" / "Snowflake" / "BigQuery" for messages and headers.</summary>
    public static string PlatformLabel(string? kind) => kind switch
    {
        "unity" => "Databricks", "snowflake-horizon" => "Snowflake", "biglake" => "BigQuery", _ => kind ?? "",
    };
}
