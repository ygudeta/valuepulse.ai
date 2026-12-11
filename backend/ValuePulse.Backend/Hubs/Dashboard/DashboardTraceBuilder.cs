using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Hubs.Dashboard;

/// <summary>
/// Turns what the pipeline knows (business knowledge, the schema in scope, the widget plan) into the trace stages a
/// business user reads: which data, which business definitions (with formulas and where they are defined), how
/// the business entities connect, and what each widget shows.
/// </summary>
public static class DashboardTraceBuilder
{
    private static string Key(string? id) => DashboardSchemaScope.Key(id);

    private static string TableName(string? tableId, List<DatasetReference>? datasets, DashboardBusinessKnowledge? k)
    {
        var key = Key(tableId);
        var entity = k?.Ontology?.Entities?.FirstOrDefault(e => (e.MappedTableIds ?? new()).Any(t => Key(t) == key))?.Name;
        if (entity != null) return entity;
        var name = datasets?.FirstOrDefault(d => Key(d.Id) == key)?.Name;
        return name != null ? Regex.Replace(name, @"\s+Product$", "") : key;
    }

    public static TraceData Data(
        DashboardBusinessKnowledge? k,
        IReadOnlyCollection<string> scopedKeys,
        int available,
        List<DatasetReference>? datasets)
    {
        var scope = scopedKeys.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var metrics = k?.Metrics.Where(m => m.TableKey == null || scope.Contains(m.TableKey)).ToList() ?? new();
        var sources = scope.Select(t => new TraceSource
        {
            TableId = t,
            Entity = TableName(t, datasets, k),
            Name = datasets?.FirstOrDefault(d => Key(d.Id) == t)?.Name ?? t,
        }).OrderBy(s => s.Entity).ToList();
        var glossaries = (k?.TableGlossaries.Count(g => scope.Contains(g.Key)) ?? 0) + (k?.ProductGlossaries.Count ?? 0);
        var entities = string.Join(", ", sources.Take(5).Select(s => s.Entity)) + (sources.Count > 5 ? $" and {sources.Count - 5} more" : "");
        return new TraceData
        {
            Stage = "data",
            Summary = scope.Count < available
                ? $"Focused on {scope.Count} of {available} datasets: {entities}"
                : $"Using all {available} datasets: {entities}",
            Used = scope.Count,
            Available = available,
            Sources = sources,
            BusinessMetrics = metrics.Count,
            WithFormula = metrics.Count(m => m.MeasureId != null),
            Glossaries = glossaries,
            Ontology = k?.Ontology != null ? k.OntologyStatus : null,
        };
    }

    public static (TraceDefinitions Definitions, TraceModel? Model, TracePlan Plan) FromPlan(
        List<DashboardSuggestion> widgets,
        DashboardBusinessKnowledge? k,
        List<SemanticViewVertex>? views,
        List<DatasetReference>? datasets)
    {
        views ??= new();
        var viewByKey = views.GroupBy(v => Key(v.TableId)).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // ---- metrics used ----
        var metrics = new Dictionary<string, TraceMetric>(StringComparer.OrdinalIgnoreCase);
        var tablesUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedBusiness = new List<(BusinessMetric Metric, string Table)>();
        foreach (var w in widgets.Where(w => w != null))
        {
            foreach (var d in w.Dimensions ?? new()) if (d?.SourceTableId != null) tablesUsed.Add(Key(d.SourceTableId));
            foreach (var mi in AllMetrics(w))
            {
                var table = Key(mi.SourceTableId);
                if (table.Length > 0) tablesUsed.Add(table);
                var id = mi.Id ?? mi.Name ?? mi.Expression ?? "?";
                if (metrics.TryGetValue(id, out var seen)) { if (!seen.UsedIn.Contains(w.Title)) seen.UsedIn.Add(w.Title); continue; }

                var bm = k?.Metrics.FirstOrDefault(m => m.MeasureId != null && string.Equals(m.MeasureId, mi.Id, StringComparison.OrdinalIgnoreCase));
                viewByKey.TryGetValue(table, out var view);
                var measure = view?.Measures?.FirstOrDefault(m => string.Equals(m.Name, mi.Id, StringComparison.OrdinalIgnoreCase))
                              ?? views.SelectMany(v => v.Measures ?? new()).FirstOrDefault(m => string.Equals(m.Name, mi.Id, StringComparison.OrdinalIgnoreCase));
                var trace = new TraceMetric
                {
                    Name = bm?.Name ?? measure?.Label ?? mi.Name ?? DashboardAgentNames.Humanize(mi.Id),
                    Kind = bm != null ? "business" : measure != null ? "semantic" : "composed",
                    Source = bm != null ? SourceLabel(bm.Source) : measure != null ? "the semantic layer" : "AI, for this dashboard only",
                    Meaning = bm?.Meaning ?? measure?.Description,
                    Formula = measure?.Expression ?? mi.Expression,
                    Table = TableName(table, datasets, k),
                    UsedIn = new List<string> { w.Title },
                };
                metrics[id] = trace;
                if (bm != null) usedBusiness.Add((bm, table));
            }
        }

        // ---- conflicting definitions of the same business metric ----
        var conflicts = new List<TraceConflict>();
        foreach (var (bm, table) in usedBusiness)
        {
            if (!viewByKey.TryGetValue(table, out var view)) continue;
            foreach (var other in view.Measures ?? new())
            {
                if (string.Equals(other.Name, bm.MeasureId, StringComparison.OrdinalIgnoreCase) || other.Name?.StartsWith("kpi_") == true) continue;
                var name = other.Label ?? other.Name;
                if (BusinessNames.Similarity(bm.Name, name, other.Expression) < 0.6 && BusinessNames.Similarity(bm.Name, other.Name, other.Expression) < 0.6) continue;
                if (Normalize(other.Expression) == Normalize(bm.Formula)) continue;
                conflicts.Add(new TraceConflict
                {
                    Metric = bm.Name,
                    Used = bm.Formula,
                    OtherName = string.IsNullOrWhiteSpace(other.Label) ? other.Name : other.Label,
                    OtherFormula = other.Expression,
                    Other = "semantic layer",
                });
                break;
            }
        }

        // ---- business rules for the tables used ----
        // Dataset rules only (grain, null meanings, units). Product-level rules in a 360 glossary are join paths,
        // which matter to the SQL, not to the reader.
        var rules = new List<TraceRule>();
        foreach (var t in tablesUsed)
            if (k?.TableGlossaries.TryGetValue(t, out var g) == true)
                rules.AddRange(g.Glossary.Rules.Take(3).Select(r => new TraceRule { Table = TableName(t, datasets, k), Text = DashboardBusinessKnowledge.Trim(r.Replace("`", ""), 200) }));

        var list = metrics.Values.OrderBy(m => m.Kind == "business" ? 0 : m.Kind == "semantic" ? 1 : 2).ToList();
        var businessCount = list.Count(m => m.Kind == "business");
        var composed = list.Count(m => m.Kind == "composed");
        var definitions = new TraceDefinitions
        {
            Stage = "definitions",
            Summary = $"{list.Count} metric{(list.Count == 1 ? "" : "s")}: {businessCount} from your business definitions"
                      + (composed > 0 ? $", {composed} composed by AI" : "")
                      + (conflicts.Count > 0 ? $"; {conflicts.Count} definition conflict{(conflicts.Count == 1 ? "" : "s")} to review" : ""),
            Metrics = list,
            Rules = rules.Take(12).ToList(),
            Conflicts = conflicts,
        };

        var model = Model(k, tablesUsed, datasets);

        // ---- plan by section ----
        static string Section(string? role) => (role ?? "").ToLowerInvariant() switch
        {
            "hero" => "Headline KPIs",
            "trend" => "Trends",
            _ => "Drivers & breakdowns",
        };
        var order = new[] { "Headline KPIs", "Trends", "Drivers & breakdowns" };
        var plan = new TracePlan
        {
            Stage = "plan",
            Sections = widgets.Where(w => w != null)
                .GroupBy(w => Section(w.LayoutRole))
                .OrderBy(g => Array.IndexOf(order, g.Key))
                .Select(g => new TraceSection
                {
                    Name = g.Key,
                    Widgets = g.Select(w => new TraceWidget
                    {
                        Title = w.Title,
                        Metrics = AllMetrics(w).Select(mi => metrics.TryGetValue(mi.Id ?? mi.Name ?? mi.Expression ?? "?", out var t) ? t.Name : mi.Name).Where(n => n != null).Distinct().ToList(),
                        Breakdowns = (w.Dimensions ?? new()).Where(d => d != null).Select(d => d.Name ?? DashboardAgentNames.Humanize(d.Id)).Distinct().ToList(),
                    }).ToList(),
                }).ToList(),
        };
        plan.Summary = string.Join(" · ", plan.Sections.Select(s => $"{s.Widgets.Count} {(s.Name == "Headline KPIs" ? "headline KPIs" : s.Name.ToLowerInvariant())}"));
        return (definitions, model, plan);
    }

    /// <summary>The business model behind an answer: ontology entities whose tables were read, and their neighbours.</summary>
    public static TraceModel? Model(DashboardBusinessKnowledge? k, IReadOnlyCollection<string> tablesUsedIn, List<DatasetReference>? datasets)
    {
        var tablesUsed = tablesUsedIn.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var onto = k?.Ontology;
        if (onto?.Entities?.Any() == true)
        {
            var used = onto.Entities.Where(e => (e.MappedTableIds ?? new()).Any(t => tablesUsed.Contains(Key(t)))).ToList();
            var usedIds = used.Select(e => e.Id).ToHashSet();
            var rels = (onto.Relationships ?? new()).Where(r => usedIds.Contains(r.SourceEntityId) || usedIds.Contains(r.TargetEntityId)).ToList();
            // keep it readable: relationships between used entities first, then a few to neighbours
            rels = rels.OrderBy(r => usedIds.Contains(r.SourceEntityId) && usedIds.Contains(r.TargetEntityId) ? 0 : 1).Take(10).ToList();
            var related = rels.SelectMany(r => new[] { r.SourceEntityId, r.TargetEntityId }).Where(id => !usedIds.Contains(id)).ToHashSet();
            string Name(string id) => onto.Entities.FirstOrDefault(e => e.Id == id)?.Name ?? id;
            return new TraceModel
            {
                Stage = "model",
                ProductId = k!.OntologyProductId,
                ProductName = k.OntologyProductName,
                Status = k.OntologyStatus,
                Certified = k.OntologyStatus?.StartsWith("certified") == true,
                Domain = onto.Domain,
                Summary = used.Count == 0
                    ? "The widgets don't map to an ontology entity"
                    // "Uses … · linked to …" ("connected" is the diagram legend's word for a linked, unused entity)
                    : $"Uses {JoinNames(used.Select(e => e.Name).ToList())}" + (related.Count > 0 ? $" · linked to {JoinNames(related.Take(4).Select(Name).ToList())}" : ""),
                Entities = used.Select(e => new TraceEntity { Name = e.Name, Description = e.Description, Table = TableName(e.MappedTableIds?.FirstOrDefault(), datasets, null), Used = true })
                    .Concat(onto.Entities.Where(e => related.Contains(e.Id)).Select(e => new TraceEntity { Name = e.Name, Description = e.Description, Used = false }))
                    .ToList(),
                Relationships = rels.Select(r => new TraceRelationship
                {
                    From = Name(r.SourceEntityId),
                    Verb = string.IsNullOrWhiteSpace(r.RelationshipVerb) ? "relates to" : r.RelationshipVerb.Replace('_', ' ').ToLowerInvariant(),
                    To = Name(r.TargetEntityId),
                    Cardinality = r.Cardinality,
                    Description = r.Description,
                }).ToList(),
            };
        }

        return null;
    }

    private static IEnumerable<MetricInfo> AllMetrics(DashboardSuggestion w)
    {
        foreach (var m in w.Metrics ?? new()) if (m != null) yield return m;
        var dc = w.DataContract;
        if (dc == null) yield break;
        foreach (var m in new[] { dc.XAxisMetric, dc.YAxisMetric, dc.SizeMetric, dc.WeightMetric })
            if (m != null) yield return m;
    }

    /// <summary>Formula text compared loosely: quoting, spacing, COALESCE(x, 0) inside sums and "* 1.0" don't make a different definition.</summary>
    private static string Normalize(string? expr)
    {
        var e = Regex.Replace((expr ?? "").ToLowerInvariant().Replace("`", "").Replace("\"", ""), @"\s+", "");
        e = Regex.Replace(e, @"coalesce\(([^(),]+),0\)", "$1");
        e = e.Replace("*1.0", "").Replace("1.0*", "");
        return e;
    }

    private static string JoinNames(List<string> names) =>
        names.Count <= 1 ? string.Join("", names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];

    /// <summary>Where a business metric is defined, in words a business reader recognises.</summary>
    private static string SourceLabel(string source) => source switch
    {
        "glossary + saved KPI (tested)" => "your glossary, with a tested saved KPI formula",
        "glossary + semantic measure" => "your glossary, with the semantic layer's formula",
        "saved KPI (tested)" => "a tested saved KPI",
        "glossary" => "your glossary",
        _ => source,
    };

    private static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// <summary>Shared id -> label helper (also used by the agent).</summary>
internal static class DashboardAgentNames
{
    public static string Humanize(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return id ?? "";
        var t = Regex.Replace(id.Replace('_', ' '), "([a-z])([A-Z])", "$1 $2").Trim();
        return t.Length == 0 ? id : char.ToUpperInvariant(t[0]) + t[1..].ToLowerInvariant();
    }
}
