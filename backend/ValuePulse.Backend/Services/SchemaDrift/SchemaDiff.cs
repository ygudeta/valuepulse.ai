using System.Text.Json;

namespace ValuePulse.Backend.API.Services.SchemaDrift;

public sealed record SchemaColumn(string Name, string Type, string? Nullable);

/// <summary>kind: added, removed, retyped, dropped (a whole table). Breaking = something built on it can stop working.</summary>
public sealed record SchemaChange(string Kind, string Column, string? From, string? To, bool Breaking);

/// <summary>The outcome of judging a refresh before it is compared: ok, failed (nothing usable) or suspect (too much missing to trust).</summary>
public sealed record RefreshVerdict(string Status, string? Reason);

/// <summary>
/// Pure rules of schema drift: what differs between two snapshots, which differences are breaking, and when a refresh is not
/// trustworthy enough to report anything missing (a failed or partial refresh must never look like mass deletion).
/// </summary>
public static class SchemaDiff
{
    private static readonly string[] IntLadder = { "smallint", "integer", "bigint" };
    private static readonly string[] FloatLadder = { "real", "double precision" };
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Norm(string? t)
    {
        var x = System.Text.RegularExpressions.Regex.Replace((t ?? "").Trim().ToLowerInvariant(), @"\s+", " ");
        x = System.Text.RegularExpressions.Regex.Replace(x, @"\s*\(\s*", "(");
        x = System.Text.RegularExpressions.Regex.Replace(x, @"\s*\)", ")");
        x = System.Text.RegularExpressions.Regex.Replace(x, @"^varchar\b", "character varying");
        return x switch
        {
            "int" or "int4" or "int32" => "integer",
            "int2" => "smallint",
            "int8" or "int64" => "bigint",
            "float4" => "real",
            "float8" or "double" or "float" => "double precision",
            "string" => "text",
            _ => x,
        };
    }

    /// <summary>
    /// Text types as (fixed width?, max length; null = unbounded). text and an unbounded varchar hold any string;
    /// varchar(n) holds up to n characters; char(n) is fixed width. Null when the type is not a text type.
    /// </summary>
    private static (bool Fixed, int? Length)? TextKind(string norm)
    {
        if (norm == "text") return (false, null);
        var m = System.Text.RegularExpressions.Regex.Match(norm, @"^(character varying|character|char|bpchar)(?:\((\d+)\))?$");
        if (!m.Success) return null;
        var fixedWidth = m.Groups[1].Value != "character varying";
        int? len = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : fixedWidth ? 1 : null;
        return (fixedWidth, len);
    }

    /// <summary>
    /// A retype that keeps every old value valid: a wider integer or float, any integer to numeric, or a text type that holds at
    /// least as much (varchar(n) or char to text, varchar(n) to a longer varchar, text to an unbounded varchar). text to
    /// varchar(n) or char can cut values, so it is breaking.
    /// </summary>
    public static bool IsWidening(string? from, string? to)
    {
        var a = Norm(from);
        var b = Norm(to);
        if (a == b) return true;
        var ia = Array.IndexOf(IntLadder, a);
        var ib = Array.IndexOf(IntLadder, b);
        if (ia >= 0 && ib > ia) return true;
        if (ia >= 0 && b is "numeric" or "decimal") return true;
        var fa = Array.IndexOf(FloatLadder, a);
        var fb = Array.IndexOf(FloatLadder, b);
        if (fa >= 0 && fb > fa) return true;
        if (TextKind(a) is { } ta && TextKind(b) is { } tb)
        {
            if (tb.Fixed) return false; // padding to a fixed width changes values
            return tb.Length == null || (ta.Length != null && ta.Length <= tb.Length);
        }
        return false;
    }

    /// <summary>Added (safe), removed (breaking), retyped (breaking unless widening). Compared by column name, ignoring case.</summary>
    public static List<SchemaChange> Diff(IReadOnlyCollection<SchemaColumn> before, IReadOnlyCollection<SchemaColumn> after)
    {
        var old = before.GroupBy(c => c.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var now = after.GroupBy(c => c.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var changes = new List<SchemaChange>();
        foreach (var (k, c) in now.OrderBy(x => x.Key))
        {
            if (!old.TryGetValue(k, out var o)) changes.Add(new SchemaChange("added", c.Name, null, c.Type, false));
            else if (!string.Equals(Norm(o.Type), Norm(c.Type), StringComparison.Ordinal))
                changes.Add(new SchemaChange("retyped", c.Name, o.Type, c.Type, !IsWidening(o.Type, c.Type)));
        }
        foreach (var (k, o) in old.OrderBy(x => x.Key))
            if (!now.ContainsKey(k)) changes.Add(new SchemaChange("removed", o.Name, o.Type, null, true));
        return changes;
    }

    /// <summary>
    /// Is this refresh safe to compare? Nothing seen at all is a failed refresh. When half or more of the tables known before
    /// are missing (and there were at least <paramref name="minKnown"/>) the run is suspect: removals are not reported.
    /// </summary>
    public static RefreshVerdict Judge(int knownBefore, int seenNow, bool runFailed, string? error, int minKnown = 5)
    {
        if (runFailed) return new RefreshVerdict("failed", FailedMessage);
        if (seenNow == 0) return new RefreshVerdict("failed", "The refresh returned no tables, so nothing was compared.");
        if (knownBefore >= minKnown && seenNow * 2 < knownBefore)
            return new RefreshVerdict("suspect", $"Only {seenNow} of {knownBefore} known tables came back; removals were not reported.");
        return new RefreshVerdict("ok", null);
    }

    /// <summary>
    /// A change that has not happened yet ("what if"): the latest columns compared with the same columns after the action, using
    /// the same <see cref="Diff"/> rules as a real refresh. Null when the column is not in <paramref name="current"/>.
    /// A retype with no new type given counts as breaking.
    /// </summary>
    public static List<SchemaChange>? Proposed(IReadOnlyCollection<SchemaColumn> current, string action, string column, string? newType, string? newName = null)
    {
        var existing = current.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase));
        if (existing == null) return null;
        switch (action)
        {
            case "retype":
                if (string.IsNullOrWhiteSpace(newType)) return new() { new SchemaChange("retyped", existing.Name, existing.Type, null, true) };
                return Diff(current, current.Select(c => ReferenceEquals(c, existing) ? c with { Type = newType.Trim() } : c).ToList());
            case "rename":
                var to = string.IsNullOrWhiteSpace(newName) || string.Equals(newName.Trim(), existing.Name, StringComparison.OrdinalIgnoreCase) ? existing.Name + "_renamed" : newName.Trim();
                return Diff(current, current.Select(c => ReferenceEquals(c, existing) ? c with { Name = to } : c).ToList());
            default:
                return Diff(current, current.Where(c => !ReferenceEquals(c, existing)).ToList());
        }
    }

    /// <summary>
    /// What an impact check must cover for these changes: nothing (Columns null) when nothing breaks, the whole table
    /// (empty list) when the table was dropped, else the columns of the breaking changes. Shared by real and what-if changes.
    /// </summary>
    public static IReadOnlyCollection<string>? ImpactColumns(IReadOnlyCollection<SchemaChange> changes)
    {
        if (changes.Any(x => x.Kind == "dropped")) return Array.Empty<string>();
        var cols = changes.Where(x => x.Breaking && x.Column != "").Select(x => x.Column).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return cols.Count == 0 ? null : cols;
    }

    /// <summary>The words shown for a refresh that did not give a usable result; the raw error is only logged.</summary>
    public const string FailedMessage = "The metadata refresh failed.";

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    public static List<T> ReadList<T>(string? json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<T>>(json, Json) ?? new(); }
        catch (JsonException) { return new(); }
    }
}
