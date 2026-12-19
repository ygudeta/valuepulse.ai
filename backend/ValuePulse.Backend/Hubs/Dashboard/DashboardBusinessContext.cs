using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Hubs.Dashboard;

// =====================================================================================================
// Glossary parsing
// =====================================================================================================

/// <summary>A KPI the business named in a product glossary. Formula is set only when the glossary gives one.</summary>
public sealed record GlossaryKpi(string Name, string? Category, string? Meaning, string? Formula);

/// <summary>The parts of a product glossary that shape a dashboard.</summary>
public sealed class GlossaryDigest
{
    public string? Definition { get; set; }
    public List<string> Rules { get; } = new();
    public List<GlossaryKpi> Kpis { get; } = new();
    public List<string> Questions { get; } = new();
    public List<string> Terms { get; } = new();
    public bool IsEmpty => Definition == null && Rules.Count == 0 && Kpis.Count == 0 && Questions.Count == 0;
}

/// <summary>
/// Reads the markdown glossary business users edit on a data product. Sections are found by heading words, not
/// exact titles, so "⚙️ Business Rules", "Inferred Business Rules &amp; Relationships" and a user's own
/// "## Metrics" all work. KPI tables may use any of these headers: KPI / Metric / Name / Example KPIs,
/// Description / Definition / Meaning, Formula / Calculation / Expression / SQL, Category.
/// </summary>
public static class GlossaryParser
{
    public static GlossaryDigest Parse(string? markdown)
    {
        var digest = new GlossaryDigest();
        if (string.IsNullOrWhiteSpace(markdown)) return digest;

        var lines = markdown.Replace("\r", "").Split('\n');
        string section = "";
        List<string>? tableHeader = null;

        for (int i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            var line = raw.Trim();

            if (line.StartsWith("#"))
            {
                section = Words(line.TrimStart('#'));
                tableHeader = null;
                continue;
            }

            // Definition: "**Definition:**" followed by a paragraph (same line or the next ones).
            if (digest.Definition == null && Regex.IsMatch(line, @"^\*{0,2}definition:?\*{0,2}:?", RegexOptions.IgnoreCase))
            {
                var rest = Regex.Replace(line, @"^\*{0,2}definition:?\*{0,2}:?\s*", "", RegexOptions.IgnoreCase);
                var sb = new StringBuilder(rest);
                for (int j = i + 1; j < lines.Length; j++)
                {
                    var next = lines[j].Trim();
                    if (next.Length == 0) { if (sb.Length > 0) break; continue; }
                    if (next.StartsWith("#") || next.StartsWith("---") || next.StartsWith("|")) break;
                    sb.Append(' ').Append(next);
                    i = j;
                }
                digest.Definition = Clean(sb.ToString());
                continue;
            }

            bool isKpi = section.Contains("kpi") || section.Contains("metric") || section.Contains("measure");
            bool isRule = section.Contains("rule") || section.Contains("logic") || section.Contains("definitions");
            bool isQuestion = section.Contains("question");
            bool isTerm = section.Contains("term");

            if (line.StartsWith("|"))
            {
                var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToList();
                if (cells.All(c => Regex.IsMatch(c, @"^:?-{2,}:?$"))) continue; // separator row
                if (tableHeader == null) { tableHeader = cells.Select(c => Words(c)).ToList(); continue; }
                if (isKpi) AddKpiRow(digest, tableHeader, cells);
                continue;
            }
            tableHeader = null;

            var bullet = Regex.Match(line, @"^(?:[-*•]|\d+\.)\s+(.*)$");
            var quoted = Regex.Match(line, "^[\"“](.+?)[\"”]$");
            if (isQuestion && (bullet.Success || quoted.Success))
            {
                digest.Questions.Add(Clean(bullet.Success ? bullet.Groups[1].Value : quoted.Groups[1].Value).Trim('"', '“', '”'));
                continue;
            }
            if (!bullet.Success) continue;
            var text = Clean(bullet.Groups[1].Value);
            if (text.Length == 0) continue;

            if (isKpi)
            {
                // "- **On-Time Performance**: share of flights ... (formula: ...)" or "- Name — meaning"
                var m = Regex.Match(text, @"^(?<name>[^:—–-]{2,80}?)\s*(?::|—|–| - )\s*(?<rest>.+)$");
                if (m.Success)
                {
                    var rest = m.Groups["rest"].Value;
                    var formula = Regex.Match(rest, @"(?:formula|calculation|calculated as|=)\s*:?\s*`?(?<f>[^`]+)`?", RegexOptions.IgnoreCase);
                    digest.Kpis.Add(new GlossaryKpi(m.Groups["name"].Value.Trim(), null, rest, formula.Success ? formula.Groups["f"].Value.Trim() : null));
                }
                else digest.Kpis.Add(new GlossaryKpi(text, null, null, null));
            }
            else if (isRule) digest.Rules.Add(text);
            else if (isTerm) digest.Terms.Add(text);
        }
        return digest;
    }

    private static void AddKpiRow(GlossaryDigest digest, List<string> header, List<string> cells)
    {
        int Col(params string[] words) => header.FindIndex(h => words.Any(w => h.Contains(w)));
        var nameCol = Col("kpi", "metric", "name", "measure");
        var meaningCol = Col("description", "definition", "meaning", "purpose");
        var formulaCol = Col("formula", "calculation", "expression", "sql", "logic");
        var categoryCol = Col("category", "area", "group", "domain");
        if (nameCol < 0 || nameCol == meaningCol) nameCol = categoryCol >= 0 && cells.Count > 1 && categoryCol == 0 ? 1 : 0;

        string? Cell(int c) => c >= 0 && c < cells.Count && cells[c].Length > 0 ? Clean(cells[c]) : null;
        var names = Cell(nameCol);
        if (names == null) return;

        // "Example KPIs" cells list several names; a single-KPI row with a formula is never split.
        var formula = Cell(formulaCol)?.Trim('`');
        var list = formula == null && (header[nameCol].Contains("example") || names.Contains(','))
            ? names.Split(',').Select(n => n.Trim()).Where(n => n.Length > 1).ToList()
            : new List<string> { names };
        // A row listing several KPIs describes the category, not each KPI: don't present it as their meaning.
        foreach (var n in list)
            digest.Kpis.Add(new GlossaryKpi(n, Cell(categoryCol), list.Count > 1 ? null : Cell(meaningCol), formula));
    }

    /// <summary>Lower-case words only (used to recognise headings and table headers).</summary>
    internal static string Words(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();

    private static string Clean(string s) =>
        Regex.Replace(s.Replace("**", "").Replace("__", ""), @"\s+", " ").Trim();
}

// =====================================================================================================
// Business vocabulary matching
// =====================================================================================================

public static class BusinessNames
{
    private static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase)
        { "the", "of", "by", "and", "a", "an", "in", "for", "to", "kpi", "metric", "number", "count" };

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["avg"] = "average", ["mean"] = "average", ["pct"] = "percent", ["percentage"] = "percent",
        ["otp"] = "on time performance", ["ontime"] = "on time", ["qty"] = "quantity", ["num"] = "number",
        ["mins"] = "minutes", ["min"] = "minutes", ["hrs"] = "hours", ["rev"] = "revenue",
    };

    public static HashSet<string> Words(string? s)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(s)) return set;
        // split camelCase and snake_case too
        var spaced = Regex.Replace(s, "([a-z])([A-Z])", "$1 $2").Replace('_', ' ');
        foreach (var w in GlossaryParser.Words(spaced).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var word = Aliases.TryGetValue(w, out var a) ? a : w;
            foreach (var part in word.Split(' '))
            {
                var stem = part.Length > 3 && part.EndsWith("s") && !part.EndsWith("ss") ? part[..^1] : part;
                if (!Noise.Contains(stem)) set.Add(stem);
            }
        }
        return set;
    }

    /// <summary>Words that change what a metric computes; both names must agree on them (or the formula must).</summary>
    private static readonly string[] Qualifiers = { "average", "rate", "per", "share", "percent", "ratio", "total", "median", "max", "min" };

    /// <summary>
    /// 0..1 similarity between a business name and a candidate (saved KPI title or measure name), or 0 when they
    /// disagree on what is computed: "Average Delay Minutes" never matches SUM(delay_minutes), and
    /// "Affected Flights per Event" never matches a plain total. <paramref name="formula"/> is the candidate's.
    /// </summary>
    public static double Similarity(string? a, string? b, string? formula = null)
    {
        var x = Words(a); var y = Words(b);
        if (x.Count == 0 || y.Count == 0) return 0;
        if (!QualifiersAgree(x, y, formula) || !SameUnit(a, b, formula)) return 0;
        var cx = x.Where(w => !Qualifiers.Contains(w)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cy = y.Where(w => !Qualifiers.Contains(w)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (cx.Count == 0 || cy.Count == 0) return 0;
        var shared = cx.Intersect(cy, StringComparer.OrdinalIgnoreCase).Count();
        if (shared == 0) return 0;
        var small = Math.Min(cx.Count, cy.Count);
        var extra = Math.Max(cx.Count, cy.Count) - shared;
        // the shorter subject is fully named and the longer adds at most one word
        if (shared == small && extra <= 1 && (small >= 2 || extra == 0)) return 0.9;
        return (double)shared / cx.Union(cy, StringComparer.OrdinalIgnoreCase).Count();
    }

    private static bool QualifiersAgree(HashSet<string> x, HashSet<string> y, string? formula)
    {
        var f = (formula ?? "").ToUpperInvariant();
        bool divides = f.Contains('/');
        bool Shape(string q) => q switch
        {
            "average" => f.Contains("AVG(") || f.Contains('/'),
            "rate" or "share" or "percent" or "ratio" => divides,
            "per" => divides || f.Contains("AVG("),
            "total" => f.Contains("SUM(") || f.Contains("COUNT("),
            "median" => f.Contains("MEDIAN") || f.Contains("PERCENTILE"),
            "max" => f.Contains("MAX("),
            "min" => f.Contains("MIN("),
            _ => false,
        };
        foreach (var q in Qualifiers)
        {
            bool inX = x.Contains(q), inY = y.Contains(q);
            if (inX == inY) continue;
            // one side states it: the formula must actually do it (a "rate" must divide, an "average" must average)
            if (formula == null || !Shape(q)) return false;
        }
        // a ratio-shaped business name must not land on a plain aggregate
        if ((x.Contains("rate") || x.Contains("share") || x.Contains("percent")) && formula != null && !divides) return false;
        if (x.Contains("per") && formula != null && !divides && !f.Contains("AVG(")) return false;
        return true;
    }

    /// <summary>"X per Flight" must be per flight: the candidate (or its formula) has to name the same unit.</summary>
    public static bool SameUnit(string? business, string? candidate, string? formula)
    {
        var unit = Regex.Match(business ?? "", @"\bper\s+([A-Za-z]+)", RegexOptions.IgnoreCase);
        if (!unit.Success) return true;
        var u = Words(unit.Groups[1].Value).FirstOrDefault();
        if (u == null) return true;
        return Words(candidate).Contains(u) || Words(formula).Contains(u);
    }

    /// <summary>True when the text mentions this name (most of its words appear).</summary>
    public static bool MentionedIn(string name, HashSet<string> textWords)
    {
        var w = Words(name);
        if (w.Count == 0) return false;
        var hit = w.Count(textWords.Contains);
        return w.Count == 1 ? hit == 1 : hit >= 2 && hit >= Math.Ceiling(w.Count * 0.6);
    }
}

// =====================================================================================================
// Business knowledge for one dashboard request
// =====================================================================================================

/// <summary>One business metric the dashboard should know about.</summary>
public sealed class BusinessMetric
{
    public string Name { get; set; } = "";
    public string? Category { get; set; }
    public string? Meaning { get; set; }
    public string? Formula { get; set; }
    public string? TableKey { get; set; }
    /// <summary>Schema measure id the planner should use (a saved KPI measure or an existing semantic measure).</summary>
    public string? MeasureId { get; set; }
    /// <summary>Where it is defined: "glossary", "saved KPI", "glossary + saved KPI", "glossary + semantic measure".</summary>
    public string Source { get; set; } = "";
}

public sealed class DashboardBusinessKnowledge
{
    public Dictionary<string, (string Product, GlossaryDigest Glossary)> TableGlossaries { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Product, GlossaryDigest Glossary)> ProductGlossaries { get; } = new();
    public List<KPIVertex> SavedKpis { get; } = new();
    public List<BusinessMetric> Metrics { get; } = new();
    public BusinessOntology? Ontology { get; set; }
    public string? OntologyStatus { get; set; }
    /// <summary>The product whose ontology this is (the UI loads it to draw the same layout as the Ontology tab).</summary>
    public long? OntologyProductId { get; set; }
    /// <summary>That product's name ("Airline 360"): the trace says "Mapped to your Airline 360 ontology".</summary>
    public string? OntologyProductName { get; set; }
    public Dictionary<string, string> TableNames { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsEmpty => TableGlossaries.Count == 0 && ProductGlossaries.Count == 0 && SavedKpis.Count == 0 && Ontology == null;

    public static string Key(string? id) => DashboardSchemaScope.Key(id);

    public static string MeasureIdFor(KPIVertex k) =>
        "kpi_" + Regex.Replace((k.Title ?? k.Key ?? "metric").ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');

    /// <summary>
    /// Adds the saved KPIs as measures (formula = the tested KPI expression) and tags existing measures that the
    /// glossary names, so the schema the planner reads carries the business vocabulary. Idempotent; called on
    /// the session's views so widget edits see the same measures.
    /// </summary>
    public void EnrichViews(List<SemanticViewVertex>? views)
    {
        if (views == null) return;
        foreach (var view in views)
        {
            var key = Key(view.TableId);
            view.Measures ??= new List<Measure>();
            foreach (var metric in Metrics.Where(m => string.Equals(m.TableKey, key, StringComparison.OrdinalIgnoreCase) && m.MeasureId != null))
            {
                var existing = view.Measures.FirstOrDefault(m => string.Equals(m.Name, metric.MeasureId, StringComparison.OrdinalIgnoreCase));
                if (existing == null && metric.Formula != null && metric.MeasureId!.StartsWith("kpi_"))
                {
                    existing = new Measure
                    {
                        Name = metric.MeasureId,
                        Label = metric.Name,
                        Expression = metric.Formula,
                        Description = metric.Meaning,
                        DataType = "number",
                        IsValid = true,
                    };
                    view.Measures.Add(existing);
                }
                if (existing == null) continue;
                existing.BusinessSource = metric.Source;
                if (string.IsNullOrWhiteSpace(existing.Label) || metric.Source.StartsWith("glossary")) existing.Label = metric.Name;
                if (!string.IsNullOrWhiteSpace(metric.Meaning)) existing.Description = metric.Meaning;
                existing.Synonyms ??= new List<string>();
                if (!existing.Synonyms.Contains(metric.Name, StringComparer.OrdinalIgnoreCase)) existing.Synonyms.Add(metric.Name);
            }
        }
    }

    /// <summary>Tables whose business metrics or ontology entities the request names (always kept in scope).</summary>
    public List<string> TablesMentionedIn(string? text)
    {
        var words = BusinessNames.Words(text);
        var hits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) return hits.ToList();
        foreach (var m in Metrics.Where(m => m.TableKey != null && m.MeasureId != null))
            if (BusinessNames.MentionedIn(m.Name, words)) hits.Add(m.TableKey!);
        foreach (var e in Ontology?.Entities ?? new())
            if (BusinessNames.MentionedIn(e.Name, words))
                foreach (var t in e.MappedTableIds ?? new()) hits.Add(Key(t));
        return hits.ToList();
    }

    public Dictionary<string, string> RulesByTable()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (table, (_, g)) in TableGlossaries)
            if (g.Rules.Count > 0) map[table] = string.Join("\n", g.Rules.Take(8).Select(r => "- " + Trim(r, 260)));
        var crossRules = ProductGlossaries.SelectMany(p => p.Glossary.Rules).Take(6).Select(r => "- " + Trim(r, 260)).ToList();
        if (crossRules.Count > 0) map["*"] = string.Join("\n", crossRules);
        return map;
    }

    /// <summary>Prompt block for the planner, limited to the tables in scope.</summary>
    /// <summary>
    /// What this business model can show, read from the ontology rather than from column names: an entity with an
    /// origin and a destination is a path map; a place (an Asset like an airport, store or plant) is a point map and
    /// its country/state a choropleth; a sale with a fare/cabin class that reaches an aircraft (or vehicle, venue)
    /// through the relationships is a seat map; a dated event is a trend. Over the whole model, not just today's scope.
    /// </summary>
    public string Affordances()
    {
        var ents = Ontology?.Entities ?? new();
        if (ents.Count == 0) return "";
        var rels = Ontology!.Relationships ?? new();
        string Text(BusinessEntity e) => $"{e.Name} {string.Join(" ", (e.KeyAttributes ?? new()).Select(a => $"{a.Name} {a.Column}"))}";
        string? Attr(BusinessEntity e, string pattern) => (e.KeyAttributes ?? new()).FirstOrDefault(a => Regex.IsMatch($"{a.Name} {a.Column}", pattern, RegexOptions.IgnoreCase))?.Name;
        IEnumerable<BusinessEntity> Next(BusinessEntity e) => rels
            .Where(r => r.SourceEntityId == e.Id || r.TargetEntityId == e.Id)
            .Select(r => ents.FirstOrDefault(x => x.Id == (r.SourceEntityId == e.Id ? r.TargetEntityId : r.SourceEntityId)))
            .Where(x => x != null && x.Id != e.Id)!;
        string Verbs(BusinessEntity a, BusinessEntity b) => rels.FirstOrDefault(r => (r.SourceEntityId == a.Id && r.TargetEntityId == b.Id) || (r.SourceEntityId == b.Id && r.TargetEntityId == a.Id)) is { } r
            ? $"{ents.First(x => x.Id == r.SourceEntityId).Name} {Verb(r.RelationshipVerb)} {ents.First(x => x.Id == r.TargetEntityId).Name}" : $"{a.Name} - {b.Name}";
        const string Place = "airport|station|store|branch|site|plant|warehouse|facility|hospital|clinic|depot|port|hub|property|location";
        const string Vehicle = "aircraft|airplane|plane|vehicle|train|bus|ship|vessel|venue|theat(re|er)|stadium|cabin_layout";
        var lines = new List<string>();
        foreach (var e in ents)
        {
            var origin = Attr(e, @"\b(origin|departure|from)\b|origin_|departure_");
            var dest = Attr(e, @"\b(destination|arrival|to)\b|destination_|arrival_");
            if (origin != null && dest != null)
                lines.Add($"- {e.Name}: {origin} -> {dest} pairs -> PathMap (line width = a measure of {e.Name} or of what flies/ships along it).");
            // a place: the entity's own noun is a place ("Airport", not "Route Airport" or "Passenger Airport Affiliation"),
            // or an asset described by coordinates / a city (whole words: "Capacity" is not a city)
            if ((Regex.IsMatch(e.Name ?? "", $@"^({Place})s?$", RegexOptions.IgnoreCase) && e.Type != "Assignment" && e.Type != "Network")
                || (e.Type == "Asset" && Regex.IsMatch(Text(e), @"\b(latitude|longitude|lat|lon|city)\b", RegexOptions.IgnoreCase)))
            {
                var region = Attr(e, @"country|state|province|county|zip|postal");
                lines.Add($"- {e.Name}: a place -> PointMap{(region != null ? $"; by its {region} -> Choropleth" : "")}. Things that happen at it ({string.Join(", ", Next(e).Take(5).Select(n => n.Name))}) can be mapped there.");
            }
            var fare = Attr(e, @"fare|cabin|seat|ticket.?class|booking.?class");
            if (fare != null)
            {
                // a sale with a class of seat that reaches a vehicle through the relationships (Booking -> Flight -> Aircraft)
                foreach (var mid in Next(e))
                {
                    var vehicle = Regex.IsMatch(mid.Name ?? "", Vehicle, RegexOptions.IgnoreCase) ? mid : Next(mid).FirstOrDefault(v => v.Id != e.Id && Regex.IsMatch(v.Name ?? "", Vehicle, RegexOptions.IgnoreCase));
                    if (vehicle == null) continue;
                    var path = vehicle == mid ? Verbs(e, mid) : $"{Verbs(e, mid)}; {Verbs(mid, vehicle)}";
                    lines.Add($"- {e.Name} ({fare}) reaches {vehicle.Name} through {path} -> SeatMap: price, revenue or bookings per seat by cabin for each {vehicle.Name} type (the {vehicle.Name.ToLowerInvariant()} type is joined for you).");
                    break;
                }
            }
            if ((e.Type == "Event" || e.Type == "Transaction") && Attr(e, @"date|time|month|day") is { } when)
                lines.Add($"- {e.Name} ({when}): dated -> Trend by month; with a time of day -> Time pattern.");
        }
        if (lines.Count == 0) return "";
        return "\n## What this business model can show (read from the ontology; prefer these specific visuals when they answer the request)\n" + string.Join("\n", lines.Distinct()) + "\n";
    }

    public string Render(IReadOnlyCollection<string> scopedTableKeys, bool compact = false)
    {
        if (IsEmpty) return "";
        var scope = new HashSet<string>(scopedTableKeys.Select(Key), StringComparer.OrdinalIgnoreCase);
        string TableLabel(string? key) => key != null && TableNames.TryGetValue(key, out var n) ? $"{n} (table_id {key})" : $"table_id {key}";
        var sb = new StringBuilder();
        sb.AppendLine("# BUSINESS CONTEXT (how this business operates: the data product glossary, saved KPIs and the ontology)");
        sb.AppendLine("Use it to decide what matters, to name widgets in business terms and to apply the business rules. It never adds columns: every formula must still use fields in the schema.");
        if (!string.IsNullOrWhiteSpace(Ontology?.Domain))
            sb.AppendLine($"Domain: {Ontology!.Domain}. {Trim(Ontology.Description ?? "", 400)}");

        if (compact) return RenderCompact(scope, TableLabel);

        // 1. What the products are for
        var definitions = ProductGlossaries.Where(p => p.Glossary.Definition != null).Select(p => $"- {p.Product}: {Trim(p.Glossary.Definition!, 400)}")
            .Concat(TableGlossaries.Where(t => scope.Contains(t.Key) && t.Value.Glossary.Definition != null)
                .Select(t => $"- {t.Value.Product}: {Trim(t.Value.Glossary.Definition!, 220)}"))
            .Take(10).ToList();
        if (definitions.Count > 0)
        {
            sb.AppendLine("\n## What the data describes");
            definitions.ForEach(d => sb.AppendLine(d));
        }

        // 2. Business metrics
        var metrics = Metrics.Where(m => m.TableKey == null || scope.Contains(m.TableKey)).Take(25).ToList();
        if (metrics.Count > 0)
        {
            sb.AppendLine("\n## Business metrics (defined by the business; use these before inventing new ones)");
            foreach (var m in metrics)
            {
                sb.Append($"- {m.Name}");
                if (m.Category != null) sb.Append($" [{m.Category}]");
                sb.Append($" — defined in {m.Source}");
                if (m.TableKey != null) sb.Append($"; {TableLabel(m.TableKey)}");
                sb.AppendLine();
                // measure-backed metrics carry their meaning in the schema already
                if (m.MeasureId != null)
                {
                    sb.AppendLine($"  use schema measure id: {m.MeasureId}");
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(m.Meaning)) sb.AppendLine($"  meaning: {Trim(m.Meaning, 160)}");
                if (m.Formula != null) sb.AppendLine($"  formula from the glossary (check every column exists in the schema): {Trim(m.Formula, 300)}");
                else sb.AppendLine("  no saved formula: build it from schema columns only if the meaning and business rules make it unambiguous; otherwise leave it out");
            }
        }

        // 3. Business rules
        var rules = RulesByTable();
        var scopedRules = rules.Where(r => r.Key == "*" || scope.Contains(r.Key)).ToList();
        if (scopedRules.Count > 0)
        {
            sb.AppendLine("\n## Business rules (definitions, null meanings, units, grain). Use them to compute and label metrics correctly; do not add exclusion filters from them unless the user asks.");
            foreach (var (table, text) in scopedRules)
            {
                sb.AppendLine(table == "*" ? "Across datasets:" : $"{TableLabel(table)}:");
                sb.AppendLine(text);
            }
        }

        // 4. Ontology
        if (Ontology?.Entities?.Any() == true)
        {
            var entities = Ontology.Entities
                .Where(e => (e.MappedTableIds ?? new()).Any(t => scope.Contains(Key(t))))
                .ToList();
            var ids = entities.Select(e => e.Id).ToHashSet();
            if (entities.Count > 0)
            {
                sb.AppendLine($"\n## Business model (ontology{(OntologyStatus != null ? ", " + OntologyStatus : "")}: {Trim(Ontology.Domain ?? "", 60)})");
                sb.AppendLine("Entities (business name -> table):");
                foreach (var e in entities)
                {
                    var tables = string.Join(", ", (e.MappedTableIds ?? new()).Select(t => TableLabel(Key(t))));
                    sb.AppendLine($"- {e.Name} -> {tables}: {Trim(e.Description ?? "", 160)}");
                }
                var rels = (Ontology.Relationships ?? new())
                    .Where(r => ids.Contains(r.SourceEntityId) && ids.Contains(r.TargetEntityId))
                    .Take(25).ToList();
                if (rels.Count > 0)
                {
                    string Name(string id) => entities.FirstOrDefault(e => e.Id == id)?.Name ?? id;
                    sb.AppendLine("How they relate:");
                    foreach (var r in rels)
                        sb.AppendLine($"- {Name(r.SourceEntityId)} {Verb(r.RelationshipVerb)} {Name(r.TargetEntityId)}{(string.IsNullOrWhiteSpace(r.Cardinality) ? "" : $" ({r.Cardinality})")}{(string.IsNullOrWhiteSpace(r.Description) ? "" : ": " + Trim(r.Description, 140))}");
                }
            }
        }

        // 4b. The rest of the business model: entities outside today's scope a lookup can still reach
        if (Ontology?.Entities?.Any() == true)
        {
            var outside = Ontology.Entities.Where(e => !(e.MappedTableIds ?? new()).Any(t => scope.Contains(Key(t)))).ToList();
            if (outside.Count > 0)
            {
                sb.AppendLine("\nAlso in the business model (reachable through the relationships below, e.g. for a lookup):");
                foreach (var e in outside) sb.AppendLine($"- {e.Name} [{e.Type}]: {string.Join(", ", (e.KeyAttributes ?? new()).Take(6).Select(a => a.Name))}");
                var names = Ontology.Entities.ToDictionary(e => e.Id, e => e.Name);
                var rels = (Ontology.Relationships ?? new()).Where(r => outside.Any(e => e.Id == r.SourceEntityId || e.Id == r.TargetEntityId)).Take(30).ToList();
                foreach (var r in rels)
                    sb.AppendLine($"  {names.GetValueOrDefault(r.SourceEntityId, r.SourceEntityId)} {Verb(r.RelationshipVerb)} {names.GetValueOrDefault(r.TargetEntityId, r.TargetEntityId)}{(string.IsNullOrWhiteSpace(r.Cardinality) ? "" : $" ({r.Cardinality})")}");
            }
        }
        if (!compact) sb.Append(Affordances());

        // 5. Questions the business asks
        var questions = ProductGlossaries.SelectMany(p => p.Glossary.Questions)
            .Concat(TableGlossaries.Where(t => scope.Contains(t.Key)).SelectMany(t => t.Value.Glossary.Questions))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        if (questions.Count > 0)
        {
            sb.AppendLine("\n## Questions the business asks of this data");
            questions.ForEach(q => sb.AppendLine($"- {Trim(q, 160)}"));
        }
        return sb.ToString();
    }

    /// <summary>Short form for request understanding: business metric names and ids, rules, entity names.</summary>
    private string RenderCompact(HashSet<string> scope, Func<string?, string> tableLabel)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# BUSINESS VOCABULARY (from the glossary, saved KPIs and ontology)");
        var metrics = Metrics.Where(m => m.MeasureId != null && (m.TableKey == null || scope.Contains(m.TableKey))).Take(30).ToList();
        if (metrics.Count > 0)
        {
            sb.AppendLine("Business metrics (name -> schema measure id):");
            foreach (var m in metrics) sb.AppendLine($"- {m.Name} -> {m.MeasureId}");
        }
        var rules = RulesByTable().Where(r => r.Key == "*" || scope.Contains(r.Key))
            .SelectMany(r => r.Value.Split('\n')).Take(12).ToList();
        if (rules.Count > 0)
        {
            sb.AppendLine("Business rules (they define what terms and values mean; they are never filters and never exclude records):");
            rules.ForEach(r => sb.AppendLine(Trim(r, 200)));
        }
        var entities = (Ontology?.Entities ?? new()).Where(e => (e.MappedTableIds ?? new()).Any(t => scope.Contains(Key(t)))).Select(e => e.Name).ToList();
        if (entities.Count > 0) sb.AppendLine("Business entities: " + string.Join(", ", entities));
        return sb.ToString();
    }

    private static string Verb(string? v) =>
        string.IsNullOrWhiteSpace(v) ? "relates to" : v.Replace('_', ' ').ToLowerInvariant();

    internal static string Trim(string s, int max)
    {
        s = Regex.Replace(s ?? "", @"\s+", " ").Trim();
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}

/// <summary>
/// Loads the business knowledge behind a dashboard's sources: each product's glossary (users edit these and list
/// their KPIs and rules there), the saved, tested KPIs for its tables, and the product ontology. Then links
/// glossary KPI names to formulas (saved KPI first, then an existing semantic measure).
/// </summary>
public sealed class DashboardBusinessContextService
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _arango;
    private readonly ILogger<DashboardBusinessContextService> _logger;
    private const double MatchThreshold = 0.6;

    public DashboardBusinessContextService(AppDbContext db, ArangoGraphService arango, ILogger<DashboardBusinessContextService> logger)
    {
        _db = db;
        _arango = arango;
        _logger = logger;
    }

    public async Task<DashboardBusinessKnowledge> LoadAsync(OrchestrationContext context)
    {
        var k = new DashboardBusinessKnowledge();
        var views = context.SemanticViews ?? new List<SemanticViewVertex>();
        var tableKeys = views.Select(v => DashboardBusinessKnowledge.Key(v.TableId)).Where(t => t.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var d in context.Datasets ?? new())
            if (d?.Id != null && !string.IsNullOrEmpty(d.Name)) k.TableNames[DashboardBusinessKnowledge.Key(d.Id)] = d.Name;

        // ---- products behind the sources (and the assets of a 360 product) ----
        var sourceIds = new List<long>();
        foreach (var s in context.Sources ?? new())
        {
            var entity = s?.Entity?.ToString()?.Trim();
            if (string.IsNullOrEmpty(entity)) continue;
            var from = s!.From?.Trim().ToLowerInvariant();
            if (from == "repository")
            {
                var repo = entity.Contains('/') ? entity.Split('/')[1] : entity;
                var id = await _db.Products.Where(p => p.RepositoryId == repo).Select(p => (long?)p.Id).FirstOrDefaultAsync();
                if (id != null) sourceIds.Add(id.Value);
            }
            else if (from is "product" or null && long.TryParse(entity, out var pid)) sourceIds.Add(pid);
        }
        var sources = await _db.Products.AsNoTracking().Where(p => sourceIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.Kit, p.Assets, p.RepositoryId, p.Glossary, p.GlossaryGovernanceJson }).ToListAsync();
        var assetIds = sources.SelectMany(p => p.Assets ?? new List<long>()).Distinct().ToList();
        var assets = await _db.Products.AsNoTracking().Where(p => assetIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.Kit, p.Assets, p.RepositoryId, p.Glossary, p.GlossaryGovernanceJson }).ToListAsync();

        foreach (var p in sources.Concat(assets))
        {
            // "Certified sources only": a glossary without a current sign-off is not read
            if (context.CertifiedOnly && !global::Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.IsCertifiedGlossaryJson(p.GlossaryGovernanceJson)) continue;
            var digest = GlossaryParser.Parse(p.Glossary);
            if (digest.IsEmpty) continue;
            var table = DashboardBusinessKnowledge.Key(p.RepositoryId);
            if (string.Equals(p.Kit, "asset", StringComparison.OrdinalIgnoreCase) && table.Length > 0 && tableKeys.Contains(table))
                k.TableGlossaries[table] = (p.Name, digest);
            else if (!string.Equals(p.Kit, "asset", StringComparison.OrdinalIgnoreCase))
                k.ProductGlossaries.Add((p.Name, digest));
        }

        // ---- saved KPIs (tested formulas) and ontology, in parallel ----
        var kpiTask = _arango.GetKpisForTablesAsync(tableKeys);
        var ontologyTasks = sources.Select(p => SafeOntology(p.Id.ToString())).ToList();
        try { k.SavedKpis.AddRange((await kpiTask).Where(UsableKpi).OrderByDescending(x => x.Score)); }
        catch (Exception ex) { _logger.LogWarning(ex, "Saved KPIs could not be loaded for the dashboard."); }
        foreach (var o in await Task.WhenAll(ontologyTasks))
        {
            if (o?.Content?.Entities?.Any() != true) continue;
            if (k.Ontology == null && long.TryParse(o.ProductId, out var pid))
            {
                k.OntologyProductId = pid;
                k.OntologyProductName = sources.FirstOrDefault(p => p.Id == pid)?.Name;
            }
            k.Ontology ??= o.Content;
            k.OntologyStatus ??= o.Certification?.Status == "certified"
                ? $"certified v{o.Certification.CertifiedVersion ?? o.Version}"
                : "draft, not yet certified";
        }

        BuildMetrics(k, views);
        _logger.LogInformation(
            "Dashboard business context: {Glossaries} glossaries, {Kpis} saved KPIs, {Metrics} business metrics, ontology {Ontology}",
            k.TableGlossaries.Count + k.ProductGlossaries.Count, k.SavedKpis.Count, k.Metrics.Count, k.Ontology != null ? k.OntologyStatus : "none");
        return k;
    }

    private async Task<OntologyVertex?> SafeOntology(string productId)
    {
        try { return await _arango.GetOntologyByProductIdAsync(productId); }
        catch { return null; }
    }

    /// <summary>A saved KPI is offered only when it passed validation and has a reusable aggregate expression.</summary>
    private static bool UsableKpi(KPIVertex k) =>
        k.IsValid && !string.IsNullOrWhiteSpace(k.Expression) && !string.IsNullOrWhiteSpace(k.Title)
        && !Regex.IsMatch(k.Expression, @"\b(select|from|group\s+by|over)\b", RegexOptions.IgnoreCase)
        && !IsHousekeeping(k);

    /// <summary>Platform bookkeeping (load times, source files), not business performance.</summary>
    private static bool IsHousekeeping(KPIVertex k) =>
        Regex.IsMatch(k.Title ?? "", @"ingest|latest .*timestamp|source file|record count|records loaded|missing|null rate|relationship share|completeness|duplicate", RegexOptions.IgnoreCase)
        || (k.UsedColumns ?? new()).Any(c => Regex.IsMatch(c ?? "", @"^(_|ingestion_|source_file|load_|etl_)", RegexOptions.IgnoreCase))
        || Regex.IsMatch(k.Expression ?? "", @"ingestion_timestamp|source_file|_silver_", RegexOptions.IgnoreCase);

    private static void BuildMetrics(DashboardBusinessKnowledge k, List<SemanticViewVertex> views)
    {
        var usedKpis = new HashSet<string>();
        var measures = views.SelectMany(v => (v.Measures ?? new()).Where(m => m.IsValid)
            .Select(m => (Table: DashboardBusinessKnowledge.Key(v.TableId), Measure: m))).ToList();

        BusinessMetric FromGlossary(GlossaryKpi g, string? table)
        {
            var metric = new BusinessMetric { Name = g.Name, Category = g.Category, Meaning = g.Meaning, Formula = g.Formula, TableKey = table, Source = "glossary" };

            // 1. a saved, tested KPI with the same business name (same table when the glossary belongs to one)
            var kpi = k.SavedKpis
                .Where(x => table == null || string.Equals(DashboardBusinessKnowledge.Key(x.TableId), table, StringComparison.OrdinalIgnoreCase))
                .Select(x => (Kpi: x, Score: BusinessNames.Similarity(g.Name, x.Title, x.Expression)))
                .Where(x => x.Score >= MatchThreshold).OrderByDescending(x => x.Score).ThenByDescending(x => x.Kpi.Score)
                .Select(x => x.Kpi).FirstOrDefault();
            if (kpi != null)
            {
                usedKpis.Add(kpi.Key ?? kpi.Title);
                metric.Formula = kpi.Expression;
                metric.TableKey = DashboardBusinessKnowledge.Key(kpi.TableId);
                metric.MeasureId = DashboardBusinessKnowledge.MeasureIdFor(kpi);
                metric.Meaning ??= kpi.Description;
                metric.Source = "glossary + saved KPI (tested)";
                return metric;
            }

            // 2. an existing semantic measure with that name, label or synonym
            var measure = measures
                .Where(x => table == null || string.Equals(x.Table, table, StringComparison.OrdinalIgnoreCase))
                .Select(x => (x.Table, x.Measure, Score: Math.Max(
                    new[] { x.Measure.Name, x.Measure.Label }.Max(n => BusinessNames.Similarity(g.Name, n, x.Measure.Expression)) + 0.05,
                    (x.Measure.Synonyms ?? new()).Select(n => BusinessNames.Similarity(g.Name, n, x.Measure.Expression)).DefaultIfEmpty(0).Max())))
                .Where(x => x.Score >= MatchThreshold).OrderByDescending(x => x.Score).FirstOrDefault();
            if (measure.Measure != null)
            {
                metric.Formula = measure.Measure.Expression;
                metric.TableKey = measure.Table;
                metric.MeasureId = measure.Measure.Name;
                metric.Source = "glossary + semantic measure";
            }
            return metric;
        }

        foreach (var (table, (_, g)) in k.TableGlossaries)
            foreach (var kpi in g.Kpis) k.Metrics.Add(FromGlossary(kpi, table));
        foreach (var (_, g) in k.ProductGlossaries)
            foreach (var kpi in g.Kpis) k.Metrics.Add(FromGlossary(kpi, null));

        // Saved KPIs the glossary doesn't name are still business metrics.
        foreach (var kpi in k.SavedKpis.Where(x => !usedKpis.Contains(x.Key ?? x.Title))
                     .GroupBy(x => DashboardBusinessKnowledge.Key(x.TableId))
                     .SelectMany(g => g.OrderByDescending(x => x.Score).Take(3)))
            k.Metrics.Add(new BusinessMetric
            {
                Name = kpi.Title,
                Meaning = kpi.Description,
                Formula = kpi.Expression,
                TableKey = DashboardBusinessKnowledge.Key(kpi.TableId),
                MeasureId = DashboardBusinessKnowledge.MeasureIdFor(kpi),
                Source = "saved KPI (tested)",
            });

        // One entry per business name; prefer the one with a formula.
        var dedup = k.Metrics
            .GroupBy(m => (BusinessNames.Words(m.Name).OrderBy(w => w).Aggregate("", (a, b) => a + " " + b), m.TableKey ?? ""))
            .Select(g => g.OrderByDescending(m => m.MeasureId != null).ThenByDescending(m => m.Formula != null).First())
            .OrderByDescending(m => m.MeasureId != null)
            .ToList();
        // A glossary that only says it "powers" a KPI defined elsewhere adds no formula: keep the defined one, and
        // one entry per formula-less name across tables.
        static string NameKey(BusinessMetric m) => string.Join(" ", BusinessNames.Words(m.Name).OrderBy(w => w));
        var defined = dedup.Where(m => m.MeasureId != null).Select(NameKey).ToHashSet();
        var seenUndefined = new HashSet<string>();
        dedup = dedup.Where(m => m.MeasureId != null || (!defined.Contains(NameKey(m)) && seenUndefined.Add(NameKey(m)))).ToList();
        k.Metrics.Clear();
        k.Metrics.AddRange(dedup);
    }
}
