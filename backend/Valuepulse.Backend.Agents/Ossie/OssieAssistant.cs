using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Ossie;

/// <summary>One table the assistant may describe: its dataset source and physical columns (with profile, when known).</summary>
public sealed record OssieAssistTable(string Source, string? Engine, IReadOnlyList<ColumnVertex> Columns);

public sealed class OssieAssistRequest
{
    /// <summary>The current editor text (may be a draft with errors).</summary>
    public string Yaml { get; set; } = "";
    /// <summary>What the person asked for.</summary>
    public string Prompt { get; set; } = "";
    /// <summary>The text selected in the editor, when the request is about that part.</summary>
    public string? Selection { get; set; }
    public List<OssieAssistTable> Tables { get; set; } = new();
}

public sealed class OssieAssistResult
{
    /// <summary>The full revised document (never saved by the assistant).</summary>
    public string Yaml { get; set; } = "";
    /// <summary>One or two sentences on what changed.</summary>
    public string Summary { get; set; } = "";
    /// <summary>Validation of <see cref="Yaml"/> (after the repair attempt, when there was one).</summary>
    public List<OssieIssue> Issues { get; set; } = new();
    /// <summary>Model calls made (1, or 2 when the first reply had errors).</summary>
    public int Attempts { get; set; }
}

/// <summary>
/// The Ossie YAML co-author: asks a model for the whole revised semantic model, validates it, and when the reply has
/// errors asks once more with the errors. The model call and the validation are passed in, so this has no I/O.
/// </summary>
public static class OssieAssistant
{
    private const int MaxYamlChars = 400_000;
    /// <summary>Above this size the model returns only what it changed (a whole large model is more than it can write back).</summary>
    public const int PartialThreshold = 40_000;
    private const int MaxColumnsPerTable = 250;

    /// <summary>The essentials of Apache Ossie 0.3.0.dev0 the model needs to edit a document correctly.</summary>
    public const string Rules = """
        Apache Ossie semantic model rules (spec 0.3.0.dev0, flat model):
        - Root keys: version ("0.3.0.dev0"), name, description, ai_context, datasets (non-empty), relationships, metrics (model-scoped), nonportable_extensions. Nothing else.
        - datasets[]: name, source (the physical table, keep it exactly), primary_key [field names], unique_keys [[...]], description, ai_context, fields, metrics (dataset-scoped), nonportable_extensions.
        - fields[]: name, expression, dimension {is_time: true|false}, label, display_name, description, datatype, ai_context, extended_metadata, nonportable_extensions.
          A field expression is scalar SQL over the source's columns (no aggregation), e.g. expression: {sql: dep_delay}.
        - expression: {sql: "<portable OSSIE_SQL_2026>"} and optionally nonportable_dialects: [{dialect: DATABRICKS|SNOWFLAKE|BIGQUERY|..., expression: "..."}]. At least one of sql / nonportable_dialects.
        - datatype is one of String, Integer, Decimal, Float, Boolean, Date, Time, DateTime, DateTimeTz, Opaque (omit when unknown).
        - dimension.is_time marks a time role (dates, timestamps, months), independent of datatype.
        - Dataset-scoped metrics (datasets[].metrics) aggregate one dataset: reference its fields by bare name (SUM(dep_delay)) or source columns as source.column. Field names and that dataset's metric names share one namespace (no collisions).
        - Model-scoped metrics (root metrics) span datasets: reference fields as dataset.field and dataset metrics only as AGG(dataset.metric).
        - relationships[]: name, from, to (dataset names), from_columns, to_columns (FIELD names declared in those datasets, same count and order), cardinality ManyToOne|OneToMany|OneToOne (default ManyToOne; no many-to-many).
        - ai_context is a string or {instructions, synonyms: [...], examples: [...]}. Put words business users say in synonyms.
        - nonportable_extensions: [{vendor_name, data: {...}}]. Never remove or alter the VALUEPULSE extensions of things you keep (they carry ids, roles and lineage); a new field or metric may omit them or add {vendor_name: VALUEPULSE, data: {role: dimension|measure}}.
        - Names are identifiers: keep every existing name stable (references use them); use snake_case for new ones. Only reference columns that exist in the tables listed below.
        - Change only what was asked; keep everything else exactly as it is (order, wording, comments).
        """;

    /// <summary>Asks for the revision, validates it, retries once with the errors. <paramref name="validate"/> returns the issues of a text.</summary>
    public static async Task<OssieAssistResult> RunAsync(
        OssieAssistRequest request,
        Func<string, CancellationToken, Task<string>> complete,
        Func<string, List<OssieIssue>> validate,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt)) throw new ArgumentException("Say what to change.", nameof(request));

        var partial = request.Yaml.Length > PartialThreshold;
        var raw = await complete(BuildPrompt(request, partial), ct);
        var (yaml, summary) = ParseReply(raw);
        if (partial) yaml = MergeOrNull(request.Yaml, yaml, out _) ?? "";
        var attempts = 1;
        if (string.IsNullOrWhiteSpace(yaml))
            return new OssieAssistResult
            {
                Yaml = request.Yaml, Summary = string.IsNullOrWhiteSpace(summary) ? "PulseIQ didn't return a revised model." : summary,
                Issues = new List<OssieIssue> { new("$", "The reply had no YAML document; nothing changed.", OssieIssue.Warning) }, Attempts = attempts,
            };

        var issues = validate(yaml);
        if (issues.Any(i => i.Severity == OssieIssue.Error))
        {
            attempts++;
            var (fixedYaml, fixedSummary) = ParseReply(await complete(BuildRepairPrompt(request, yaml, issues, partial), ct));
            if (partial) fixedYaml = MergeOrNull(yaml, fixedYaml, out _) ?? "";
            if (!string.IsNullOrWhiteSpace(fixedYaml))
            {
                var fixedIssues = validate(fixedYaml);
                // keep the repair unless it made things worse
                if (CountErrors(fixedIssues) <= CountErrors(issues))
                {
                    yaml = fixedYaml;
                    issues = fixedIssues;
                    if (!string.IsNullOrWhiteSpace(fixedSummary)) summary = fixedSummary;
                }
            }
        }

        issues.AddRange(ExtensionWarnings(request.Yaml, yaml));
        return new OssieAssistResult { Yaml = yaml, Summary = string.IsNullOrWhiteSpace(summary) ? "Revised the semantic model." : summary, Issues = issues, Attempts = attempts };
    }

    private static int CountErrors(List<OssieIssue> issues) => issues.Count(i => i.Severity == OssieIssue.Error);

    public static string BuildPrompt(OssieAssistRequest request, bool partial = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You co-author an Apache Ossie semantic model (YAML) for a data product before a data steward certifies it.");
        sb.AppendLine(Rules);
        sb.AppendLine();
        AppendTables(sb, request.Tables);
        sb.AppendLine("Current document:");
        sb.AppendLine("```yaml");
        sb.AppendLine(Clip(request.Yaml));
        sb.AppendLine("```");
        if (!string.IsNullOrWhiteSpace(request.Selection))
        {
            sb.AppendLine();
            sb.AppendLine("The person selected this part of the document (focus the change there):");
            sb.AppendLine("```yaml");
            sb.AppendLine(Clip(request.Selection!, 8_000));
            sb.AppendLine("```");
        }
        sb.AppendLine();
        sb.AppendLine("Request: " + request.Prompt.Trim());
        sb.AppendLine();
        AppendReplyFormat(sb, partial);
        return sb.ToString();
    }

    public static string BuildRepairPrompt(OssieAssistRequest request, string yaml, List<OssieIssue> issues, bool partial = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Your revised Apache Ossie semantic model has validation errors. Fix them and keep the requested change.");
        sb.AppendLine(Rules);
        sb.AppendLine();
        AppendTables(sb, request.Tables);
        sb.AppendLine("Request: " + request.Prompt.Trim());
        sb.AppendLine();
        sb.AppendLine("Errors (path: message):");
        foreach (var i in issues.Where(i => i.Severity == OssieIssue.Error).Take(40)) sb.AppendLine($"- {i.Path}: {i.Message}");
        sb.AppendLine();
        sb.AppendLine("Your document:");
        sb.AppendLine("```yaml");
        sb.AppendLine(Clip(yaml));
        sb.AppendLine("```");
        sb.AppendLine();
        AppendReplyFormat(sb, partial);
        return sb.ToString();
    }

    private static void AppendReplyFormat(StringBuilder sb, bool partial)
    {
        sb.AppendLine("Reply in exactly this format and nothing else:");
        sb.AppendLine("SUMMARY: <one or two plain sentences on what you changed>");
        sb.AppendLine("```yaml");
        if (partial)
        {
            sb.AppendLine("<ONLY the root keys you changed: `datasets:` listing only the datasets you changed or added, each one COMPLETE (all its fields and metrics, matched by name);");
            sb.AppendLine(" `relationships:` / `metrics:` as the complete new list when you changed them; any other root key you changed. Leave out everything you did not change.>");
        }
        else sb.AppendLine("<the COMPLETE revised document, every dataset, field, metric and relationship, not just the changed part>");
        sb.AppendLine("```");
    }

    /// <summary>
    /// Applies a partial reply to a document: datasets replace the dataset of the same name (or are added), any other
    /// root key replaces that key. Null when either side can't be read.
    /// </summary>
    public static string? MergeOrNull(string document, string patch, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(patch)) return null;
        try
        {
            if (OssieYaml.ToJson(document) is not JsonObject doc || OssieYaml.ToJson(patch) is not JsonObject changes) { error = "not a mapping"; return null; }
            foreach (var (key, value) in changes.ToList())
            {
                if (key == "datasets" && value is JsonArray changed && doc["datasets"] is JsonArray datasets)
                {
                    foreach (var ds in changed.ToList())
                    {
                        if (ds is not JsonObject d) continue;
                        var name = d["name"]?.GetValue<string>();
                        var at = datasets.Select((x, i) => (x, i)).FirstOrDefault(p => p.x?["name"]?.GetValue<string>() == name && name != null);
                        var copy = d.DeepClone();
                        if (at.x != null) datasets[at.i] = copy;
                        else datasets.Add(copy);
                    }
                }
                else doc[key] = value?.DeepClone();
            }
            return OssieYaml.ToYaml(doc);
        }
        catch (Exception ex) when (ex is OssieParseException or InvalidOperationException or FormatException)
        {
            error = ex.Message;
            return null;
        }
    }

    private static void AppendTables(StringBuilder sb, List<OssieAssistTable> tables)
    {
        if (tables.Count == 0) return;
        sb.AppendLine("Tables (physical columns: type, profile, meaning):");
        foreach (var t in tables)
        {
            sb.AppendLine($"- {t.Source}{(string.IsNullOrWhiteSpace(t.Engine) ? "" : $" ({t.Engine})")}");
            foreach (var c in t.Columns.Where(c => !string.IsNullOrWhiteSpace(c.Name)).Take(MaxColumnsPerTable))
                sb.AppendLine("    " + DescribeColumn(c));
        }
        sb.AppendLine();
    }

    /// <summary>One compact line per column: name, type, keys, profile, a few values, meaning.</summary>
    public static string DescribeColumn(ColumnVertex c)
    {
        var parts = new List<string> { $"{c.Name} {c.DataType}".Trim() };
        if (c.IsPrimaryKey) parts.Add("PK");
        if (c.IsForeignKey && !string.IsNullOrWhiteSpace(c.ReferencedTable)) parts.Add($"FK→{c.ReferencedTable}.{c.ReferencedColumn}");
        var p = c.DataProfile;
        if (p != null)
        {
            var prof = new List<string>();
            if (p.Distinct != null) prof.Add($"{p.Distinct} distinct");
            if (p.EmptyPct is > 0) prof.Add($"{p.EmptyPct:0.#}% empty");
            if (p.Min != null || p.Max != null) prof.Add($"{p.Min}..{p.Max}");
            if (prof.Count > 0) parts.Add(string.Join(", ", prof));
        }
        if (c.Values?.Count > 0)
            parts.Add("values: " + string.Join(", ", c.Values.Take(6).Select(v => string.IsNullOrWhiteSpace(v.Meaning) ? v.Value : $"{v.Value}={v.Meaning}")));
        var meaning = c.Facts?.Label ?? c.SemanticProfile?.Description ?? c.BusinessMeaning ?? c.Description;
        if (!string.IsNullOrWhiteSpace(meaning)) parts.Add("— " + Clip(meaning!.Replace('\n', ' '), 160));
        return string.Join(" | ", parts);
    }

    private static readonly Regex Fence = new(@"```[ \t]*(?:ya?ml|json)?[ \t]*\r?\n(?<body>[\s\S]*?)\r?\n?```", RegexOptions.IgnoreCase);
    private static readonly Regex SummaryLine = new(@"^\s*\**\s*summary\s*\**\s*:\s*\**\s*(?<s>.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <summary>Splits a reply into the YAML document (the largest fenced block, or the bare text when it is YAML) and the summary.</summary>
    public static (string Yaml, string Summary) ParseReply(string? raw)
    {
        raw = (raw ?? "").Trim();
        if (raw.Length == 0) return ("", "");
        var blocks = Fence.Matches(raw).Select(m => m.Groups["body"].Value).ToList();
        string yaml;
        string rest;
        if (blocks.Count > 0)
        {
            yaml = blocks.OrderByDescending(b => b.Length).First();
            rest = Fence.Replace(raw, "");
        }
        else
        {
            // no fence: the document starts at its first root key
            var start = Regex.Match(raw, @"^(version|name|datasets|relationships|metrics)\s*:", RegexOptions.Multiline);
            if (!start.Success) return ("", SummaryOf(raw));
            yaml = raw[start.Index..];
            rest = raw[..start.Index];
        }
        yaml = yaml.Trim('\r', '\n');
        if (!Regex.IsMatch(yaml, @"^\s*(datasets|version|name|relationships|metrics|description|ai_context)\s*:", RegexOptions.Multiline)) return ("", SummaryOf(raw));
        return (yaml + "\n", SummaryOf(rest));
    }

    private static string SummaryOf(string text)
    {
        var m = SummaryLine.Match(text);
        var s = m.Success ? m.Groups["s"].Value : text;
        s = Regex.Replace(s.Replace("**", ""), @"\s+", " ").Trim();
        return Clip(s, 600);
    }

    /// <summary>Warns when the revision has fewer VALUEPULSE extensions than the original (ids and lineage would be lost on save).</summary>
    public static List<OssieIssue> ExtensionWarnings(string before, string after)
    {
        var was = CountVendor(before);
        var now = CountVendor(after);
        return now < was
            ? new List<OssieIssue> { new("nonportable_extensions", $"The revision dropped {was - now} VALUEPULSE extension(s); check that nothing you keep lost its ids or roles.", OssieIssue.Warning) }
            : new List<OssieIssue>();
    }

    private static int CountVendor(string text) => Regex.Matches(text ?? "", @"vendor_name\s*:\s*[""']?" + OssieSpec.Vendor + @"\b").Count;

    private static string Clip(string s, int max = MaxYamlChars) => s.Length <= max ? s : s[..max] + "\n# … (truncated)";
}
