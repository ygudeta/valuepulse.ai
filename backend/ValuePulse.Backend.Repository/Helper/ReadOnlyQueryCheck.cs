namespace ValuePulse.Backend.Repository.Helper;

/// <summary>
/// The lexical read-only check (one statement, SELECT or WITH only) lives in the API project; the repositories of sources that
/// must refuse writes before anything reaches the engine (MariaDB, ClickHouse) call it through this hook, which Program sets at
/// start-up. Until it is set every such query is refused (fail closed).
/// </summary>
public static class ReadOnlyQueryCheck
{
    /// <summary>(sql, platform) → why the SQL isn't a single read-only query; null when it is.</summary>
    public static Func<string?, string?, string?>? Guard { get; set; }

    public static bool AppliesTo(string? platform) =>
        string.Equals(platform, "mariadb", StringComparison.OrdinalIgnoreCase) || string.Equals(platform, "clickhouse", StringComparison.OrdinalIgnoreCase);

    /// <summary>The plain-words refusal for a write, DDL or multi-statement query on a read-only connection; null to go on.</summary>
    public static string? Refusal(string? platform, string? sql)
    {
        if (!AppliesTo(platform)) return null;
        var engine = string.Equals(platform, "clickhouse", StringComparison.OrdinalIgnoreCase) ? "ClickHouse" : "MariaDB";
        var guard = Guard;
        if (guard == null) return $"This {engine} connection is read-only, and the read-only check isn't available right now, so the query wasn't run.";
        var why = guard(sql, platform);
        return why == null
            ? null
            : $"This {engine} connection is read-only: only a single SELECT query can run, nothing was changed. {why}";
    }
}
