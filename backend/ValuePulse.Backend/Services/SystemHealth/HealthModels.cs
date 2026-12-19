using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.SystemHealth;

public static class HealthStates
{
    public const string Healthy = "healthy", Failing = "failing", NotSetUp = "not_set_up";
    /// <summary>Listed but not checked yet: only when there are more connections or engines than are checked on opening the page.</summary>
    public const string NotChecked = "not_checked";
}

/// <summary>A plain cause and one suggested fix. Every text shown on the System health page comes from here: never from an exception.</summary>
public sealed record HealthCause(string Code, string Message, string Fix);

/// <summary>Thrown by a source when it already knows the plain cause.</summary>
public sealed class HealthProbeException : Exception
{
    public HealthCause Cause { get; }
    public HealthProbeException(HealthCause cause) : base(cause.Code) => Cause = cause;
}

/// <summary>
/// The fixed vocabulary. Raw errors (which can hold passwords, connection strings, host names and stack traces) are only
/// read to pick one of these; they are never copied into a response.
/// </summary>
public static class HealthCauses
{
    public static readonly HealthCause Ok = new("ok", "Reachable and answering.", "Nothing to do.");
    public static readonly HealthCause Refused = new("refused", "Connection refused: nothing is listening at the configured address and port.",
        "Start the service, or correct the host and port in its settings, then press Check now.");
    public static readonly HealthCause TimedOut = new("timed_out", "The check timed out: no answer within 10 seconds.",
        "Check that the host is running and that a firewall is not dropping the connection, then press Check now.");
    public static readonly HealthCause HostNotFound = new("host_not_found", "The host name could not be found.",
        "Check the spelling of the host name and that this server can resolve it, then press Check now.");
    public static readonly HealthCause Rejected = new("rejected", "The service rejected the sign-in.",
        "Open the connection, enter the current user name and password, save, then press Check now.");
    public static readonly HealthCause Tls = new("tls", "A secure connection could not be set up.",
        "Check the certificate and the secure-connection setting of the service, then press Check now.");
    public static readonly HealthCause Unreachable = new("unreachable", "The address could not be reached from this server.",
        "Check the network route and the address, then press Check now.");
    public static readonly HealthCause BadAddress = new("bad_address", "The configured address is not valid.",
        "Correct the address in the settings, then press Check now.");
    public static readonly HealthCause DatabaseDown = new("database_down", "The database did not accept a connection.",
        "Check that the database is running and that the server's database settings are correct.");
    public static readonly HealthCause Unknown = new("unknown", "The check failed for a reason that is not shown here.",
        "Press Check now once more; if it keeps failing, see the server log for this time.");
    public static readonly HealthCause TaskFailed = new("task_failed", "The task failed for a reason that is not shown here.",
        "Open the run in its own page for the steps, or run the task again.");

    public static readonly HealthCause NotChecked = new("not_checked", "Not checked yet: only the first 100 are checked when the page opens.",
        "Press Check now on this row, or Check the rest above the list.");

    public static HealthCause NotSetUp(string what, string fix) => new("not_set_up", what, fix);

    private static HealthCause? FromSocket(SocketError e) => e switch
    {
        SocketError.ConnectionRefused => Refused,
        SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => HostNotFound,
        SocketError.TimedOut => TimedOut,
        SocketError.NetworkUnreachable or SocketError.HostUnreachable or SocketError.NetworkDown or SocketError.HostDown => Unreachable,
        _ => null,
    };

    // NonBacktracking: the text can come from a driver or a stored job error
    private static readonly (Regex Pattern, HealthCause Cause)[] Words =
    {
        (Rx("refused|actively refused|connection reset"), Refused),
        (Rx("timed out|timeout|time out|deadline"), TimedOut),
        (Rx("no such host|name or service not known|name resolution|could not resolve|host not found|nodename nor servname|unknown host"), HostNotFound),
        (Rx("password|authentication|login failed|access denied|permission denied|unauthori[sz]ed|forbidden|invalid credentials|\\b40[13]\\b"), Rejected),
        (Rx("\\bssl\\b|\\btls\\b|certificate"), Tls),
        (Rx("unreachable|no route to host|network is down"), Unreachable),
    };

    private static Regex Rx(string p) => new(p, RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Picks the plain cause for an error text. The text itself is dropped.</summary>
    public static HealthCause FromMessage(string? text, HealthCause? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback ?? Unknown;
        var t = text.Length > 2000 ? text[..2000] : text;
        foreach (var (pattern, cause) in Words) if (pattern.IsMatch(t)) return cause;
        return fallback ?? Unknown;
    }

    /// <summary>Picks the plain cause for an exception and its inner exceptions. The message and stack are dropped.</summary>
    public static HealthCause FromException(Exception? ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            switch (e)
            {
                case HealthProbeException h: return h.Cause;
                case SocketException s when FromSocket(s.SocketErrorCode) is { } c: return c;
                case TimeoutException or OperationCanceledException: return TimedOut;
                case AuthenticationException: return Tls;
                case UriFormatException: return BadAddress;
            }
        }
        for (var e = ex; e != null; e = e.InnerException)
        {
            var c = FromMessage(e.Message, Unknown);
            if (c != Unknown) return c;
        }
        return Unknown;
    }
}

public sealed record HealthOutcome(string State, HealthCause Cause)
{
    public static HealthOutcome Healthy() => new(HealthStates.Healthy, HealthCauses.Ok);
    public static HealthOutcome Fail(HealthCause cause) => new(HealthStates.Failing, cause);
    public static HealthOutcome NotSet(HealthCause cause) => new(HealthStates.NotSetUp, cause);
}

public sealed record HealthEntry(HealthOutcome Outcome, DateTime CheckedAt);

/// <summary>What the API returns for one row. Only fixed texts, names the admin typed, and times.</summary>
public sealed record HealthRow(string Key, string Group, string Name, string State, DateTime? CheckedAt, string Cause, string CauseCode, string Fix, string? SetUpLink);

/// <summary>A recent failed job or agent event, with the connection or engine behind it when known.</summary>
public sealed record HealthEvent(string Kind, string Id, string Name, DateTime At, string Cause, string CauseCode, string Fix, string? RelatedKey, string? RelatedName);

public sealed record HealthReport(List<HealthRow> Rows, List<HealthEvent> Events, int CacheSeconds);

/// <summary>
/// Results are kept in memory for a short time. One check per row runs at a time; a second request for the same row
/// waits and reuses the answer. No timer and no hosted service: a check only runs when someone asks.
/// </summary>
public sealed class SystemHealthCache
{
    public TimeSpan Ttl { get; set; } = TimeSpan.FromSeconds(120);
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    private readonly ConcurrentDictionary<string, HealthEntry> _entries = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    public HealthEntry? Peek(string key) => _entries.TryGetValue(key, out var e) ? e : null;

    public async Task<HealthEntry> RunAsync(string key, bool force, Func<CancellationToken, Task<HealthOutcome>> run, CancellationToken ct)
    {
        var asked = Now();
        if (!force && _entries.TryGetValue(key, out var fresh) && asked - fresh.CheckedAt < Ttl) return fresh;
        var gate = _gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            // someone else finished a check while we waited: that answer is as good as ours
            if (_entries.TryGetValue(key, out var e) && (force ? e.CheckedAt >= asked : asked - e.CheckedAt < Ttl)) return e;
            var outcome = await RunWithTimeoutAsync(run, Timeout, ct);
            var entry = new HealthEntry(outcome, Now());
            _entries[key] = entry;
            return entry;
        }
        finally { gate.Release(); }
    }

    /// <summary>Runs one check. Anything that goes wrong becomes a Failing outcome with a plain cause; a request cancelled by the caller still cancels.</summary>
    public static async Task<HealthOutcome> RunWithTimeoutAsync(Func<CancellationToken, Task<HealthOutcome>> run, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        Task<HealthOutcome> task;
        try { task = run(cts.Token); }
        catch (Exception ex) { return HealthOutcome.Fail(HealthCauses.FromException(ex)); }
        try
        {
            // a check that ignores its token is still cut off at the timeout
            var done = await Task.WhenAny(task, Task.Delay(timeout, ct));
            ct.ThrowIfCancellationRequested();
            if (done != task)
            {
                _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return HealthOutcome.Fail(HealthCauses.TimedOut);
            }
            return await task;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return HealthOutcome.Fail(HealthCauses.TimedOut); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return HealthOutcome.Fail(HealthCauses.FromException(ex)); }
    }
}
