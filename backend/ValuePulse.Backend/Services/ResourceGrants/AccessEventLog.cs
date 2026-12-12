using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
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

    public virtual async Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
        string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
    {
        kind = (kind ?? "").ToLowerInvariant(); // one convention: product, connection, bi_board, user, role, mcp, chat…
        if (Suppressed.Value) return;
        try
        {
            if (collapse)
            {
                var key = $"access-event:{companyId}:{kind}:{resourceId}:{userId}:{action}:{allowed}:{ChannelOf(_http.HttpContext)}";
                if (_cache.TryGetValue(key, out _)) return;
                _cache.Set(key, true, Window);
            }
            var ctx = _http.HttpContext;
            var ip = ctx?.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim()
                     ?? ctx?.Connection.RemoteIpAddress?.ToString();
            var ua = ctx?.Request.Headers.UserAgent.ToString();
            if (ua?.Length > 256) ua = ua[..256];
            if (detail?.Length > 512) detail = detail[..512];
            var channel = ChannelOf(ctx);
            var actor = ActorOf(ctx, userId);
            var requestId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? ctx?.TraceIdentifier;
            if (requestId?.Length > 64) requestId = requestId[..64];
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""AccessEvents"" (""CompanyId"", ""ResourceKind"", ""ResourceId"", ""UserId"", ""Action"", ""Allowed"", ""Via"", ""GrantId"", ""Detail"", ""Ip"", ""UserAgent"", ""AtUtc"", ""ActorType"", ""Channel"", ""RequestId"", ""Rows"")
                VALUES ({companyId}, {kind}, {resourceId}, {userId}, {action}, {allowed}, {via}, {grantId}, {detail}, {ip}, {ua}, {DateTime.UtcNow}, {actor}, {channel}, {requestId}, {rows})", ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not record access event {Action} on {Kind}/{Id}", LogSafe.Clean(action), kind, LogSafe.Clean(resourceId));
        }
    }
}
