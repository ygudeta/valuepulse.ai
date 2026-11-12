using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// Writes access events for the Audit tab. Inserts go straight to the database (never through the change tracker),
/// so logging can't commit a request's unrelated pending changes, and failures never affect the request.
/// Identical accesses (same user, resource, action, outcome) are collapsed to one per <see cref="Window"/>.
/// </summary>
public sealed class AccessEventLog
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

    public async Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
        string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default)
    {
        try
        {
            if (collapse)
            {
                var key = $"access-event:{companyId}:{kind}:{resourceId}:{userId}:{action}:{allowed}";
                if (_cache.TryGetValue(key, out _)) return;
                _cache.Set(key, true, Window);
            }
            var ctx = _http.HttpContext;
            var ip = ctx?.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim()
                     ?? ctx?.Connection.RemoteIpAddress?.ToString();
            var ua = ctx?.Request.Headers.UserAgent.ToString();
            if (ua?.Length > 256) ua = ua[..256];
            if (detail?.Length > 512) detail = detail[..512];
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""AccessEvents"" (""CompanyId"", ""ResourceKind"", ""ResourceId"", ""UserId"", ""Action"", ""Allowed"", ""Via"", ""GrantId"", ""Detail"", ""Ip"", ""UserAgent"", ""AtUtc"")
                VALUES ({companyId}, {kind}, {resourceId}, {userId}, {action}, {allowed}, {via}, {grantId}, {detail}, {ip}, {ua}, {DateTime.UtcNow})", ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not record access event {Action} on {Kind}/{Id}", action, kind, resourceId);
        }
    }
}
