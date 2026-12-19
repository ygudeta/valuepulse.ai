using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.SchemaDrift;

/// <summary>One thing that rests on a changed table or column. Type: table, view, data product, KPI, semantic model, board, document.</summary>
public sealed record ImpactItem(string Type, string Id, string Name, string? Route, string? Owner, string? Column, string Why);

/// <summary>The viewer's impact list. <see cref="Hidden"/> counts items they may not open (never named).</summary>
public sealed record ImpactResult(List<ImpactItem> Items, int Hidden, string Basis);

/// <summary>
/// What breaks if these columns of a table change. It uses the lineage and usage links that exist (views found in the source,
/// data products, KPIs and semantic models that name a column, boards, documents and pages built on the table), so it is based
/// on references found, not on full column lineage. Every item is checked against the asking person's own access.
/// </summary>
public sealed class SchemaImpactService
{
    public const string Basis = "Based on references found: views, KPIs and semantic models that name the column; data products, boards and documents built on the table. Not full column lineage.";

    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly ISemanticViewRepository _semantic;
    private readonly AssetLinksService _links;
    private readonly IResourceAccessEvaluator _access;
    private readonly ITableAccessGuard _tables;
    private readonly SchemaDriftService _drift;

    public SchemaImpactService(AppDbContext db, ArangoGraphService graph, ISemanticViewRepository semantic, AssetLinksService links,
        IResourceAccessEvaluator access, ITableAccessGuard tables, SchemaDriftService drift)
    { _db = db; _graph = graph; _semantic = semantic; _links = links; _access = access; _tables = tables; _drift = drift; }

    /// <summary>Does this text name the column as a whole word (case-insensitive)?</summary>
    public static bool Mentions(string? text, string column) =>
        !string.IsNullOrEmpty(text) && column.Length > 0 && Regex.IsMatch(text, @"(?<![A-Za-z0-9_])[""`]?" + Regex.Escape(column) + @"[""`]?(?![A-Za-z0-9_])", RegexOptions.IgnoreCase);

    /// <summary>The first of the columns that the text names, or null when it names none (every KPI counts when no column is asked about).</summary>
    public static string? FirstMentioned(IEnumerable<string?> texts, IReadOnlyCollection<string> columns) =>
        columns.FirstOrDefault(c => texts.Any(t => Mentions(t, c)));

    /// <summary>Data products the viewer may open are listed; the others are only counted, never named.</summary>
    public static (List<ImpactItem> Shown, int Hidden) OpenableProducts(IEnumerable<(string Id, string Name, string? Owner)> products, Func<string, bool> canOpen, string? viaText)
    {
        var shown = new List<ImpactItem>();
        var hidden = 0;
        foreach (var (id, name, owner) in products)
            if (canOpen(id)) shown.Add(new ImpactItem("data product", id, name, $"/products/{id}", owner, null, viaText ?? "built on this table"));
            else hidden++;
        return (shown, hidden);
    }

    /// <summary>Finishes a list for one viewer: one entry per item, and a count (never names) of what they may not open.
    /// A KPI is listed once by name: the same KPI is often stored more than once (versions, or reached through a view too).</summary>
    public static ImpactResult Finish(IEnumerable<ImpactItem> items, int hidden) =>
        new(items.GroupBy(i => (i.Type, i.Id)).Select(g => g.First())
            .GroupBy(i => i.Type == "KPI" ? "KPI\n" + i.Name.Trim().ToLowerInvariant() : i.Type + "\n#" + i.Id).Select(g => g.First())
            .OrderBy(i => i.Type).ThenBy(i => i.Name).ToList(), hidden, Basis);

    /// <summary>
    /// The impact of a set of changes, real or what-if, decided the same way for both: a change where nothing breaks has no
    /// impact, a dropped table puts the whole table in scope, otherwise the breaking columns.
    /// </summary>
    public async Task<ImpactResult> ForChangesAsync(long companyId, long userId, ClaimsPrincipal user, string tableKey, IReadOnlyCollection<SchemaChange> changes, CancellationToken ct)
    {
        var cols = SchemaDiff.ImpactColumns(changes);
        if (cols == null) return Finish(Array.Empty<ImpactItem>(), 0);
        return await ImpactAsync(companyId, userId, user, tableKey, cols, ct);
    }

    public async Task<ImpactResult> ImpactAsync(long companyId, long userId, ClaimsPrincipal user, string tableKey, IReadOnlyCollection<string> columns, CancellationToken ct)
    {
        tableKey = tableKey.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? tableKey[6..] : tableKey;
        var items = new List<ImpactItem>();
        var hidden = new UsageHidden();
        var table = await _graph.GetTableByIdAsync("Table/" + tableKey);
        var database = await _graph.GetDatabaseByTableIdAsync("Table/" + tableKey);
        long.TryParse(database?.ConnectionId, out var connectionId);
        var connection = connectionId > 0 ? await _db.Connections.AsNoTracking().Include(c => c.Owner).FirstOrDefaultAsync(c => c.Id == connectionId && c.CompanyId == companyId, ct) : null;
        var tableOwner = connection?.Owner?.Name;

        // the table itself and the views that read the changed columns
        var scope = new List<(string Key, string? ViaView, IReadOnlyCollection<string> Cols)> { (tableKey, null, columns) };
        if (connection != null && table != null)
        {
            try
            {
                var views = await _drift.ViewsOnAsync(connection, table.SchemaName ?? "public", table.Name, columns, ct);
                var graphTables = await _drift.GraphTablesAsync(connectionId, ct);
                foreach (var g in views.GroupBy(v => (v.Schema, v.Name)))
                {
                    var row = graphTables.FirstOrDefault(t => string.Equals(t.SchemaName, g.Key.Schema, StringComparison.OrdinalIgnoreCase) && string.Equals(t.Name, g.Key.Name, StringComparison.OrdinalIgnoreCase));
                    if (row == null || await _tables.DenyReasonAsync(row.Key, "repositoryDetailsRead", user, ct) != null) { hidden.Count++; continue; }
                    items.Add(new ImpactItem("view", row.Key, row.Name ?? g.Key.Name, $"/repository/{row.Key}", tableOwner, g.First().Column, $"reads {g.First().Column}"));
                    scope.Add((row.Key, row.Name, Array.Empty<string>()));
                }
            }
            catch (Exception) { /* views can't be read from this source: the other kinds still show */ }
        }

        foreach (var (key, via, cols) in scope)
        {
            var viaText = via == null ? null : $"through view {via}";
            // data products built on the table
            var products = await _db.Products.AsNoTracking().Include(p => p.Owner).Where(p => p.CompanyId == companyId && p.RepositoryId == key).ToListAsync(ct);
            if (products.Count > 0)
            {
                var allowed = await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, products.Select(p => p.Id.ToString()).ToList(), new[] { "productDetailsRead" }, user, ct);
                var (shown, notShown) = OpenableProducts(products.Select(p => (p.Id.ToString(), p.Name, p.Owner?.Name)).ToList(),
                    id => allowed.TryGetValue(id, out var f) && f.GetValueOrDefault("productDetailsRead"), viaText);
                items.AddRange(shown);
                hidden.Count += notShown;
            }

            // KPIs and semantic models are table-scoped: shown when the viewer may read the table's details
            var mayReadTable = key == tableKey || await _tables.DenyReasonAsync(key, "repositoryDetailsRead", user, ct) == null;
            var kpis = (await _graph.GetAllKpisForTableAsync(key)).Where(k => cols.Count == 0 || FirstMentioned(new[] { k.Sql, k.Expression, k.Title }.Concat(k.UsedColumns ?? new()), cols) != null).ToList();
            foreach (var k in kpis)
            {
                if (!mayReadTable) { hidden.Count++; continue; }
                var col = cols.Count == 0 ? null : FirstMentioned(new[] { k.Sql, k.Expression }.Concat(k.UsedColumns ?? new()), cols);
                items.Add(new ImpactItem("KPI", k.Key, k.Title ?? "KPI", $"/repository/{key}", string.IsNullOrWhiteSpace(k.CertifiedBy) ? tableOwner : k.CertifiedBy, col, viaText ?? (col == null ? "built on this table" : $"uses {col}")));
            }
            SemanticViewVertex? view = null;
            try { view = await _semantic.GetLatestViewForTableAsync(key); } catch { /* none */ }
            if (view != null)
            {
                var texts = (view.Measures ?? new()).SelectMany(m => new[] { m.Expression, m.Name })
                    .Concat((view.Dimensions ?? new()).SelectMany(d => new[] { d.Expression, d.SourceColumn, d.Name }.Concat(d.SourceColumns ?? new())))
                    .Concat((view.TableColumns ?? new()).Select(c => c.Name))
                    .Concat((view.Kpis ?? new()).SelectMany(k => new[] { k.Expression, k.Sql })).ToList();
                var col = cols.Count == 0 ? null : FirstMentioned(texts, cols);
                if (cols.Count == 0 || col != null)
                {
                    if (!mayReadTable) hidden.Count++;
                    else items.Add(new ImpactItem("semantic model", view.Key, string.IsNullOrWhiteSpace(view.Label) ? "Semantic model" : view.Label, $"/repository/{key}", view.CertifiedByName ?? tableOwner, col, viaText ?? (col == null ? "built on this table" : $"uses {col}")));
                }
            }

            // boards, documents and pages built on the table (already limited to what the viewer can open)
            var usage = await _links.UsageAsync(companyId, userId, user, "table", key, ct, hidden);
            foreach (var u in usage)
            {
                var type = u.Kind == "dashboard" ? "board" : u.Kind.StartsWith("saved_") ? "table" : "document";
                items.Add(new ImpactItem(type, u.Id, u.Name, string.IsNullOrEmpty(u.Route) ? null : u.Route, u.Owner, null, viaText ?? (u.Via != null ? $"built on {u.Via}" : u.How)));
            }
        }
        return Finish(items, hidden.Count);
    }
}
