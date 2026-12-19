using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Wiki;

/// <summary>What a wiki page's data block stores: a reference to the source and how to show it. Never rows or values.</summary>
public sealed class WikiDataBlockPayload
{
    /// <summary>catalog table key (the same key as /repository/{key})</summary>
    public string? Table { get; set; }
    /// <summary>the data product the table was picked from (certification, product-level access); optional</summary>
    public long? Product { get; set; }
    /// <summary>kpi, chart or table</summary>
    public string? Display { get; set; }
}

/// <summary>
/// Live data blocks on wiki pages. Every call runs as the signed-in viewer with the existing table access guard and
/// product permissions: nobody else's rows, and no cached copy. A refusal returns a status and a plain message, never
/// rows, columns, counts or the source's name.
/// </summary>
public static class WikiDataBlocks
{
    /// <summary>At most this many rows come back (a table shows them all, a chart its first 20 points, a KPI the first value).</summary>
    public const int RowCap = 50;

    public static readonly HashSet<string> Displays = new(StringComparer.Ordinal) { "kpi", "chart", "table" };

    private static object Refused(string status, string message) => new { status, message };

    /// <summary>Reads a catalog table's first rows (limit + 1, to tell a cut result); null when the table is gone.</summary>
    public delegate Task<(string Name, ValuePulse.Backend.Models.API.Query.QueryResultTable Result)?> ReadRows(string tableKey, int limit);

    public static async Task<object> RunAsync(AppDbContext db, IResourceAccessEvaluator access, ITableAccessGuard tables, ReadRows readRows, Func<string, Task<bool>> tableExists,
        ClaimsPrincipal user, long companyId, WikiDataBlockPayload p, CancellationToken ct)
    {
        if (!Displays.Contains(p.Display ?? "")) throw new WorkIq.WorkIqException(400, "Display must be kpi, chart or table.");

        string? certification = null, name = null;
        var table = (p.Table ?? "").Trim();
        if (table.StartsWith("Table/", StringComparison.OrdinalIgnoreCase)) table = table[6..];

        if (p.Product is > 0)
        {
            var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.Product && x.CompanyId == companyId, ct);
            if (product == null) return Refused("deleted", "The data source of this block was deleted.");
            if (!await access.HasProductPermissionAsync(product.Id, "productDetailsRead", user, ct))
                return Refused("no-access", "You don't have access to the data behind this block.");
            certification = product.Certification?.Status;
            name = product.Name;
            if (table.Length == 0 && !string.IsNullOrEmpty(product.RepositoryId)) table = product.RepositoryId.Replace("Table/", "");
        }
        if (table.Length == 0) return Refused("deleted", "The data source of this block was deleted.");

        // a table that left the catalog is "deleted" (a missing table also has no grant, which would read as "no access")
        if (!await tableExists(table)) return Refused("deleted", "The data source of this block was deleted.");

        // the viewer's own right to read rows of this table (role, table grants, data products that protect it)
        if (await tables.DenyReasonAsync(table, "repositoryQuery", user, ct) != null)
            return Refused("no-access", "You don't have access to the data behind this block.");

        var read = await readRows(table, RowCap);
        if (read == null) return Refused("deleted", "The data source of this block was deleted.");
        var (tableName, result) = read.Value;
        var rows = result.Rows ?? new();
        var truncated = rows.Count > RowCap;
        return new
        {
            status = "ok",
            title = name ?? tableName,
            table,
            product = p.Product,
            certification = certification ?? "none",
            asOf = DateTime.UtcNow,
            columns = result.Columns.Select(c => new { name = c.Name, type = c.Type }),
            rows = rows.Take(RowCap),
            truncated,
            rowCap = RowCap,
            explorer = $"/explorer?from=repository&entity={Uri.EscapeDataString(table)}",
        };
    }
}
