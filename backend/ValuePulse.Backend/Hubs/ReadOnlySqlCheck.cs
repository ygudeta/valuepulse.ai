using ValuePulse.Backend.Repository.Helper;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>What <see cref="ReadOnlySqlCheck"/> found; each caller words the refusal for its own screen.</summary>
public enum ReadOnlySqlVerdict
{
    /// <summary>One plain read on a platform with a read-only run, confirmed by the strict parse: it may run.</summary>
    Ok,
    /// <summary>No SQL at all.</summary>
    Empty,
    /// <summary>The lexical guard (<see cref="ReadOnlySqlGuard"/>) refused it; the reason says why.</summary>
    Guard,
    /// <summary>The platform has no read-only run (<see cref="ReadOnlyExecution.PlanFor"/>): refused, fail closed.</summary>
    Unsupported,
    /// <summary>The strict sqlglot parse in the platform's own dialect says it is not read-only.</summary>
    NotReadOnly,
    /// <summary>The strict parse could not be done (the checker is down or failed): refused, never allowed by default.</summary>
    Unavailable,
}

/// <summary>The verdict, the guard's or platform's reason when there is one, and the checker's error when it failed.</summary>
public sealed record ReadOnlySqlResult(ReadOnlySqlVerdict Verdict, string? Reason = null, Exception? Error = null)
{
    public bool Ok => Verdict == ReadOnlySqlVerdict.Ok;
}

/// <summary>
/// The one read-only check for SQL that is run for someone without being written by them for that run (verified answers'
/// stored SQL, an AI agent's run_query): the lexical <see cref="ReadOnlySqlGuard"/> for the platform, then refusal when the
/// platform has no read-only run (<see cref="ReadOnlyExecution"/>), then a strict sqlglot parse in that platform's own
/// dialect with no fallback (a checker that is down refuses). Running the SQL is the caller's: it must run read-only
/// (QueryRequestModel.ReadOnlyTransaction) so the engine enforces it too where it can.
/// </summary>
public static class ReadOnlySqlCheck
{
    /// <param name="strictCheck">The strict parse: (sql, sqlglot dialect, ct) → true when read-only. Usually SqlGlotClient.QuerySafeAsync.</param>
    public static async Task<ReadOnlySqlResult> CheckAsync(string? sql, string? platform,
        Func<string, string, CancellationToken, Task<bool>> strictCheck, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sql)) return new(ReadOnlySqlVerdict.Empty);
        if (ReadOnlySqlGuard.Check(sql, platform) is { } why) return new(ReadOnlySqlVerdict.Guard, why);
        if (ReadOnlyExecution.RefusalFor(platform) is { } unsupported) return new(ReadOnlySqlVerdict.Unsupported, unsupported);
        var dialect = ReadOnlyExecution.PlanFor(platform)!.Dialect;
        try
        {
            if (!await strictCheck(sql, dialect, ct)) return new(ReadOnlySqlVerdict.NotReadOnly);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(ReadOnlySqlVerdict.Unavailable, Error: ex);
        }
        return new(ReadOnlySqlVerdict.Ok);
    }
}
