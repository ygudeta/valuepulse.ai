using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Engines;
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.SystemHealth;

public sealed record EngineRef(string Key, string Name, string Endpoint);

/// <summary>Everything that touches another system, so the checks can be tested without one.</summary>
public interface IHealthSources
{
    Task PingDatabaseAsync(CancellationToken ct);
    Task PingGraphAsync(CancellationToken ct);
    /// <summary>Every engine. Throws when the list cannot be read (for example the graph store is down): an empty list means none was added.</summary>
    Task<List<EngineRef>> ListEnginesAsync(CancellationToken ct);
    /// <summary>Returns null when the connection works, otherwise the raw error (which is only read to pick a plain cause).</summary>
    Task<string?> TestConnectionAsync(long companyId, long connectionId, CancellationToken ct);
}

public sealed class HealthSources : IHealthSources
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ComposableEngineService _engines;
    private readonly ArangoGraphService _graph;

    public HealthSources(IServiceScopeFactory scopes, ComposableEngineService engines, ArangoGraphService graph)
    {
        _scopes = scopes; _engines = engines; _graph = graph;
    }

    public async Task PingDatabaseAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.Database.CanConnectAsync(ct)) throw new HealthProbeException(HealthCauses.DatabaseDown);
    }

    public async Task PingGraphAsync(CancellationToken ct) =>
        await _graph.QueryAsync<int>("RETURN 1", new Dictionary<string, object>()).WaitAsync(ct);

    public async Task<List<EngineRef>> ListEnginesAsync(CancellationToken ct) =>
        (await _engines.ListAsync(ct)).Select(e => new EngineRef(e.Key, e.Name, e.Endpoint)).ToList();

    public async Task<string?> TestConnectionAsync(long companyId, long connectionId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var c = await db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == connectionId && x.CompanyId == companyId, ct);
        if (c == null) return "not found";
        var result = await scope.ServiceProvider.GetRequiredService<ConnectionTester>()
            .TestConnection(ConnectionsController.ConnectionPostFromDb(c), ct);
        if (result.Success) return null;
        // drivers often hide the socket error behind "Failed to connect": ask the network directly so the cause is exact
        var host = c.Resource?.Host;
        var port = Convert.ToInt32(c.Resource?.Port);
        if (!string.IsNullOrWhiteSpace(host) && port is > 0 and < 65536)
        {
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(host.Trim(), port, ct);
            }
            catch (SocketException ex) when (HealthCauses.FromException(ex) != HealthCauses.Unknown) { throw new HealthProbeException(HealthCauses.FromException(ex)); }
            catch (SocketException) { }
        }
        return string.IsNullOrWhiteSpace(result.Error) ? "failed" : result.Error;
    }
}

/// <summary>
/// System health: each part of the install, each data connection and engine, and recent failed jobs and agent events.
/// Checks run only when asked (opening the page for rows that have no fresh result, or Check now), each with a timeout.
/// Every connection and engine is listed; when there are many, only the first <see cref="AutoChecks"/> of each are checked
/// on opening the page and the rest show "Not checked yet" until Check now.
/// Nothing here sends mail, joins a meeting, speaks or spends money: services are checked by opening a connection.
/// </summary>
public sealed class SystemHealthService
{
    public const int MaxEvents = 20, AutoChecks = 100, EventDays = 7;
    private const string Docs = "https://github.com/ygudeta/valuepulse.ai/tree/main/guide";

    /// <param name="Lazy">Not checked on opening the page unless a result is already cached; Check now runs it.</param>
    /// <param name="Fixed">An outcome already known when the rows were listed (a list that could not be read): never cached.</param>
    private sealed record Target(string Key, string Group, string Name, string? Link, bool Global, Func<CancellationToken, Task<HealthOutcome>> Run,
        bool Lazy = false, HealthEntry? Fixed = null);

    private readonly AppDbContext _db;
    private readonly IHealthSources _src;
    private readonly IConfiguration _cfg;
    private readonly SystemHealthCache _cache;

    public SystemHealthService(AppDbContext db, IHealthSources src, IConfiguration cfg, SystemHealthCache cache)
    {
        _db = db; _src = src; _cfg = cfg; _cache = cache;
    }

    // ------------------------------------------------------------------ public

    public async Task<HealthReport> ReportAsync(long companyId, CancellationToken ct)
    {
        var targets = await TargetsAsync(companyId, ct);
        using var limit = new SemaphoreSlim(6);
        var rows = await Task.WhenAll(targets.Select(async t =>
        {
            if (t.Fixed != null) return RowOf(t, t.Fixed);
            if (t.Lazy) return _cache.Peek(CacheKey(companyId, t)) is { } seen ? RowOf(t, seen) : NotChecked(t);
            await limit.WaitAsync(ct);
            try { return RowOf(t, await _cache.RunAsync(CacheKey(companyId, t), false, t.Run, ct)); }
            finally { limit.Release(); }
        }));
        return new HealthReport(rows.ToList(), await EventsAsync(companyId, targets, ct), (int)_cache.Ttl.TotalSeconds);
    }

    /// <summary>Re-runs one row. Null when the key is not a row of this company.</summary>
    public async Task<HealthRow?> CheckNowAsync(long companyId, string key, CancellationToken ct)
    {
        var t = (await TargetsAsync(companyId, ct)).FirstOrDefault(x => x.Key == key);
        if (t == null) return null;
        if (t.Fixed != null) return RowOf(t, t.Fixed);
        return RowOf(t, await _cache.RunAsync(CacheKey(companyId, t), true, t.Run, ct));
    }

    // ------------------------------------------------------------------ rows

    private static string CacheKey(long companyId, Target t) => t.Global ? $"g:{t.Key}" : $"c{companyId}:{t.Key}";

    private static HealthRow RowOf(Target t, HealthEntry e) =>
        new(t.Key, t.Group, t.Name, e.Outcome.State, e.CheckedAt, e.Outcome.Cause.Message, e.Outcome.Cause.Code, e.Outcome.Cause.Fix,
            e.Outcome.State == HealthStates.NotSetUp ? t.Link : null);

    private static HealthRow NotChecked(Target t) =>
        new(t.Key, t.Group, t.Name, HealthStates.NotChecked, null, HealthCauses.NotChecked.Message, HealthCauses.NotChecked.Code, HealthCauses.NotChecked.Fix, null);

    /// <summary>A row for a list that could not be read: Failing with the plain cause, never "not set up".</summary>
    private Target ListFailed(string key, string group, string what, HealthCause cause, string fix) =>
        new(key, group, group, null, false, _ => Task.FromResult(HealthOutcome.Fail(cause)),
            Fixed: new HealthEntry(HealthOutcome.Fail(new HealthCause(cause.Code, $"Could not list {what}. {cause.Message}", $"{fix} {cause.Fix}")), _cache.Now()));

    /// <summary>Reads a list with the check timeout. Null with a plain cause when it cannot be read; a cancelled request still cancels.</summary>
    private async Task<(T? Value, HealthCause? Error)> ListAsync<T>(Func<CancellationToken, Task<T>> read, CancellationToken ct) where T : class
    {
        try { return (await read(ct).WaitAsync(_cache.Timeout, ct), null); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { return (null, HealthCauses.FromException(ex)); }
    }

    private async Task<List<Target>> TargetsAsync(long companyId, CancellationToken ct)
    {
        var list = new List<Target>
        {
            new("database", "Platform", "Database", null, true, async c => { await _src.PingDatabaseAsync(c); return HealthOutcome.Healthy(); }),
            Graph(),
            Service("vector", "Vector store", HostPort(_cfg["Qdrant:Host"], _cfg["Qdrant:Port"], 6333),
                "The vector store is not set up on this install.", "Start the vector store and add its host to the server settings."),
            Service("sqlhelper", "SQL helper", FromUrl(_cfg["SqlGlot:BaseUrl"]),
                "The SQL helper is not set up on this install.", "Start the SQL helper service and add its address to the server settings."),
            Service("solver", "Solver", FromUrl(_cfg["DecisionIq:BaseUrl"]),
                "The solver is not set up on this install.", "Start the solver service and add its address to the server settings."),
            Service("voice", "Voice", FromUrl(_cfg["Voice:BaseUrl"]),
                "Voice is not set up on this install.", "Start the voice service and add its address to the server settings."),
            Service("mail", "Mail", HostPort(_cfg["Collab:SmtpHost"], _cfg["Collab:SmtpPort"], 587),
                "Mail is not set up on this install.", "Add the mail server's host to the server settings."),
            Service("meetings", "Meetings", FromUrl(_cfg["Collab:MeetUrl"]),
                "Meetings are not set up on this install.", "Add the meeting server's address to the server settings."),
        };

        var (connections, connectionsError) = await ListAsync(c => _db.Connections.AsNoTracking().Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new { x.Id, x.Name }).ToListAsync(c), ct);
        if (connectionsError != null)
            list.Add(ListFailed("connections", "Data connections", "the data connections", connectionsError,
                "The list is read from the database: see the Database row."));
        else if (connections!.Count == 0)
            list.Add(new("connections", "Data connections", "Data connections", "/connections", false, _ => Task.FromResult(HealthOutcome.NotSet(
                HealthCauses.NotSetUp("No data connection has been added yet.", "Add a data connection so that products can read from it.")))));
        foreach (var (c, i) in (connections ?? new()).Select((c, i) => (c, i)))
        {
            var id = c.Id;
            list.Add(new($"connection:{id}", "Data connections", Short(c.Name), null, false, async ct2 =>
            {
                var error = await _src.TestConnectionAsync(companyId, id, ct2);
                return error == null ? HealthOutcome.Healthy() : HealthOutcome.Fail(HealthCauses.FromMessage(error));
            }, Lazy: i >= AutoChecks));
        }

        var (engines, enginesError) = await ListAsync(_src.ListEnginesAsync, ct);
        if (enginesError != null)
            list.Add(ListFailed("engines", "Engines", "engines", enginesError, "The engine list is kept in the graph store: see the Graph store row."));
        else if (engines!.Count == 0)
            list.Add(new("engines", "Engines", "Engines", "/connections", false, _ => Task.FromResult(HealthOutcome.NotSet(
                HealthCauses.NotSetUp("No engine has been added yet.", "Add an engine if you want to query lakehouse catalogs through Trino, Spark or DuckDB.")))));
        foreach (var (e, i) in (engines ?? new()).Select((e, i) => (e, i)))
        {
            var endpoint = FromUrl(e.Endpoint);
            list.Add(new($"engine:{e.Key}", "Engines", Short(e.Name), "/connections", false, endpoint == null
                ? _ => Task.FromResult(HealthOutcome.NotSet(HealthCauses.NotSetUp("The engine has no address yet.", "Open the engine and enter its address.")))
                : c => Tcp(endpoint.Value, c), Lazy: i >= AutoChecks));
        }
        return list;
    }

    private Target Graph()
    {
        var configured = !string.IsNullOrWhiteSpace(_cfg["Arango:serverUrl"]);
        return new("graph", "Platform", "Graph store", Docs, true, configured
            ? async c => { await _src.PingGraphAsync(c); return HealthOutcome.Healthy(); }
            : _ => Task.FromResult(HealthOutcome.NotSet(HealthCauses.NotSetUp("The graph store is not set up on this install.", "Start the graph store and add its address to the server settings."))));
    }

    private static Target Service(string key, string name, (string Host, int Port)? where, string what, string fix)
    {
        var set = where;
        return new(key, "Platform", name, Docs, true, set == null
            ? _ => Task.FromResult(HealthOutcome.NotSet(HealthCauses.NotSetUp(what, fix)))
            : c => Tcp(set.Value, c));
    }

    private static async Task<HealthOutcome> Tcp((string Host, int Port) where, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(where.Host, where.Port, ct);
        return HealthOutcome.Healthy();
    }

    private static (string Host, int Port)? FromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host) ? (u.Host, u.Port) : null;
    }

    private static (string Host, int Port)? HostPort(string? host, string? port, int fallback) =>
        string.IsNullOrWhiteSpace(host) ? null : (host.Trim(), int.TryParse(port, out var p) && p is > 0 and < 65536 ? p : fallback);

    private static string Short(string? name) => string.IsNullOrWhiteSpace(name) ? "(unnamed)" : name.Length > 80 ? name[..80] + "…" : name;

    // ------------------------------------------------------------------ jobs and agent events

    private async Task<List<HealthEvent>> EventsAsync(long companyId, List<Target> targets, CancellationToken ct)
    {
        var since = _cache.Now().AddDays(-EventDays);
        var names = targets.ToDictionary(t => t.Key, t => t.Name);
        var events = new List<HealthEvent>();

        var jobs = await _db.JobExecutions.AsNoTracking()
            .Where(j => j.CompanyId == companyId && j.Status == JobStatus.Failed && (j.FinishedAt ?? j.CreatedAt) >= since)
            .OrderByDescending(j => j.FinishedAt ?? j.CreatedAt).Take(MaxEvents)
            .Select(j => new { j.Id, j.JobName, j.JobType, j.ConnectionId, j.Error, At = j.FinishedAt ?? j.CreatedAt }).ToListAsync(ct);
        foreach (var j in jobs)
        {
            var cause = HealthCauses.FromMessage(j.Error, HealthCauses.TaskFailed);
            var related = j.ConnectionId is { } cid && names.ContainsKey($"connection:{cid}") ? $"connection:{cid}" : null;
            events.Add(new("job", j.Id.ToString(), Short(string.IsNullOrWhiteSpace(j.JobName) ? j.JobType.ToString() : j.JobName), j.At,
                cause.Message, cause.Code, cause.Fix, related, related == null ? null : names[related]));
        }

        var agentEvents = await _db.AgentEvents.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.State == "failed" && e.UpdatedAt >= since)
            .OrderByDescending(e => e.UpdatedAt).Take(MaxEvents)
            .Select(e => new { e.Id, e.AgentId, e.Source, e.Error, At = e.UpdatedAt }).ToListAsync(ct);
        var agentIds = agentEvents.Select(e => e.AgentId).Distinct().ToList();
        var agents = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && agentIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Name }).ToDictionaryAsync(u => u.Id, u => (u.Name ?? "").Trim(), ct);
        foreach (var e in agentEvents)
        {
            var cause = HealthCauses.FromMessage(e.Error, HealthCauses.TaskFailed);
            // the summary is what someone typed or mailed: it is not shown. The name and the source are enough to find the run.
            var who = agents.TryGetValue(e.AgentId, out var n) && n.Length > 0 ? n : "An agent";
            events.Add(new("agent", e.Id.ToString(), Short($"{who}: {e.Source} event"), e.At, cause.Message, cause.Code, cause.Fix, null, null));
        }
        return events.OrderByDescending(e => e.At).Take(MaxEvents * 2).ToList();
    }
}
