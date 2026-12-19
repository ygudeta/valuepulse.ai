using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// Which of a product's tables the answer check may read for the caller ("PulseIQ checks its own numbers"): the tables
/// of the product with their protected columns, less every table the caller is denied at table level. The decision is
/// <see cref="ITableAccessGuard"/>'s, with its key normalisation, made in a scope of its own for every call: the
/// SignalR connection's request scope lives as long as the browser tab and its access evaluator remembers grants and
/// answers, so a table restricted after the first check would otherwise stay readable for the rest of the connection.
/// </summary>
public static class AnswerCheckTableAccess
{
    /// <summary>
    /// The table keys (normalised as <see cref="TableAccessGuard.NormalizeKey"/>) the caller is denied at table level.
    /// A table with no table-level grant is left to the product's own access (the business path); a table with one is
    /// judged by the guard, and a grant stored under the "Table/&lt;key&gt;" form is honoured as well (fail closed).
    /// </summary>
    public static async Task<HashSet<string>> DeniedTableKeysAsync(IServiceScopeFactory scopes, long companyId,
        IEnumerable<string?> tableKeys, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var keys = tableKeys.Select(TableAccessGuard.NormalizeKey).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var denied = new HashSet<string>(StringComparer.Ordinal);
        if (keys.Count == 0) return denied;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var candidates = keys.Concat(keys.Select(k => "Table/" + k)).ToList();
        var grantIds = await db.ResourceGrants.AsNoTracking()
            .Where(g => g.CompanyId == companyId && g.ResourceKind == ResourceGrantKinds.Repository && candidates.Contains(g.ResourceId))
            .Select(g => g.ResourceId).Distinct().ToListAsync(ct);
        if (grantIds.Count == 0) return denied;

        var guard = scope.ServiceProvider.GetRequiredService<ITableAccessGuard>();
        var access = scope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>();
        foreach (var group in grantIds.GroupBy(TableAccessGuard.NormalizeKey, StringComparer.Ordinal))
        {
            if (await guard.DenyReasonAsync(group.Key, "repositoryQuery", user, ct) != null) { denied.Add(group.Key); continue; }
            foreach (var stored in group.Where(id => !string.Equals(id, group.Key, StringComparison.Ordinal)))
                if (!await access.HasRepositoryPermissionAsync(stored, "repositoryQuery", user, ct)) { denied.Add(group.Key); break; }
        }
        return denied;
    }

    /// <summary>
    /// The readable tables (name → protected columns) for <see cref="Valuepulse.Backend.Agents.Pipeline.AnswerProvenanceBuilder.MayShowQuery"/>:
    /// a denied table is left out (also under its name, so the same name from another key can't bring it back), and a
    /// table with no column metadata can't be judged, so it isn't readable either.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Readable(
        IEnumerable<ChatAnswerContextService.TableColumns> tables, IReadOnlySet<string> deniedKeys)
    {
        var readable = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
        var deniedNames = new List<string>();
        foreach (var t in tables)
        {
            if (deniedKeys.Contains(TableAccessGuard.NormalizeKey(t.Key))) { if (!string.IsNullOrWhiteSpace(t.Name)) deniedNames.Add(t.Name); continue; }
            if (string.IsNullOrWhiteSpace(t.Name) || t.Columns == 0) continue;
            var hidden = (t.Protected ?? new()).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
            readable[t.Name] = readable.TryGetValue(t.Name, out var seen) ? seen.Concat(hidden).ToList() : hidden;
        }
        return Valuepulse.Backend.Agents.Pipeline.AnswerProvenanceBuilder.WithoutTables(readable, deniedNames);
    }
}
