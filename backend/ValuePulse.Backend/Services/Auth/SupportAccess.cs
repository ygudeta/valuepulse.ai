using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>
/// Provider support access. An organisation's administrator grants the provider (back office) access for a limited
/// time; while the grant is active a back-office administrator can enter the organisation, for at most an hour per
/// visit, with a reason. Inside, they act as a dedicated administrator account of that organisation —
/// "ValuePulse support (their name)" — so every action lands in that organisation's audit log under that name. The
/// account can't be signed into from outside (its address is unroutable). Revoking the grant, or its expiry, ends any
/// visit on the next request (<see cref="SupportSessionGuard"/>).
/// </summary>
public sealed class SupportAccessService
{
    public const string ClaimBy = "vp_support_by";
    public const string ClaimCompany = "vp_support_company";
    public const string ClaimUntil = "vp_support_until";
    public const string ClaimReason = "vp_support_reason";
    public const string ClaimHomeMfa = "vp_support_home_mfa";
    public static readonly TimeSpan MaxVisit = TimeSpan.FromHours(1);
    public static readonly int[] GrantHours = { 1, 24, 72, 168 };

    private readonly AppDbContext _db;
    public SupportAccessService(AppDbContext db) => _db = db;

    public Task<SupportAccessGrantDb?> ActiveGrantAsync(long companyId, CancellationToken ct) =>
        _db.SupportAccessGrants.AsNoTracking()
            .Where(g => g.CompanyId == companyId && g.RevokedAt == null && g.ExpiresAt > DateTime.UtcNow)
            .OrderByDescending(g => g.ExpiresAt).FirstOrDefaultAsync(ct);

    public async Task<SupportAccessGrantDb> GrantAsync(long companyId, long userId, int hours, string? note, CancellationToken ct)
    {
        // one active grant at a time: a new one replaces the current one
        var now = DateTime.UtcNow;
        foreach (var g in await _db.SupportAccessGrants.Where(g => g.CompanyId == companyId && g.RevokedAt == null && g.ExpiresAt > now).ToListAsync(ct))
        {
            g.RevokedAt = now;
            g.RevokedByUserId = userId;
        }
        var grant = new SupportAccessGrantDb { Id = Guid.NewGuid(), CompanyId = companyId, GrantedByUserId = userId, GrantedAt = now, ExpiresAt = now.AddHours(hours), Note = note };
        _db.SupportAccessGrants.Add(grant);
        await _db.SaveChangesAsync(ct);
        return grant;
    }

    public async Task<int> RevokeAsync(long companyId, long userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var active = await _db.SupportAccessGrants.Where(g => g.CompanyId == companyId && g.RevokedAt == null && g.ExpiresAt > now).ToListAsync(ct);
        foreach (var g in active)
        {
            g.RevokedAt = now;
            g.RevokedByUserId = userId;
        }
        await _db.SaveChangesAsync(ct);
        return active.Count;
    }

    /// <summary>The organisation's support administrator for this provider person (created on first visit).</summary>
    public async Task<(UserDB User, RoleDB Role)> SupportUserAsync(long companyId, UserDB provider, CancellationToken ct)
    {
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status != "deleted").ToListAsync(ct);
        var role = roles.FirstOrDefault(r => string.Equals(r.Name, "Superadmin", StringComparison.OrdinalIgnoreCase))
                   ?? roles.OrderByDescending(r => r.Scopes?.Sum(s => s.Value.Count) ?? 0).FirstOrDefault()
                   ?? throw new InvalidOperationException("That organisation has no roles.");
        var email = $"support+{provider.Id}@support.valuepulse.invalid";
        var user = await _db.Users.FirstOrDefaultAsync(u => u.CompanyId == companyId && u.Kind == "support" && u.Email == email, ct);
        var name = $"ValuePulse support ({provider.Name})";
        if (user == null)
        {
            user = new UserDB { CompanyId = companyId, Name = name.Length > 100 ? name[..100] : name, Email = email, Status = "active", RoleId = role.Id, Kind = "support", CreatedDate = DateTime.UtcNow };
            _db.Users.Add(user);
        }
        else
        {
            user.RoleId = role.Id;
            user.Status = "active";
        }
        await _db.SaveChangesAsync(ct);
        return (user, role);
    }

    public static ClaimsPrincipal VisitPrincipal(UserDB supportUser, RoleDB role, UserDB provider, long companyId, DateTime until, string reason, string? homeMfa)
    {
        var p = ApplicationSessionPrincipalFactory.Create(supportUser, role);
        var id = (ClaimsIdentity)p.Identity!;
        id.AddClaim(new Claim(ClaimBy, provider.Id.ToString()));
        id.AddClaim(new Claim(ClaimCompany, companyId.ToString()));
        id.AddClaim(new Claim(ClaimUntil, until.ToString("O")));
        id.AddClaim(new Claim(ClaimReason, reason.Length > 300 ? reason[..300] : reason));
        if (!string.IsNullOrEmpty(homeMfa)) id.AddClaim(new Claim(ClaimHomeMfa, homeMfa));
        return p;
    }

    public static bool IsVisit(ClaimsPrincipal user) => user.HasClaim(c => c.Type == ClaimBy);
}

/// <summary>
/// Ends a support visit when its hour is up or the organisation revokes or lets the grant lapse: the session is
/// signed out and the request answers 401 <c>{ code: "support_ended" }</c>.
/// </summary>
public sealed class SupportSessionGuard
{
    private readonly RequestDelegate _next;
    private readonly IMemoryCache _cache;
    public SupportSessionGuard(RequestDelegate next, IMemoryCache cache) { _next = next; _cache = cache; }

    public static void Forget(IMemoryCache cache, long companyId) => cache.Remove($"support-grant:{companyId}");

    public async Task InvokeAsync(HttpContext context)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated == true && SupportAccessService.IsVisit(user))
        {
            var ended = !DateTime.TryParse(user.FindFirstValue(SupportAccessService.ClaimUntil), null, System.Globalization.DateTimeStyles.RoundtripKind, out var until) || until <= DateTime.UtcNow;
            if (!ended && long.TryParse(user.FindFirstValue(SupportAccessService.ClaimCompany), out var companyId))
            {
                if (!_cache.TryGetValue($"support-grant:{companyId}", out bool active))
                {
                    active = await context.RequestServices.GetRequiredService<SupportAccessService>().ActiveGrantAsync(companyId, context.RequestAborted) != null;
                    _cache.Set($"support-grant:{companyId}", active, TimeSpan.FromSeconds(10));
                }
                ended = !active;
            }
            // leaving is always allowed (it signs the provider back in at home)
            if (ended && !context.Request.Path.StartsWithSegments("/support/exit"))
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { code = "support_ended", message = "The support visit has ended (time is up or the organisation withdrew access)." });
                return;
            }
        }
        await _next(context);
    }
}
