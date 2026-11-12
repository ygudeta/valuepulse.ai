using System;
using System.Collections.Generic;
using System.Linq;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Hubs.Dashboard;

/// <summary>
/// Picks the tables a dashboard prompt is about: the ones metadata search matched, plus the tables they join to
/// directly (so the planner can still combine, say, flights with airports), plus every saved-query source. Returns
/// null when narrowing would not help: nothing matched, or the match already covers almost everything.
/// </summary>
public static class DashboardSchemaScope
{
    /// <summary>Most tables kept after adding join neighbours; matched tables always stay.</summary>
    public const int MaxTables = 10;

    public static string Key(string? id) =>
        string.IsNullOrEmpty(id) ? "" : (id.Contains('/') ? id[(id.LastIndexOf('/') + 1)..] : id);

    public static List<SemanticViewVertex>? Narrow(
        List<SemanticViewVertex>? views,
        IEnumerable<TableEmbeddingDto>? grounded,
        IDictionary<string, string>? virtualDefinitions,
        IEnumerable<string>? namedTables = null)
    {
        if (views == null || views.Count <= 3) return null;
        var byKey = new Dictionary<string, SemanticViewVertex>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in views)
            byKey.TryAdd(Key(v.TableId), v);

        var matched = (grounded ?? Enumerable.Empty<TableEmbeddingDto>())
            .Select(t => Key(t.TableVertex?.Key))
            .Where(k => byKey.ContainsKey(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // Tables the request names in business terms (a business metric or an ontology entity) always stay.
        foreach (var k in (namedTables ?? Enumerable.Empty<string>()).Select(Key))
            if (byKey.ContainsKey(k) && !matched.Contains(k, StringComparer.OrdinalIgnoreCase)) matched.Add(k);
        if (matched.Count == 0) return null;

        var keep = new List<string>(matched);
        var seen = new HashSet<string>(matched, StringComparer.OrdinalIgnoreCase);

        // Saved-query (virtual) sources are always explicit user choices.
        foreach (var k in byKey.Keys.Where(k => virtualDefinitions?.Keys.Any(v => string.Equals(Key(v), k, StringComparison.OrdinalIgnoreCase)) == true))
            if (seen.Add(k)) keep.Add(k);

        // One-hop join neighbours, both directions, most-connected first.
        var neighbourScore = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Bump(string k) { if (!seen.Contains(k) && byKey.ContainsKey(k)) neighbourScore[k] = neighbourScore.GetValueOrDefault(k) + 1; }
        foreach (var k in matched)
            foreach (var r in byKey[k].Relationships ?? new List<Relationship>())
                Bump(Key(r.TargetTableId));
        foreach (var (k, v) in byKey)
            if (!seen.Contains(k) && (v.Relationships ?? new List<Relationship>()).Any(r => seen.Contains(Key(r.TargetTableId))))
                Bump(k);
        foreach (var k in neighbourScore.OrderByDescending(p => p.Value).Select(p => p.Key))
        {
            if (keep.Count >= Math.Max(MaxTables, matched.Count)) break;
            if (seen.Add(k)) keep.Add(k);
        }

        if (keep.Count >= byKey.Count - 1) return null; // saves nothing worth the risk
        return keep.Select(k => byKey[k]).ToList();
    }
}
