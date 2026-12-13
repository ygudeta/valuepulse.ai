using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Hubs.Mapper;
using VDS.RDF;
using VDS.RDF.Query;

namespace ValuePulse.Backend.API.Services.GovernanceGraph;

/// <summary>
/// The two governance questions, each answered by a fixed, parameterised graph query over the graphs the caller may
/// read. Recognising and wording are deterministic: no model can add a link that is not in the graph.
/// </summary>
public static class GovernanceAnswers
{
    public const string AccessLine = "Results cover only the data you may access.";
    public const string Unavailable = "The governance graph is unavailable, so I can't say what is affected. No partial list is shown. Ask again once the graph service is running and synced.";
    public const string Reasoner = "ValuePulse rule engine";

    private static readonly Regex Impact = new(@"\b(reports?|dashboards?)\b.*\baffected\b.*\bif\s+(?:the\s+)?(?:column\s+)?[`""']?(?<column>[A-Za-z0-9_]+)[`""']?\s+(?:column\s+)?(?:is|were|gets?)\s+(?:re-?)?classified\s+as\s+personal", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Kpis = new(@"\bcertified\s+kpis?\b.*\bdefinition\b.*\bchanged\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>("impact", column), ("kpi", null), or null when the question is something else.</summary>
    public static (string Kind, string? Column)? Recognise(string question)
    {
        if (Impact.Match(question) is { Success: true } m) return ("impact", m.Groups["column"].Value);
        return Kpis.IsMatch(question) ? ("kpi", null) : null;
    }

    private const string Prefixes = "PREFIX gov: <" + Gov.Ns + ">\nPREFIX rdfs: <" + Gov.Rdfs + ">\n";

    // the column name is [A-Za-z0-9_] only (see Impact), so it can't leave the literal
    private static string ImpactQuery(string column) => Prefixes + $@"
SELECT DISTINCT ?art ?artName ?kind ?url ?colName ?personal ?col ?table ?tableName ?product ?productName WHERE {{
  ?col a gov:Column ; rdfs:label ?colName ; gov:personalData ?personal .
  FILTER(LCASE(STR(?colName)) = ""{column.ToLowerInvariant()}"")
  ?table gov:hasColumn ?col ; rdfs:label ?tableName .
  ?product gov:hasTable ?table ; rdfs:label ?productName .
  ?art gov:usesProduct ?product ; rdfs:label ?artName ; a ?kind ; gov:url ?url .
  FILTER(?kind IN (gov:Dashboard, gov:Report))
  FILTER(NOT EXISTS {{ ?art gov:usesTable ?any }} || EXISTS {{ ?art gov:usesTable ?table }})
}} ORDER BY ?kind ?artName ?tableName";

    private const string KpiQuery = Prefixes + @"
SELECT DISTINCT ?kpi ?kpiName ?owner ?table ?tableName ?product ?productName ?col ?colName WHERE {
  ?kpi a gov:NeedsReview ; rdfs:label ?kpiName ; gov:onTable ?table .
  ?table rdfs:label ?tableName .
  ?product gov:hasTable ?table ; rdfs:label ?productName .
  OPTIONAL { ?kpi gov:owner ?owner }
  OPTIONAL { ?kpi gov:restsOn ?col . ?col rdfs:label ?colName ; gov:definitionChangedAt ?changed . ?kpi gov:certifiedAt ?since . FILTER(?changed > ?since) }
} ORDER BY ?kpiName";

    private static string Value(ISparqlResult r, string name) => !r.HasBoundValue(name) ? "" : r[name] switch
    {
        ILiteralNode l => l.Value,
        IUriNode u => u.Uri.AbsoluteUri,
        var n => n?.ToString() ?? "",
    };

    private static GovernanceLink Stated(string from, string relation, string to) => new() { From = from, Relation = relation, To = to };
    private static GovernanceLink Inferred(string from, string relation, string to, GovRule rule) =>
        new() { From = from, Relation = relation, To = to, Inferred = true, Rule = rule.Id };

    public static async Task<GovernanceAnswer> AnswerAsync(IGraphStore store, string kind, string? column, IReadOnlyList<string> graphs, CancellationToken ct)
    {
        var answer = new GovernanceAnswer { Kind = kind, AccessLine = AccessLine, Reasoner = Reasoner };
        var rows = await store.SelectAsync(kind == "impact" ? ImpactQuery(column!) : KpiQuery, graphs, graphs, ct);
        if (kind == "impact")
        {
            foreach (var group in rows.GroupBy(r => Value(r, "art")))
            {
                var first = group.First();
                var dashboard = Value(first, "kind") == Gov.Ns + "Dashboard";
                var result = new GovernanceResult { Kind = dashboard ? "dashboard" : "report", Name = Value(first, "artName"), Url = Value(first, "url") };
                // one chain per matching column, so same-named columns are listed apart by table
                foreach (var r in group.GroupBy(x => Value(x, "col")).Select(g => g.First()))
                {
                    var (col, table, product) = (Value(r, "colName"), Value(r, "tableName"), Value(r, "productName"));
                    result.Chains.Add(new()
                    {
                        Stated(col, "is a column of", table),
                        Stated(table, "is a table of", product),
                        Stated(product, "is used by", result.Name),
                        Inferred(result.Name, "uses column", $"{table}.{col}", Gov.Chain),
                        Inferred(result.Name, Value(r, "personal") == "true" ? "is" : "would be", "sensitive", Gov.R1),
                    });
                }
                answer.Results.Add(result);
            }
            var names = rows.Select(r => (Table: Value(r, "tableName"), Personal: Value(r, "personal") == "true")).Distinct().ToList();
            answer.WhatIf = names.Any(n => !n.Personal);
            var dashboards = answer.Results.Count(r => r.Kind == "dashboard");
            var reports = answer.Results.Count - dashboards;
            var counts = $"{dashboards} dashboard{(dashboards == 1 ? "" : "s")} and {reports} report{(reports == 1 ? "" : "s")}";
            answer.Headline = answer.Results.Count == 0
                ? $"I found no dashboard or report that uses a column named {column}."
                : answer.WhatIf
                    ? $"What-if: if {column} is classified as personal data, {counts} would be affected. Nothing was changed."
                    : $"{column} is personal data: {counts} are affected.";
            answer.Rules = new() { new() { Id = Gov.R1.Id, Sentence = Gov.R1.Sentence }, new() { Id = Gov.Chain.Id, Sentence = Gov.Chain.Sentence } };
        }
        else
        {
            foreach (var group in rows.GroupBy(r => Value(r, "kpi")))
            {
                var first = group.First();
                var result = new GovernanceResult { Kind = "kpi", Name = Value(first, "kpiName"), Owner = Value(first, "owner") };
                foreach (var r in group)
                {
                    var (table, product, col) = (Value(r, "tableName"), Value(r, "productName"), Value(r, "colName"));
                    var chain = new List<GovernanceLink>();
                    if (col.Length > 0) chain.Add(Stated($"Definition of {col} (changed)", "is what this KPI rests on:", result.Name));
                    else chain.Add(Stated("The KPI's own definition (changed)", "is that of", result.Name));
                    chain.Add(Stated(result.Name, "is measured on", table));
                    chain.Add(Stated(table, "is a table of", product));
                    chain.Add(Inferred(result.Name, "is", "in need of review", Gov.R2));
                    result.Chains.Add(chain);
                }
                answer.Results.Add(result);
            }
            var n = answer.Results.Count;
            answer.Headline = n == 0 ? "No certified KPI rests on a definition that changed after it was certified."
                : $"{n} certified KPI{(n == 1 ? " needs" : "s need")} review: a definition changed after certification.";
            answer.Rules = new() { new() { Id = Gov.R2.Id, Sentence = Gov.R2.Sentence } };
        }
        return answer;
    }
}
