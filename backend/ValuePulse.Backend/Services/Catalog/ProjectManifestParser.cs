using System.Text;
using System.Text.Json;

namespace ValuePulse.Backend.API.Services.Catalog;

/// <summary>A file was refused: the message is plain and safe to show. Nothing is stored for a refused file.</summary>
public sealed class ManifestRejectedException : Exception
{
    public ManifestRejectedException(string message) : base(message) { }
}

public sealed record ManifestColumn(string Name, string Description);
public sealed record ManifestModel(string UniqueId, string Database, string Schema, string Name, string Description,
    List<string> Tags, List<ManifestColumn> Columns, List<string> DependsOn);
public sealed record ManifestRelation(string Database, string Schema, string Name);
public sealed record ManifestTest(string UniqueId, string Name, string ModelId, string? Column);

public sealed class ParsedManifest
{
    public string Project { get; init; } = "";
    public List<ManifestModel> Models { get; } = new();
    /// <summary>Sources (tables the project reads), by unique id.</summary>
    public Dictionary<string, ManifestRelation> Sources { get; } = new();
    public List<ManifestTest> Tests { get; } = new();
    /// <summary>unique id of a test → passed | failed | warning | unknown (empty when no run results were given).</summary>
    public Dictionary<string, string> TestStatus { get; } = new();
    public bool HasRunResults { get; set; }
}

/// <summary>
/// Reads a transformation project's manifest (and optionally its run results) as data. Strict: a size limit, a depth limit,
/// count and length limits, and a wrong shape is refused as a whole. Text is only ever stored and shown; it is never executed,
/// evaluated or followed as an instruction.
/// </summary>
public static class ProjectManifestParser
{
    public const int MaxManifestBytes = 5 * 1024 * 1024;
    public const int MaxResultsBytes = 2 * 1024 * 1024;
    public const int MaxDepth = 32;
    public const int MaxNodes = 5000;
    public const int MaxColumns = 1000;
    public const int MaxTags = 100;
    public const int MaxDepends = 500;
    public const int MaxResults = 20000;
    public const int MaxText = 10000;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = MaxDepth, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow };

    private static JsonDocument Open(byte[] bytes, string what, int max)
    {
        if (bytes.Length == 0) throw new ManifestRejectedException($"The {what} file is empty.");
        if (bytes.Length > max) throw new ManifestRejectedException($"The {what} file is larger than the {max / (1024 * 1024)} MB limit. Nothing was imported.");
        try { return JsonDocument.Parse(bytes, Options); }
        catch (JsonException) { throw new ManifestRejectedException($"The {what} file is not valid JSON (or is nested too deeply). Nothing was imported."); }
    }

    private static string Clean(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) if (ch >= ' ' || ch is '\n' or '\t') sb.Append(ch);
        return sb.ToString();
    }

    private static string Text(JsonElement o, string prop, bool required, string what)
    {
        if (!o.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null)
            return required ? throw Shape(what) : "";
        if (v.ValueKind != JsonValueKind.String) throw Shape(what);
        var s = v.GetString() ?? "";
        if (s.Length > MaxText) throw new ManifestRejectedException($"A text in the {what} is longer than {MaxText} characters. Nothing was imported.");
        s = Clean(s);
        if (required && s.Trim().Length == 0) throw Shape(what);
        return s;
    }

    private static ManifestRejectedException Shape(string what) =>
        new($"The file does not look like a project {what}: a field is missing or has the wrong type. Nothing was imported.");

    private static JsonElement Obj(JsonElement o, string prop, bool required, string what)
    {
        if (o.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Object) return v;
        if (o.TryGetProperty(prop, out var n) && n.ValueKind == JsonValueKind.Null && !required) return default;
        if (!o.TryGetProperty(prop, out _) && !required) return default;
        throw Shape(what);
    }

    private static List<string> Strings(JsonElement o, string prop, int max, string what)
    {
        var list = new List<string>();
        if (!o.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null) return list;
        if (v.ValueKind != JsonValueKind.Array) throw Shape(what);
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String) throw Shape(what);
            if (list.Count >= max) throw new ManifestRejectedException($"The {what} has more than {max} entries in a list. Nothing was imported.");
            var s = Clean(e.GetString() ?? "").Trim();
            if (s.Length > 300) throw new ManifestRejectedException($"A name in the {what} is too long. Nothing was imported.");
            if (s.Length > 0) list.Add(s);
        }
        return list;
    }

    public static ParsedManifest Parse(byte[] manifest, byte[]? runResults)
    {
        using var doc = Open(manifest, "manifest", MaxManifestBytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Object)
            throw Shape("manifest");
        var meta = Obj(root, "metadata", false, "manifest");
        var project = meta.ValueKind == JsonValueKind.Object ? Text(meta, "project_name", false, "manifest").Trim() : "";
        if (project.Length > 200) project = project[..200];
        if (project.Length == 0) project = "project";
        var parsed = new ParsedManifest { Project = project, HasRunResults = runResults != null };

        var count = 0;
        foreach (var p in nodes.EnumerateObject())
        {
            if (++count > MaxNodes) throw new ManifestRejectedException($"The manifest has more than {MaxNodes} nodes. Nothing was imported.");
            var n = p.Value;
            if (n.ValueKind != JsonValueKind.Object) throw Shape("manifest");
            var type = Text(n, "resource_type", false, "manifest");
            if (type is "model" or "seed" or "snapshot")
            {
                var cols = new List<ManifestColumn>();
                var c = Obj(n, "columns", false, "manifest");
                if (c.ValueKind == JsonValueKind.Object)
                    foreach (var cp in c.EnumerateObject())
                    {
                        if (cols.Count >= MaxColumns) throw new ManifestRejectedException($"A model has more than {MaxColumns} columns. Nothing was imported.");
                        if (cp.Value.ValueKind != JsonValueKind.Object) throw Shape("manifest");
                        var cn = Text(cp.Value, "name", false, "manifest").Trim();
                        if (cn.Length == 0) cn = Clean(cp.Name).Trim();
                        cols.Add(new ManifestColumn(cn, Text(cp.Value, "description", false, "manifest")));
                    }
                var dep = Obj(n, "depends_on", false, "manifest");
                var depends = dep.ValueKind == JsonValueKind.Object ? Strings(dep, "nodes", MaxDepends, "manifest") : new List<string>();
                var name = Text(n, "name", true, "manifest");
                var alias = Text(n, "alias", false, "manifest").Trim();
                parsed.Models.Add(new ManifestModel(Clean(p.Name), Text(n, "database", false, "manifest").Trim(), Text(n, "schema", true, "manifest").Trim(),
                    alias.Length > 0 ? alias : name.Trim(), Text(n, "description", false, "manifest"), Strings(n, "tags", MaxTags, "manifest"), cols, depends));
            }
            else if (type == "test")
            {
                var attached = Text(n, "attached_node", false, "manifest");
                if (attached.Length == 0)
                {
                    var dep = Obj(n, "depends_on", false, "manifest");
                    attached = dep.ValueKind == JsonValueKind.Object ? Strings(dep, "nodes", MaxDepends, "manifest").FirstOrDefault(x => x.StartsWith("model.") || x.StartsWith("seed.") || x.StartsWith("snapshot.")) ?? "" : "";
                }
                var col = Text(n, "column_name", false, "manifest").Trim();
                parsed.Tests.Add(new ManifestTest(Clean(p.Name), Text(n, "name", true, "manifest").Trim(), attached, col.Length == 0 ? null : col));
            }
        }

        var src = Obj(root, "sources", false, "manifest");
        if (src.ValueKind == JsonValueKind.Object)
            foreach (var p in src.EnumerateObject())
            {
                if (++count > MaxNodes * 2) throw new ManifestRejectedException("The manifest has too many sources. Nothing was imported.");
                if (p.Value.ValueKind != JsonValueKind.Object) throw Shape("manifest");
                var ident = Text(p.Value, "identifier", false, "manifest").Trim();
                parsed.Sources[Clean(p.Name)] = new ManifestRelation(Text(p.Value, "database", false, "manifest").Trim(), Text(p.Value, "schema", true, "manifest").Trim(),
                    ident.Length > 0 ? ident : Text(p.Value, "name", true, "manifest").Trim());
            }

        if (runResults != null) ParseResults(runResults, parsed);
        return parsed;
    }

    private static void ParseResults(byte[] bytes, ParsedManifest into)
    {
        using var doc = Open(bytes, "run results", MaxResultsBytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            throw Shape("run results");
        var n = 0;
        foreach (var r in results.EnumerateArray())
        {
            if (++n > MaxResults) throw new ManifestRejectedException($"The run results have more than {MaxResults} entries. Nothing was imported.");
            if (r.ValueKind != JsonValueKind.Object) throw Shape("run results");
            var id = Text(r, "unique_id", true, "run results");
            into.TestStatus[id] = StatusOf(Text(r, "status", false, "run results"));
        }
    }

    public static string StatusOf(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "pass" or "success" or "passed" => "passed",
        "fail" or "error" or "failed" => "failed",
        "warn" or "warning" => "warning",
        _ => "unknown",
    };
}
