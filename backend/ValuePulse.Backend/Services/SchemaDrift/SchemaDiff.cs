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

    private static string Norm(string? t) => (t ?? "").Trim().ToLowerInvariant() switch
    {
        "int" or "int4" or "int32" => "integer",
        "int2" => "smallint",
        "int8" or "int64" => "bigint",
        "float4" => "real",
        "float8" or "double" or "float" => "double precision",
        var x => x,
    };

    /// <summary>A retype that keeps every old value valid: a wider integer or float, any integer to numeric, a bounded text to text.</summary>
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
        if ((a is "character varying" or "varchar" or "character" or "char") && b == "text") return true;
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
        if (runFailed) return new RefreshVerdict("failed", string.IsNullOrWhiteSpace(error) ? "The refresh failed." : error);
        if (seenNow == 0) return new RefreshVerdict("failed", "The refresh returned no tables, so nothing was compared.");
        if (knownBefore >= minKnown && seenNow * 2 < knownBefore)
            return new RefreshVerdict("suspect", $"Only {seenNow} of {knownBefore} known tables came back; removals were not reported.");
        return new RefreshVerdict("ok", null);
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    public static List<T> ReadList<T>(string? json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<T>>(json, Json) ?? new(); }
        catch (JsonException) { return new(); }
    }
}
