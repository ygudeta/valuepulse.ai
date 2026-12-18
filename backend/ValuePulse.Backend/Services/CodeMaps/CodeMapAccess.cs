using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.CodeMaps;

/// <summary>
/// A map has one access list. It decides who sees the map, its wiki space, pages, diagrams, change lists and search
/// results. Being a company admin adds nothing.
/// </summary>
public static class CodeMapAccess
{
    public const int None = 0, Viewer = 1, Editor = 2;

    public static async Task<int> RankAsync(AppDbContext db, AccessTeamService? teams, CodeMapDb map, long userId, CancellationToken ct = default)
    {
        if (map.DeletedAt != null) return None;
        if (map.CreatedBy == userId) return Editor;
        var rows = await db.CodeMapAccess.AsNoTracking().Where(a => a.CodeMapId == map.Id).ToListAsync(ct);
        var keys = rows.Any(r => r.TeamKey != null) ? await TeamKeysAsync(teams, map.CompanyId, userId) : new HashSet<string>();
        var mine = rows.Where(r => r.UserId == userId || (r.TeamKey != null && keys.Contains(r.TeamKey))).ToList();
        return mine.Count == 0 ? None : mine.Any(r => r.Role == "editor") ? Editor : Viewer;
    }

    private static async Task<HashSet<string>> TeamKeysAsync(AccessTeamService? teams, long companyId, long userId)
    {
        var keys = new HashSet<string>();
        if (teams == null) return keys;
        var all = await teams.ListAsync(companyId);
        var byKey = all.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var t in all.Where(t => t.Everyone || t.Members.Any(m => m.UserId == userId)))
            foreach (var l in AccessTeamService.Lineage(t, byKey)) keys.Add(l.Key);
        return keys;
    }
}
