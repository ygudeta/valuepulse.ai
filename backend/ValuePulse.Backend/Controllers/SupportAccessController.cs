using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Auth.Mfa;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Provider support access, organisation side (Access management → Support access): an administrator grants the
/// provider access for 1 hour to 7 days, sees visits, and revokes. A support visit itself can't grant or extend access.
/// </summary>
[ApiController]
[Authorize]
public sealed class SupportAccessController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly SupportAccessService _support;
    private readonly AccessEventLog _audit;
    private readonly IMemoryCache _cache;
    private readonly IAuthorizationService _auth;

    public SupportAccessController(AppDbContext db, SupportAccessService support, AccessEventLog audit, IMemoryCache cache, IAuthorizationService auth)
    {
        _auth = auth;
        _db = db;
        _support = support;
        _audit = audit;
        _cache = cache;
    }

    private long CompanyId => long.Parse(User.FindFirstValue("company_id")!);
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool Admin => JwtScopeClaims.HasScope(User, "company", "companyUpdate");

    [HttpGet("access/support")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        if (!Admin) return Forbid();
        var active = await _support.ActiveGrantAsync(CompanyId, ct);
        var grants = await _db.SupportAccessGrants.AsNoTracking().Where(g => g.CompanyId == CompanyId).OrderByDescending(g => g.GrantedAt).Take(20).ToListAsync(ct);
        var ids = grants.SelectMany(g => new[] { g.GrantedByUserId, g.RevokedByUserId ?? 0 }).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var visits = await _db.AccessEvents.AsNoTracking()
            .Where(e => e.CompanyId == CompanyId && (e.Action == "support.enter" || e.Action == "support.exit"))
            .OrderByDescending(e => e.AtUtc).Take(30)
            .Select(e => new { at = e.AtUtc, action = e.Action, detail = e.Detail }).ToListAsync(ct);
        // who visited (staff name and email) is for the back office; the organisation sees "ValuePulse support"
        if (!(await _auth.AuthorizeAsync(User, null, "BackofficeAdmin")).Succeeded)
            visits = visits.Select(v => v with { detail = SupportAccessService.CustomerVisitDetail(v.action, v.detail) }).ToList();
        return Ok(new
        {
            active = active == null ? null : new { active.Id, active.GrantedAt, active.ExpiresAt, active.Note, grantedBy = names.GetValueOrDefault(active.GrantedByUserId) },
            grants = grants.Select(g => new
            {
                g.Id, g.GrantedAt, g.ExpiresAt, g.RevokedAt, g.Note,
                grantedBy = names.GetValueOrDefault(g.GrantedByUserId),
                revokedBy = g.RevokedByUserId == null ? null : names.GetValueOrDefault(g.RevokedByUserId.Value),
                state = g.RevokedAt != null ? "revoked" : g.ExpiresAt <= DateTime.UtcNow ? "expired" : "active",
            }),
            visits,
            options = SupportAccessService.GrantHours,
            inVisit = SupportAccessService.IsVisit(User),
        });
    }

    public sealed class GrantInput
    {
        public int Hours { get; set; } = 24;
        public string? Note { get; set; }
    }

    [HttpPost("access/support/grant")]
    public async Task<IActionResult> Grant([FromBody] GrantInput p, CancellationToken ct)
    {
        if (!Admin) return Forbid();
        // the provider can't give itself more time from inside a visit
        if (SupportAccessService.IsVisit(User)) return StatusCode(403, new { message = "Support access can only be granted by the organisation's own administrators." });
        if (!SupportAccessService.GrantHours.Contains(p.Hours)) return BadRequest(new { message = "Grant for 1 hour, 24 hours, 3 days or 7 days." });
        var g = await _support.GrantAsync(CompanyId, UserId, p.Hours, p.Note?.Trim(), ct);
        SupportSessionGuard.Forget(_cache, CompanyId);
        await _audit.WriteAsync(CompanyId, "support", g.Id.ToString(), UserId, "support.grant", true, $"{p.Hours}h",
            detail: $"until {g.ExpiresAt:yyyy-MM-dd HH:mm} UTC" + (string.IsNullOrWhiteSpace(p.Note) ? "" : $" · {p.Note}"), collapse: false, ct: ct);
        return Ok(new { g.Id, g.ExpiresAt });
    }

    [HttpPost("access/support/revoke")]
    public async Task<IActionResult> Revoke(CancellationToken ct)
    {
        if (!Admin) return Forbid();
        var n = await _support.RevokeAsync(CompanyId, UserId, ct);
        SupportSessionGuard.Forget(_cache, CompanyId);
        if (n > 0) await _audit.WriteAsync(CompanyId, "support", "grant", UserId, "support.revoke", true, null, collapse: false, ct: ct);
        return Ok(new { revoked = n });
    }

    /// <summary>For the banner: is this session a support visit, where, until when, why.</summary>
    [HttpGet("support/session")]
    public async Task<IActionResult> Session(CancellationToken ct)
    {
        if (!SupportAccessService.IsVisit(User)) return Ok(new { active = false });
        var company = await _db.Companies.AsNoTracking().Where(c => c.Id == CompanyId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        var grant = await _support.ActiveGrantAsync(CompanyId, ct);
        DateTime.TryParse(User.FindFirstValue(SupportAccessService.ClaimUntil), null, System.Globalization.DateTimeStyles.RoundtripKind, out var until);
        if (grant != null && grant.ExpiresAt < until) until = grant.ExpiresAt;
        return Ok(new { active = true, company, until, reason = User.FindFirstValue(SupportAccessService.ClaimReason) });
    }

    /// <summary>Leave the organisation: back to the provider's own organisation and account.</summary>
    [HttpPost("support/exit")]
    public async Task<IActionResult> Exit(CancellationToken ct)
    {
        if (!SupportAccessService.IsVisit(User) || !long.TryParse(User.FindFirstValue(SupportAccessService.ClaimBy), out var providerId)) return BadRequest(new { message = "Not in a support visit." });
        var visited = CompanyId;
        var provider = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == providerId, ct);
        await _audit.WriteAsync(visited, "support", "visit", UserId, "support.exit", true, null, detail: provider?.Name, collapse: false, ct: ct);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (provider == null || provider.Status == "deleted") return Ok(new { signedOut = true });
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == provider.RoleId, ct);
        var home = ApplicationSessionPrincipalFactory.Create(provider, role);
        // the second factor done before the visit still counts at home
        var mfa = User.FindFirstValue(SupportAccessService.ClaimHomeMfa);
        if (!string.IsNullOrEmpty(mfa)) ((ClaimsIdentity)home.Identity!).AddClaim(new Claim(MfaService.Claim, mfa));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, home);
        return Ok(new { home = true });
    }
}
