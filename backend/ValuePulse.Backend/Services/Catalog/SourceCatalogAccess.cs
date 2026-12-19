using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Catalog;

/// <summary>
/// Who may see what the catalog sync brought in. Source details (descriptions, tags, owners, source grants) follow the
/// asset: a person sees them only for tables they can read under the same rule as the asset page (not hidden from them,
/// and repositoryDetailsRead allowed by <see cref="ITableAccessGuard"/>). Lists, filters and run summaries leave the rest out.
/// </summary>
public static class SourceCatalogAccess
{
    /// <summary>The table keys among these that the caller may read; nothing else is counted or named.</summary>
    public static async Task<HashSet<string>> ReadableAsync(ITableAccessGuard tables, ClaimsPrincipal user, IEnumerable<string> keys, CancellationToken ct)
    {
        var hidden = await tables.HiddenTableKeysAsync(user, ct);
        var ok = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in keys.Distinct())
            if (!hidden.Contains(k) && await tables.DenyReasonAsync(k, "repositoryDetailsRead", user, ct) == null) ok.Add(k);
        return ok;
    }

    /// <summary>
    /// The catalog list's tag filter: the readable tables that carry the tag ("name" or "name:value"), within the ids the
    /// list was already narrowed to (when any). Empty when none: the caller must then show nothing.
    /// </summary>
    public static async Task<List<string>> TagFilterKeysAsync(AppDbContext db, ITableAccessGuard tables, ClaimsPrincipal user, long companyId,
        string tag, IReadOnlyCollection<string>? within, CancellationToken ct)
    {
        var keys = await TableKeysWithTagAsync(db, companyId, tag, ct);
        if (within is { Count: > 0 }) keys = keys.Intersect(within).ToList();
        var readable = await ReadableAsync(tables, user, keys, ct);
        return keys.Where(readable.Contains).ToList();
    }

    /// <summary>Table keys that carry a tag "name" or "name:value" (no access check: callers filter with <see cref="ReadableAsync"/>).</summary>
    public static async Task<List<string>> TableKeysWithTagAsync(AppDbContext db, long companyId, string tag, CancellationToken ct)
    {
        var parts = tag.Split(':', 2);
        var name = parts[0].Trim();
        var value = parts.Length > 1 ? parts[1].Trim() : null;
        var q = db.SourceDetails.AsNoTracking().Where(d => d.CompanyId == companyId && d.Kind == "tag" && d.RemovedAt == null && d.Name == name);
        if (value != null) q = q.Where(d => d.Value == value);
        return await q.Select(d => d.TableKey).Distinct().ToListAsync(ct);
    }

    // a skip that names one table: "<area>: table <schema>.<table>" (BigQuery names the table it could not read)
    private static readonly Regex TableSkip = new(@"^(?<area>.*?): table (?<schema>[^.]+)\.(?<table>.+)$", RegexOptions.Compiled);

    /// <summary>
    /// A run summary's skips as this caller may see them: a skip that names a table the caller can't read (or that is not in
    /// the catalog, so can't be checked) loses the name and is folded into one line per area and reason with a count.
    /// Skips about the source as a whole (a dataset, a privilege, Dataplex) stay as they are.
    /// </summary>
    /// <param name="keyOf">The catalog table key for a schema and table name; null when unknown.</param>
    /// <param name="readable">Which of these table keys the caller may read.</param>
    public static async Task<List<Dictionary<string, string>>> VisibleSkipsAsync(IReadOnlyList<Dictionary<string, string>> skips,
        Func<Task<Func<string, string, string?>>> keyOf, Func<IEnumerable<string>, Task<HashSet<string>>> readable)
    {
        var named = skips.Select(s => (Skip: s, M: TableSkip.Match(s.GetValueOrDefault("area") ?? ""))).ToList();
        if (!named.Any(x => x.M.Success)) return skips.ToList();
        var lookup = await keyOf();
        var keys = named.Where(x => x.M.Success).Select(x => lookup(x.M.Groups["schema"].Value, x.M.Groups["table"].Value)).ToList();
        var ok = await readable(keys.Where(k => k != null).Select(k => k!));

        var result = new List<Dictionary<string, string>>();
        var folded = new Dictionary<(string Area, string Reason, string Fix), int>();
        var i = 0;
        foreach (var (skip, m) in named)
        {
            if (!m.Success) { result.Add(skip); continue; }
            var key = keys[i++];
            if (key != null && ok.Contains(key)) { result.Add(skip); continue; }
            var group = (m.Groups["area"].Value, skip.GetValueOrDefault("reason") ?? "", skip.GetValueOrDefault("fix") ?? "");
            folded[group] = folded.GetValueOrDefault(group) + 1;
        }
        foreach (var ((area, reason, fix), n) in folded)
            result.Add(new Dictionary<string, string> { ["area"] = $"{area}: {n} table(s) you can't see", ["reason"] = reason, ["fix"] = fix });
        return result;
    }
}

/// <summary>Where an asset's descriptions live (the catalog graph); a seam so Accept can be tested.</summary>
public interface ISourceDescriptionStore
{
    /// <summary>The page's current text; Found false when the table or column does not exist.</summary>
    Task<(bool Found, string? Text)> GetAsync(string tableKey, string columnKey, CancellationToken ct);
    Task SetAsync(string tableKey, string columnKey, string text, CancellationToken ct);
}

public sealed class ArangoSourceDescriptionStore : ISourceDescriptionStore
{
    private readonly ValuePulse.Backend.Repository.Graph.ArangoGraphService _graph;
    public ArangoSourceDescriptionStore(ValuePulse.Backend.Repository.Graph.ArangoGraphService graph) { _graph = graph; }

    public async Task<(bool Found, string? Text)> GetAsync(string tableKey, string columnKey, CancellationToken ct)
    {
        if (columnKey == "")
        {
            var t = await _graph.GetVertexByIdAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table/" + tableKey);
            return (t != null, t?.Summary);
        }
        var c = await _graph.GetVertexByIdAsync<ValuePulse.Backend.Models.Graph.ColumnVertex>("Column/" + columnKey);
        return (c != null, c?.Description);
    }

    public async Task SetAsync(string tableKey, string columnKey, string text, CancellationToken ct)
    {
        if (columnKey == "")
        {
            var t = await _graph.GetVertexByIdAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table/" + tableKey)
                    ?? throw new InvalidOperationException("Table not found.");
            t.Summary = text; t.LastUpdatedAt = DateTime.UtcNow;
            await _graph.UpdateVertexAsync("Table", tableKey, t);
        }
        else
        {
            var c = await _graph.GetVertexByIdAsync<ValuePulse.Backend.Models.Graph.ColumnVertex>("Column/" + columnKey)
                    ?? throw new InvalidOperationException("Column not found.");
            c.Description = text;
            await _graph.UpdateVertexAsync("Column", columnKey, c);
        }
    }
}

/// <summary>
/// Accepting the source's description in place of the page's. The history (the text it replaces) is saved first, then the
/// page is changed; if changing the page fails, the page is put back and the history entry removed, so there is never a
/// replaced text without its history, nor a history entry for a change that did not happen.
/// </summary>
public static class SourceDescriptionAccept
{
    public enum Outcome { Accepted, DetailNotFound, TargetNotFound, Failed }

    public sealed record Result(Outcome Outcome, SourceDetailDb? Detail);

    public static async Task<Result> AcceptAsync(AppDbContext db, ISourceDescriptionStore store, long companyId, long userId, string tableKey, long detailId, CancellationToken ct)
    {
        var d = await db.SourceDetails.FirstOrDefaultAsync(x => x.Id == detailId && x.CompanyId == companyId && x.TableKey == tableKey && x.Kind == "description" && x.RemovedAt == null, ct);
        if (d == null) return new(Outcome.DetailNotFound, null);
        var (found, current) = await store.GetAsync(tableKey, d.ColumnKey, ct);
        if (!found) return new(Outcome.TargetNotFound, d);
        var previous = current ?? "";
        var appliedBefore = d.AppliedText;

        // 1. the history first, in one save (retried as a whole by the provider's execution strategy)
        var entry = new SourceDetailAcceptDb { CompanyId = companyId, DetailId = d.Id, TableKey = tableKey, ColumnKey = d.ColumnKey, PreviousText = previous, AcceptedText = d.Value, ById = userId };
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            d.AppliedText = d.Value;
            if (db.Entry(entry).State == EntityState.Detached) db.SourceDetailAccepts.Add(entry);
            await db.SaveChangesAsync(ct);
        });

        // 2. then the page; on failure put the page back and take the history entry out again
        try
        {
            await store.SetAsync(tableKey, d.ColumnKey, d.Value, ct);
        }
        catch (Exception ex)
        {
            try { await store.SetAsync(tableKey, d.ColumnKey, previous, CancellationToken.None); } catch { /* the page was not changed */ }
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                d.AppliedText = appliedBefore;
                db.SourceDetailAccepts.Remove(entry);
                await db.SaveChangesAsync(CancellationToken.None);
            });
            if (ex is OperationCanceledException) throw;
            return new(Outcome.Failed, d);
        }
        return new(Outcome.Accepted, d);
    }
}
