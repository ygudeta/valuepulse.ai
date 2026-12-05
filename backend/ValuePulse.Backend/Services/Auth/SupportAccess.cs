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
/// visit, with a reason. Inside, they act as a dedicated administrator account of that organisation, named just
/// "ValuePulse support" (staff names are not shown to customers; the account's address carries the provider person's
/// id, so the back office can still tell who it was) — every action lands in that organisation's audit log. The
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
    /// <summary>The only name customers see for the provider's support account.</summary>
    public const string PublicName = "ValuePulse support";

    /// <summary>
    /// A support.enter / support.exit record as a customer may read it: the provider person's name and email (kept in the
    /// record for the back office) become "ValuePulse support". Enter details are "name (email) · until … · reason";
    /// exit details are just the name.
    /// </summary>
    public static string? CustomerVisitDetail(string action, string? detail)
    {
        if (string.IsNullOrEmpty(detail)) return detail;
        if (action == "support.exit") return PublicName;
        if (action != "support.enter") return detail;
        var cut = detail.IndexOf(" · ", StringComparison.Ordinal);
        return cut < 0 ? PublicName : PublicName + detail[cut..];
    }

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
        // support accounts made before staff names were hidden were called "ValuePulse support (name)": rename them
        foreach (var u in await _db.Users.Where(u => u.CompanyId == companyId && u.Kind == "support" && u.Name != PublicName).ToListAsync(ct))
            u.Name = PublicName;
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
        if (user == null)
        {
            user = new UserDB { CompanyId = companyId, Name = PublicName, Email = email, Status = "active", RoleId = role.Id, Kind = "support", CreatedDate = DateTime.UtcNow };
            _db.Users.Add(user);
        }
        else
        {
            user.RoleId = role.Id;
            user.Status = "active";
            user.Name = PublicName; // older accounts carried the staff member's name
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
