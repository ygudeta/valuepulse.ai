using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Auth.Mfa;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers.Backoffice;

/// <summary>
/// Provider side of support access (back-office administrators): which organisations have granted access, and entering
/// one — only while its grant is active, with a reason, for at most an hour (or until the grant ends, if sooner).
/// </summary>
[ApiController]
[Route("bo/support")]
[Authorize(Policy = "BackofficeAdmin")]
public sealed class SupportVisitController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly SupportAccessService _support;
    private readonly AccessEventLog _audit;

    public SupportVisitController(AppDbContext db, SupportAccessService support, AccessEventLog audit)
    {
        _db = db;
        _support = support;
        _audit = audit;
    }

    /// <summary>Active grants by organisation: { companyId: { expiresAt, note } }.</summary>
    [HttpGet]
    public async Task<IActionResult> Grants(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await _db.SupportAccessGrants.AsNoTracking().Where(g => g.RevokedAt == null && g.ExpiresAt > now).ToListAsync(ct);
        return Ok(rows.GroupBy(g => g.CompanyId).ToDictionary(g => g.Key.ToString(), g =>
        {
            var x = g.OrderByDescending(r => r.ExpiresAt).First();
            return new { x.ExpiresAt, x.Note };
        }));
    }

    public sealed class EnterInput
    {
        public string Reason { get; set; } = "";
    }

    [HttpPost("{companyId:long}/enter")]
    public async Task<IActionResult> Enter(long companyId, [FromBody] EnterInput p, CancellationToken ct)
    {
        if (SupportAccessService.IsVisit(User)) return BadRequest(new { message = "Leave the current organisation first." });
        var reason = (p.Reason ?? "").Trim();
        if (reason.Length < 5) return BadRequest(new { message = "Say why you're opening this organisation (it's shown in their audit log)." });
        var myCompany = long.Parse(User.FindFirstValue("company_id")!);
        if (companyId == myCompany) return BadRequest(new { message = "That's your own organisation." });
        var grant = await _support.ActiveGrantAsync(companyId, ct);
        if (grant == null) return StatusCode(403, new { message = "This organisation hasn't granted support access (an administrator there can grant it under Access management → Support access)." });
        var provider = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!), ct);
        if (provider == null) return Unauthorized();

        var (supportUser, role) = await _support.SupportUserAsync(companyId, provider, ct);
        var until = DateTime.UtcNow + SupportAccessService.MaxVisit;
        if (grant.ExpiresAt < until) until = grant.ExpiresAt;
        var principal = SupportAccessService.VisitPrincipal(supportUser, role, provider, companyId, until, reason, User.FindFirstValue(MfaService.Claim));

        // both sides keep a record: the organisation's audit log and the provider's own
        await _audit.WriteAsync(companyId, "support", grant.Id.ToString(), supportUser.Id, "support.enter", true, "provider",
            detail: $"{provider.Name} ({provider.Email}) · until {until:HH:mm} UTC · {reason}", collapse: false, ct: ct);
        await _audit.WriteAsync(myCompany, "company", companyId.ToString(), provider.Id, "support.enter", true, "provider",
            detail: $"organisation {companyId} · {reason}", collapse: false, ct: ct);

        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { ExpiresUtc = until, IsPersistent = false, AllowRefresh = false });
        return Ok(new { entered = true, companyId, until });
    }
}
