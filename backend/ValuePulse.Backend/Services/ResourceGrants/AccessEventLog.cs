using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// Writes access events for the Audit tab. Inserts go straight to the database (never through the change tracker),
/// so logging can't commit a request's unrelated pending changes, and failures never affect the request.
/// Identical accesses (same user, resource, action, outcome) are collapsed to one per <see cref="Window"/>.
/// </summary>
public class AccessEventLog
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly IMemoryCache _cache;
    private readonly ILogger<AccessEventLog> _logger;

    public AccessEventLog(AppDbContext db, IHttpContextAccessor http, IMemoryCache cache, ILogger<AccessEventLog> logger)
    {
        _db = db;
        _http = http;
        _cache = cache;
        _logger = logger;
    }

    private static readonly AsyncLocal<bool> Suppressed = new();

    /// <summary>
    /// Permission checks made only to filter a list (search results, MCP list_products) aren't accesses: inside this scope
    /// they aren't recorded. The search or list itself is recorded once, and opening any item is recorded as usual.
    /// </summary>
    public static IDisposable Quiet()
    {
        var before = Suppressed.Value;
        Suppressed.Value = true;
        return new Restore(before);
    }

    private sealed class Restore : IDisposable
    {
        private readonly bool _before;
        public Restore(bool before) => _before = before;
        public void Dispose() => Suppressed.Value = _before;
    }

    /// <summary>Where a request came from, for the audit log (a background job can set it for what it does).</summary>
    public static readonly AsyncLocal<string?> ChannelOverride = new();

    public static string ChannelOf(HttpContext? ctx)
    {
        if (ChannelOverride.Value is { } forced) return forced;
        if (ctx == null) return "job";
        var path = ctx.Request.Path.Value ?? "";
        if (path.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase)) return "mcp";
        if (path.StartsWith("/promotion", StringComparison.OrdinalIgnoreCase)) return "promotion";
        if (path.StartsWith("/oauth", StringComparison.OrdinalIgnoreCase)) return "api";
        if (path.StartsWith("/hubs/search", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/hub/AgentHub", StringComparison.OrdinalIgnoreCase)) return "chat";
        if (path.StartsWith("/hub", StringComparison.OrdinalIgnoreCase)) return "ui";
        if (ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            || ctx.Request.Query.ContainsKey("access_token")) return "api";
        return "ui";
    }

    public static string ActorOf(HttpContext? ctx, long? userId) =>
        userId == null ? "system" : ctx?.User.FindFirst("principal_type")?.Value switch { "service" => "service", "support" => "support", _ => "user" };

    /// <summary>"agent", "integration" or "user" from the account as it is now; null when there is no such account.</summary>
    public async Task<string?> AccountActorAsync(long userId)
    {
        var key = $"actor-kind:{userId}";
        if (_cache.TryGetValue(key, out string? actor)) return actor;
        var account = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.Kind, u.Name }).FirstOrDefaultAsync();
        if (account == null) return null;
        actor = AuditActors.FromAccount(account.Kind, account.Name);
        _cache.Set(key, actor, TimeSpan.FromMinutes(1));
        return actor;
    }

    private async Task<string> ResolveActorAsync(HttpContext? ctx, long? userId)
    {
        var fromClaims = ActorOf(ctx, userId);
        if (userId == null || fromClaims == "support") return fromClaims;
        try
        {
            if (await AccountActorAsync(userId.Value) is { } known) return known;
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not read the actor kind of user {User}", userId); }
        return fromClaims == AuditActors.Legacy ? AuditActors.Integration : fromClaims;
    }

    public virtual async Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
        string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
    {
        kind = (kind ?? "").ToLowerInvariant(); // one convention: product, connection, bi_board, user, role, mcp, chat…
        if (Suppressed.Value) return;
        try
        {
            var ctx = _http.HttpContext;
            // inside an agent's action the event is held until the action ends. Nothing is awaited on this path:
            // query.run is recorded without being waited for.
            var scope = AgentActionScope.Current is { } s && s.UserId == userId && s.CompanyId == companyId ? s : null;
            var actor = scope != null ? AuditActors.Agent : await ResolveActorAsync(ctx, userId);
            // inside an agent's action: a permission check, something done on the way, or the module's record of it
            var part = collapse ? AuditPart.Check
                : action is "query.run" or "chat.sources" || AgentActionScope.IsActionStep(action) ? AuditPart.Side : AuditPart.Own;
            if (actor == AuditActors.Agent)
            {
                detail = AgentActionScope.SafeDetail(action, via, detail);
                if (action != "sp.token") collapse = false; // two messages make two rows
            }
            if (collapse)
            {
                var key = $"access-event:{companyId}:{kind}:{resourceId}:{userId}:{action}:{allowed}:{ChannelOf(ctx)}";
                if (_cache.TryGetValue(key, out _)) return;
                _cache.Set(key, true, Window);
            }
            var row = Row(companyId, userId, actor);
            (row.ResourceKind, row.ResourceId, row.Action, row.Allowed, row.Via, row.GrantId, row.Detail, row.Rows) =
                (kind, resourceId, action, allowed, via, grantId, detail, rows);
            if (scope != null) scope.Add(row, part);
            else await InsertAsync(row, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not record access event {Action} on {Kind}/{Id}", LogSafe.Clean(action), kind, LogSafe.Clean(resourceId));
        }
    }

    /// <summary>
    /// For events that must be on record before anything else happens (a secret being read): written at once, never
    /// collapsed, suppressed or held for an agent's action, and unlike <see cref="WriteAsync"/> a failure is thrown.
    /// The detail is stored as given, so the caller must put nothing secret in it.
    /// </summary>
    public virtual async Task RecordNowAsync(long companyId, string kind, string resourceId, long userId, string action, bool allowed,
        string? via, Guid? grantId, string? detail, CancellationToken ct)
    {
        var row = Row(companyId, userId, await ResolveActorAsync(_http.HttpContext, userId));
        (row.ResourceKind, row.ResourceId, row.Action, row.Allowed, row.Via, row.GrantId, row.Detail) =
            (kind, resourceId, action, allowed, via, grantId, detail);
        await InsertAsync(row, ct);
        // this row is the action's record
        if (AgentActionScope.Current is { } scope && scope.UserId == userId) scope.Skip = true;
    }

    /// <summary>
    /// A row that must be on record before something happens (a command in a sandbox): written at once, never held,
    /// collapsed or dropped. Unlike <see cref="WriteAsync"/> it throws, so the caller does not go ahead without it.
    /// </summary>
    public async Task WriteRequiredAsync(long companyId, string kind, string resourceId, long userId, string action, bool allowed, string detail, CancellationToken ct = default)
    {
        var row = Row(companyId, userId, await ResolveActorAsync(_http.HttpContext, userId));
        (row.ResourceKind, row.ResourceId, row.Action, row.Allowed, row.Via, row.Detail) = (kind, resourceId, action, allowed, "sandbox", detail);
        await InsertAsync(row, ct);
    }

    /// <summary>Writes what an agent's action left behind. Failures are logged, never passed on.</summary>
    public async Task CompleteAsync(AgentActionScope scope, string? failure)
    {
        foreach (var row in scope.Close(failure, () => Row(scope.CompanyId, scope.UserId, AuditActors.Agent)))
        {
            try { await InsertAsync(row, CancellationToken.None); } // recorded even if the caller hung up
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not record agent action {Action}", LogSafe.Clean(row.Action));
            }
        }
    }

    /// <summary>Something an agent's runner reports it did on a command line. Outcome: done, failed or blocked.</summary>
    public sealed record Reported(string Id, DateTime At, string Action, string? Detail, string Outcome);

    /// <summary>
    /// Records an agent's command-line activity under its own account, channel "cli". Reports can be sent again after a
    /// lost answer, even while the first is still being stored: an event already on record (same agent and id) is left out.
    /// A report is stored whole or not at all, and unlike the other writers this one throws, so the runner knows to send
    /// it again. Returns how many were new.
    /// </summary>
    public Task<int> WriteReportedAsync(long companyId, long userId, string task, IReadOnlyCollection<Reported> events, CancellationToken ct)
    {
        if (!_db.Database.IsRelational()) return InsertReportedAsync(companyId, userId, task, events, ct); // in-memory databases (tests)
        return _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var agent = $"agent-activity:{companyId}:{userId}"; // one report of an agent at a time, until the commit
            await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({agent}, 0))", ct);
            var saved = await InsertReportedAsync(companyId, userId, task, events, ct);
            await tx.CommitAsync(ct);
            return saved;
        });
    }

    private async Task<int> InsertReportedAsync(long companyId, long userId, string task, IReadOnlyCollection<Reported> events, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var ids = events.Select(e => e.Id).Distinct().ToList();
        var known = (await _db.AccessEvents.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.UserId == userId && e.Channel == "cli" && e.RequestId != null && ids.Contains(e.RequestId))
            .Select(e => e.RequestId!).ToListAsync(ct)).ToHashSet();
        var saved = 0;
        foreach (var e in events.OrderBy(e => e.At))
        {
            if (!known.Add(e.Id)) continue;
            var row = Row(companyId, userId, AuditActors.Agent);
            var at = DateTime.SpecifyKind(e.At.Kind == DateTimeKind.Local ? e.At.ToUniversalTime() : e.At, DateTimeKind.Utc);
            // the time is the runner's own: one that can't be right becomes the time it arrived
            row.AtUtc = at > now || at < now.AddDays(-30) ? now : at;
            (row.ResourceKind, row.ResourceId, row.Action, row.Channel, row.RequestId, row.Detail) = ("command_line", task, e.Action, "cli", e.Id, e.Detail);
            (row.Allowed, row.Via) = (e.Outcome == "done", e.Outcome == "done" ? "reported" : e.Outcome);
            await InsertAsync(row, ct);
            saved++;
        }
        return saved;
    }

    /// <summary>A row with everything that comes from the request itself.</summary>
    private AccessEventDb Row(long companyId, long? userId, string actor)
    {
            var ctx = _http.HttpContext;
            // the header is the caller's to write: anything that is not an address (with or without a port) is ignored
            var forwarded = ctx?.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim();
            var ip = System.Net.IPEndPoint.TryParse(forwarded ?? "", out _) ? forwarded : ctx?.Connection.RemoteIpAddress?.ToString();
            var ua = ctx?.Request.Headers.UserAgent.ToString();
            var requestId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? ctx?.TraceIdentifier;
            return new AccessEventDb
            {
                CompanyId = companyId, UserId = userId, Ip = ip, UserAgent = ua, AtUtc = DateTime.UtcNow,
                ActorType = actor, Channel = ChannelOf(ctx), RequestId = requestId,
            };
    }

    /// <summary>
    /// Cuts a value to what its column holds. Much of a row comes from the caller (ids in the address, headers), and a
    /// value the database rejects would leave the action with no record at all.
    /// </summary>
    private static string? Fit(string? value, int max)
    {
        if (value == null) return null;
        if (value.Contains('\0')) value = value.Replace("\0", "");
        if (value.Length <= max) return value;
        return value[..(char.IsHighSurrogate(value[max - 1]) ? max - 1 : max)]; // never half a character
    }

    private async Task InsertAsync(AccessEventDb e, CancellationToken ct)
    {
        // the lengths of AccessEventDb's columns
        (e.ResourceKind, e.ResourceId, e.Action) = (Fit(e.ResourceKind, 64)!, Fit(e.ResourceId, 512)!, Fit(e.Action, 96)!);
        (e.Via, e.Detail, e.Ip, e.UserAgent) = (Fit(e.Via, 32), Fit(e.Detail, 512), Fit(e.Ip, 64), Fit(e.UserAgent, 256));
        (e.ActorType, e.Channel, e.RequestId) = (Fit(e.ActorType, 16), Fit(e.Channel, 16), Fit(e.RequestId, 64));
        if (!_db.Database.IsRelational())
        {
            _db.AccessEvents.Add(e); // in-memory databases (tests) take no SQL
            await _db.SaveChangesAsync(ct);
            return;
        }
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO ""AccessEvents"" (""CompanyId"", ""ResourceKind"", ""ResourceId"", ""UserId"", ""Action"", ""Allowed"", ""Via"", ""GrantId"", ""Detail"", ""Ip"", ""UserAgent"", ""AtUtc"", ""ActorType"", ""Channel"", ""RequestId"", ""Rows"")
            VALUES ({e.CompanyId}, {e.ResourceKind}, {e.ResourceId}, {e.UserId}, {e.Action}, {e.Allowed}, {e.Via}, {e.GrantId}, {e.Detail}, {e.Ip}, {e.UserAgent}, {e.AtUtc}, {e.ActorType}, {e.Channel}, {e.RequestId}, {e.Rows})", ct);
    }
}
