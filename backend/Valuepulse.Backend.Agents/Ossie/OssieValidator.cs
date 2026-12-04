using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;

namespace Valuepulse.Backend.Agents.Ossie;

/// <summary>What the caller knows about the real tables (optional): physical columns by dataset source.</summary>
public sealed class OssieValidationContext
{
    /// <summary>Source (fully qualified table name) → its physical column names. Sources not listed aren't checked.</summary>
    public Dictionary<string, HashSet<string>> ColumnsBySource { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When set, a dataset whose source isn't one of these is reported (it would be ignored on save).</summary>
    public HashSet<string>? KnownSources { get; set; }
}

public sealed class OssieValidationResult
{
    public List<OssieIssue> Issues { get; } = new();
    /// <summary>The parsed document when the text was readable (it may still have errors).</summary>
    public OssieDocument? Document { get; set; }
    public bool IsValid => Issues.All(i => i.Severity != OssieIssue.Error);
}

/// <summary>
/// Checks Ossie text: YAML syntax, the vendored Apache Ossie JSON schema (core-spec/ossie-schema.json,
/// <see cref="OssieSpec.Version"/>), then the spec's reference rules the schema can't express (names unique, keys
/// and relationship columns name declared fields, metric expressions reference fields that exist).
/// </summary>
public static class OssieValidator
{
    private static readonly Lazy<JsonSchema> Schema = new(LoadSchema);

    private static JsonSchema LoadSchema()
    {
        var asm = typeof(OssieValidator).Assembly;
        using var stream = asm.GetManifestResourceStream("Valuepulse.Backend.Agents.Ossie.ossie-schema.json")
            ?? throw new InvalidOperationException("The Ossie schema resource is missing from the build.");
        using var reader = new StreamReader(stream);
        return JsonSchema.FromText(reader.ReadToEnd());
    }

    public static OssieValidationResult Validate(string text, OssieValidationContext? context = null)
    {
        var result = new OssieValidationResult();
        JsonNode? node;
        try
        {
            node = OssieYaml.ToJson(text);
        }
        catch (OssieParseException ex)
        {
            result.Issues.Add(new OssieIssue(ex.Line != null ? $"line {ex.Line}" : "$", ex.Message, OssieIssue.Error));
            return result;
        }

        // 1. schema
        var eval = Schema.Value.Evaluate(node, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (!eval.IsValid)
        {
            var seen = new HashSet<string>();
            foreach (var d in eval.Details ?? Array.Empty<EvaluationResults>())
            {
                if (d.IsValid || d.Errors == null) continue;
                foreach (var (keyword, message) in d.Errors)
                {
                    var path = ToDotted(d.InstanceLocation.ToString());
                    if (seen.Add(path + "|" + message)) result.Issues.Add(new OssieIssue(path, $"[Schema] {message} ({keyword})", OssieIssue.Error));
                }
            }
            if (result.Issues.Count == 0) result.Issues.Add(new OssieIssue("$", "[Schema] The document doesn't match the Ossie schema.", OssieIssue.Error));
        }

        // 2. semantic rules (on whatever could be read)
        try
        {
            result.Document = OssieYaml.FromJson(node);
        }
        catch (OssieParseException ex)
        {
            if (result.Issues.Count == 0) result.Issues.Add(new OssieIssue("$", ex.Message, OssieIssue.Error));
            return result;
        }
        result.Issues.AddRange(CheckReferences(result.Document, context));
        return result;
    }

    /// <summary>Converts a JSON pointer (/datasets/0/fields/2/name) to a dotted path (datasets[0].fields[2].name).</summary>
    internal static string ToDotted(string pointer)
    {
        if (string.IsNullOrEmpty(pointer) || pointer == "/" || pointer == "#") return "$";
        var parts = pointer.TrimStart('#').Trim('/').Split('/');
        var sb = new System.Text.StringBuilder();
        foreach (var raw in parts)
        {
            var p = raw.Replace("~1", "/").Replace("~0", "~");
            if (p.Length > 0 && p.All(char.IsDigit)) sb.Append('[').Append(p).Append(']');
            else
            {
                if (sb.Length > 0) sb.Append('.');
                sb.Append(p);
            }
        }
        return sb.Length == 0 ? "$" : sb.ToString();
    }

    // ------------------------------------------------------------------ reference rules

    public static List<OssieIssue> CheckReferences(OssieDocument doc, OssieValidationContext? context = null)
    {
        var issues = new List<OssieIssue>();
        void Err(string path, string msg) => issues.Add(new OssieIssue(path, msg, OssieIssue.Error));
        void Warn(string path, string msg) => issues.Add(new OssieIssue(path, msg, OssieIssue.Warning));

        var datasets = doc.Datasets ?? new();
        var fieldsByDataset = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var metricsByDataset = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        Duplicates(datasets.Select((d, i) => (d.Name, $"datasets[{i}].name")), "dataset", "the model", Err);

        for (var i = 0; i < datasets.Count; i++)
        {
            var ds = datasets[i];
            var p = $"datasets[{i}]";
            var fields = ds.Fields ?? new();
            var metrics = ds.Metrics ?? new();
            Duplicates(fields.Select((f, j) => (f.Name, $"{p}.fields[{j}].name")), "field", $"dataset '{ds.Name}'", Err);
            Duplicates(metrics.Select((m, j) => (m.Name, $"{p}.metrics[{j}].name")), "metric", $"dataset '{ds.Name}'", Err);
            var fieldNames = new HashSet<string>(fields.Select(f => f.Name ?? ""), StringComparer.OrdinalIgnoreCase);
            for (var j = 0; j < metrics.Count; j++)
                if (fieldNames.Contains(metrics[j].Name ?? ""))
                    Err($"{p}.metrics[{j}].name", $"Metric '{metrics[j].Name}' has the same name as a field of dataset '{ds.Name}'; fields and metrics share one namespace.");
            if (!string.IsNullOrEmpty(ds.Name))
            {
                fieldsByDataset.TryAdd(ds.Name, fieldNames);
                metricsByDataset.TryAdd(ds.Name, new HashSet<string>(metrics.Select(m => m.Name ?? ""), StringComparer.OrdinalIgnoreCase));
            }

            // keys
            CheckKey(ds.PrimaryKey, $"{p}.primary_key", "primary_key", fieldNames, ds.Name, Err);
            if (ds.UniqueKeys != null)
            {
                var seenKeys = new List<HashSet<string>>();
                for (var k = 0; k < ds.UniqueKeys.Count; k++)
                {
                    var key = ds.UniqueKeys[k] ?? new();
                    CheckKey(key, $"{p}.unique_keys[{k}]", "unique key", fieldNames, ds.Name, Err);
                    var set = new HashSet<string>(key, StringComparer.OrdinalIgnoreCase);
                    if (seenKeys.Any(s => s.SetEquals(set))) Warn($"{p}.unique_keys[{k}]", $"Unique key [{string.Join(", ", key)}] is declared more than once.");
                    seenKeys.Add(set);
                }
            }

            // sources and columns (when the caller knows the real tables)
            if (context?.KnownSources != null && !string.IsNullOrWhiteSpace(ds.Source) && !context.KnownSources.Contains(ds.Source))
                Warn($"{p}.source", $"Source '{ds.Source}' isn't one of this product's tables.");
            HashSet<string>? columns = null;
            if (!string.IsNullOrWhiteSpace(ds.Source)) context?.ColumnsBySource.TryGetValue(ds.Source, out columns);

            for (var j = 0; j < fields.Count; j++)
            {
                var f = fields[j];
                var fp = $"{p}.fields[{j}]";
                var sql = PortableSql(f.Expression);
                if (sql == null) continue;
                if (Aggregate.IsMatch(sql)) Warn($"{fp}.expression.sql", $"Field '{f.Name}' uses an aggregate; fields are row-level (put aggregations in metrics).");
                if (columns != null)
                    foreach (var r in References(sql).Where(r => r.Parts.Length == 1 && !columns.Contains(r.Parts[0])))
                        Warn($"{fp}.expression.sql", $"Field '{f.Name}' refers to '{r.Parts[0]}', which isn't a column of {ds.Source}.");
            }

            // dataset-scoped metrics: unqualified names are this dataset's fields; source.column is a source column
            var fieldNamedSource = fieldNames.Contains("source");
            for (var j = 0; j < metrics.Count; j++)
            {
                var m = metrics[j];
                var mp = $"{p}.metrics[{j}].expression.sql";
                var sql = PortableSql(m.Expression);
                if (sql == null) continue;
                foreach (var r in References(sql))
                {
                    if (r.Parts.Length == 1)
                    {
                        if (!fieldNames.Contains(r.Parts[0]))
                            Err(mp, $"Metric '{m.Name}' refers to '{r.Parts[0]}', which isn't a field of dataset '{ds.Name}' (write source.{r.Parts[0]} for a source column).");
                    }
                    else if (r.Parts.Length == 2 && r.Parts[0].Equals("source", StringComparison.OrdinalIgnoreCase) && !fieldNamedSource)
                    {
                        if (columns != null && !r.InAgg && !columns.Contains(r.Parts[1]))
                            Warn(mp, $"Metric '{m.Name}' refers to source column '{r.Parts[1]}', which isn't a column of {ds.Source}.");
                    }
                    else
                        Err(mp, $"Metric '{m.Name}' refers to '{string.Join(".", r.Parts)}'; a dataset-scoped metric can only use its own dataset's fields. Move it to the model-level metrics.");
                }
            }
        }

        // relationships
        var rels = doc.Relationships ?? new();
        Duplicates(rels.Select((r, i) => (r.Name, $"relationships[{i}].name")), "relationship", "the model", Err);
        for (var i = 0; i < rels.Count; i++)
        {
            var r = rels[i];
            var p = $"relationships[{i}]";
            var fromOk = fieldsByDataset.TryGetValue(r.From ?? "", out var fromFields);
            var toOk = fieldsByDataset.TryGetValue(r.To ?? "", out var toFields);
            if (!fromOk) Err($"{p}.from", $"Relationship '{r.Name}' starts at unknown dataset '{r.From}'.");
            if (!toOk) Err($"{p}.to", $"Relationship '{r.Name}' points at unknown dataset '{r.To}'.");
            var fc = r.FromColumns ?? new();
            var tc = r.ToColumns ?? new();
            if (fc.Count != tc.Count)
                Err(p, $"Relationship '{r.Name}' has {fc.Count} from_columns but {tc.Count} to_columns; they must pair up.");
            for (var k = 0; k < fc.Count; k++)
                if (fromOk && !fromFields!.Contains(fc[k]))
                    Err($"{p}.from_columns[{k}]", $"Relationship '{r.Name}': '{fc[k]}' isn't a field of dataset '{r.From}'.");
            for (var k = 0; k < tc.Count; k++)
                if (toOk && !toFields!.Contains(tc[k]))
                    Err($"{p}.to_columns[{k}]", $"Relationship '{r.Name}': '{tc[k]}' isn't a field of dataset '{r.To}'.");
        }

        // model-scoped metrics: dataset.field, or AGG(dataset.metric)
        var modelMetrics = doc.Metrics ?? new();
        Duplicates(modelMetrics.Select((m, i) => (m.Name, $"metrics[{i}].name")), "metric", "the model", Err);
        for (var i = 0; i < modelMetrics.Count; i++)
        {
            var m = modelMetrics[i];
            var mp = $"metrics[{i}].expression.sql";
            var sql = PortableSql(m.Expression);
            if (sql == null) continue;
            foreach (var r in References(sql))
            {
                if (r.Parts.Length != 2)
                {
                    Err(mp, $"Model metric '{m.Name}' refers to '{string.Join(".", r.Parts)}'; write dataset.field.");
                    continue;
                }
                var (dsName, member) = (r.Parts[0], r.Parts[1]);
                if (!fieldsByDataset.TryGetValue(dsName, out var fnames))
                {
                    Err(mp, $"Model metric '{m.Name}' refers to unknown dataset '{dsName}'.");
                    continue;
                }
                if (r.InAgg)
                {
                    if (!metricsByDataset[dsName].Contains(member))
                        Err(mp, $"Model metric '{m.Name}': AGG({dsName}.{member}) must name a metric of dataset '{dsName}'.");
                }
                else if (!fnames.Contains(member))
                {
                    Err(mp, metricsByDataset[dsName].Contains(member)
                        ? $"Model metric '{m.Name}' uses metric {dsName}.{member} directly; write AGG({dsName}.{member})."
                        : $"Model metric '{m.Name}' refers to '{dsName}.{member}', which isn't a field of dataset '{dsName}'.");
                }
            }
        }
        return issues;
    }

    private static void CheckKey(List<string>? key, string path, string label, HashSet<string> fields, string dataset, Action<string, string> err)
    {
        if (key == null) return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < key.Count; i++)
        {
            if (!fields.Contains(key[i])) err($"{path}[{i}]", $"The {label} of dataset '{dataset}' names '{key[i]}', which isn't a field of the dataset.");
            if (!seen.Add(key[i])) err($"{path}[{i}]", $"The {label} of dataset '{dataset}' names field '{key[i]}' more than once.");
        }
    }

    private static void Duplicates(IEnumerable<(string Name, string Path)> items, string what, string where, Action<string, string> err)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, path) in items)
            if (!string.IsNullOrEmpty(name) && !seen.Add(name)) err(path, $"Duplicate {what} name '{name}' in {where}.");
    }

    private static string? PortableSql(OssieExpression? e) =>
        e?.Sql ?? e?.Dialects?.FirstOrDefault(d => string.Equals(d.Dialect, OssieSpec.PortableDialect, StringComparison.OrdinalIgnoreCase))?.Expression;

    private static readonly Regex Aggregate = new(@"\b(SUM|AVG|COUNT|MIN|MAX|MEDIAN|STDDEV|VARIANCE|AGG)\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ------------------------------------------------------------------ a small SQL reference scanner

    internal readonly record struct Reference(string[] Parts, bool InAgg);

    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "NULL", "IS", "IN", "LIKE", "ILIKE", "BETWEEN", "CASE", "WHEN", "THEN",
        "ELSE", "END", "AS", "DISTINCT", "TRUE", "FALSE", "FILTER", "OVER", "PARTITION", "BY", "ORDER", "ASC", "DESC",
        "INTERVAL", "EXISTS", "ALL", "ANY", "SOME", "NULLS", "FIRST", "LAST", "ROWS", "RANGE", "PRECEDING", "FOLLOWING",
        "UNBOUNDED", "CURRENT", "ROW", "ESCAPE", "COLLATE", "AT", "ZONE", "WITHIN", "GROUP", "IGNORE", "RESPECT",
        // types (CAST(x AS ...)) and date parts (EXTRACT(YEAR FROM x), DATE_TRUNC('month', ...))
        "INT", "INTEGER", "BIGINT", "SMALLINT", "TINYINT", "DECIMAL", "NUMERIC", "NUMBER", "FLOAT", "DOUBLE", "PRECISION", "REAL",
        "VARCHAR", "CHAR", "CHARACTER", "VARYING", "STRING", "TEXT", "BOOLEAN", "BOOL", "DATE", "TIME", "TIMESTAMP", "DATETIME",
        "WITH", "WITHOUT", "YEAR", "QUARTER", "MONTH", "WEEK", "DAY", "HOUR", "MINUTE", "SECOND", "MILLISECOND", "MICROSECOND",
        "DOW", "DOY", "EPOCH", "ISODOW", "ISOYEAR",
    };

    /// <summary>
    /// Column/field references in an expression: identifiers (dotted chains) that aren't keywords, function names,
    /// string literals or numbers. <c>InAgg</c> marks the argument of an AGG(...) call.
    /// </summary>
    internal static List<Reference> References(string sql)
    {
        var refs = new List<Reference>();
        var tokens = Tokenize(sql);
        var aggDepth = new Stack<int>();
        var depth = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Kind == '(') { depth++; continue; }
            if (t.Kind == ')') { if (aggDepth.Count > 0 && aggDepth.Peek() == depth) aggDepth.Pop(); depth--; continue; }
            if (t.Kind != 'i') continue;

            // collect a dotted chain: a.b.c
            var parts = new List<string> { t.Text };
            var quoted = t.Quoted;
            while (i + 2 < tokens.Count && tokens[i + 1].Kind == '.' && tokens[i + 2].Kind == 'i')
            {
                parts.Add(tokens[i + 2].Text);
                quoted |= tokens[i + 2].Quoted;
                i += 2;
            }
            var next = i + 1 < tokens.Count ? tokens[i + 1] : default;
            if (next.Kind == '(' && parts.Count == 1 && !quoted)
            {
                if (t.Text.Equals("AGG", StringComparison.OrdinalIgnoreCase)) aggDepth.Push(depth + 1);
                continue; // function name
            }
            if (parts.Count == 1 && !quoted && Keywords.Contains(parts[0])) continue;
            refs.Add(new Reference(parts.ToArray(), aggDepth.Count > 0));
        }
        return refs;
    }

    private readonly record struct Tok(char Kind, string Text, bool Quoted);

    private static List<Tok> Tokenize(string sql)
    {
        var list = new List<Tok>();
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { while (i < sql.Length && sql[i] != '\n') i++; continue; }
            if (c == '\'')
            {
                i++;
                while (i < sql.Length) { if (sql[i] == '\'') { if (i + 1 < sql.Length && sql[i + 1] == '\'') { i += 2; continue; } break; } i++; }
                i++;
                list.Add(new Tok('s', "", false));
                continue;
            }
            if (c == '"' || c == '`')
            {
                var close = c;
                i++;
                var sb = new System.Text.StringBuilder();
                while (i < sql.Length) { if (sql[i] == close) { if (i + 1 < sql.Length && sql[i + 1] == close) { sb.Append(close); i += 2; continue; } break; } sb.Append(sql[i]); i++; }
                i++;
                list.Add(new Tok('i', sb.ToString(), true));
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] == '_' || sql[i] == '$')) i++;
                list.Add(new Tok('i', sql[start..i], false));
                continue;
            }
            if (char.IsDigit(c))
            {
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] == '.')) i++;
                list.Add(new Tok('n', "", false));
                continue;
            }
            if (c is '(' or ')' or '.') { list.Add(new Tok(c, c.ToString(), false)); i++; continue; }
            list.Add(new Tok('o', c.ToString(), false));
            i++;
        }
        return list;
    }
}
