using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Auth.Mfa;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// The person's own authenticator (set up, verify at sign-in, recovery codes, move to a new phone) and, for admins,
/// the company's sign-in security policy and resetting someone's authenticator.
/// </summary>
[ApiController]
[GovernanceSettingsUnavailableFilter]
public sealed class MfaController : ControllerBase
{
    private readonly MfaService _mfa;
    private readonly ICurrentUserContext _current;
    private readonly GovernanceSettingsService _settings;
    private readonly AppDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly AccessEventLog _audit;

    public MfaController(MfaService mfa, ICurrentUserContext current, GovernanceSettingsService settings, AppDbContext db, IMemoryCache cache, AccessEventLog audit)
    {
        _mfa = mfa;
        _current = current;
        _settings = settings;
        _db = db;
        _cache = cache;
        _audit = audit;
    }

    public sealed record CodePayload(string Code);
    public sealed record PolicyPayload(string Policy, int? GraceDays);

    private long Me => _current.UserId;
    private long Company => _current.CompanyId;
    private string? Mark => User.FindFirst(MfaService.Claim)?.Value;

    private static IActionResult Refused(MfaService.CodeResult r) => r switch
    {
        MfaService.CodeResult.Locked => new ObjectResult(new { code = "locked", message = "Too many wrong codes. Try again in 5 minutes." }) { StatusCode = 429 },
        MfaService.CodeResult.NotSetUp => new BadRequestObjectResult(new { code = "not_set_up", message = "No authenticator is set up for this account." }),
        _ => new BadRequestObjectResult(new { code = "wrong_code", message = "That code didn't work. Check the time on your phone and try the newest code." }),
    };

    /// <summary>Marks this browser session as verified (re-issues the sign-in cookie with the MFA claim).</summary>
    private async Task<bool> MarkSessionAsync(string mark)
    {
        var auth = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!auth.Succeeded || auth.Principal?.Identity is not ClaimsIdentity id) return false;
        foreach (var c in id.FindAll(MfaService.Claim).ToList()) id.RemoveClaim(c);
        id.AddClaim(new Claim(MfaService.Claim, mark));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, auth.Principal, auth.Properties);
        MfaGateMiddleware.Forget(_cache, Me, Mark);
        return true;
    }

    [HttpGet("auth/mfa/status")]
    public async Task<IActionResult> Status() => Ok(await _mfa.StatusAsync(User, Me, Company));

    [HttpPost("auth/mfa/setup")]
    public async Task<IActionResult> Setup()
    {
        var s = await _mfa.BeginAsync(Me, Company, User.FindFirstValue(ClaimTypes.Email) ?? $"user{Me}");
        if (s == null) return Conflict(new { code = "already_set_up", message = "An authenticator is already set up. Remove it first to move to a new phone." });
        MfaGateMiddleware.Forget(_cache, Me, Mark);
        return Ok(new { secret = s.Secret, uri = s.Uri, issuer = s.Issuer, account = s.Account });
    }

    [HttpPost("auth/mfa/confirm")]
    public async Task<IActionResult> Confirm([FromBody] CodePayload p)
    {
        var (r, codes, mark) = await _mfa.ConfirmAsync(Me, Company, p.Code);
        if (r != MfaService.CodeResult.Ok) return Refused(r);
        await MarkSessionAsync(mark!);
        return Ok(new { recoveryCodes = codes });
    }

    [HttpPost("auth/mfa/verify")]
    public async Task<IActionResult> Verify([FromBody] CodePayload p)
    {
        var (r, mark) = await _mfa.VerifyAsync(Me, Company, p.Code);
        if (r != MfaService.CodeResult.Ok) return Refused(r);
        if (!await MarkSessionAsync(mark!)) return BadRequest(new { message = "Codes are entered in a browser session." });
        return Ok(new { verified = true });
    }

    [HttpPost("auth/mfa/recover")]
    public async Task<IActionResult> Recover([FromBody] CodePayload p)
    {
        var (r, mark, left) = await _mfa.RecoverAsync(Me, Company, p.Code);
        if (r != MfaService.CodeResult.Ok) return Refused(r);
        await MarkSessionAsync(mark!);
        return Ok(new { verified = true, recoveryLeft = left });
    }

    /// <summary>New recovery codes (the old ones stop working). Needs a verified session.</summary>
    [HttpPost("auth/mfa/recovery-codes")]
    public async Task<IActionResult> RegenerateRecovery()
    {
        if (!MfaService.MarkValid(Mark, await _mfa.EnrolmentAsync(Me))) return StatusCode(403, new { message = "Enter your authenticator code first." });
        var codes = await _mfa.RegenerateRecoveryAsync(Me, Company);
        return codes == null ? Refused(MfaService.CodeResult.NotSetUp) : Ok(new { recoveryCodes = codes });
    }

    /// <summary>Removes your own authenticator with a current code (to move to a new phone); you set up the new one next.</summary>
    [HttpPost("auth/mfa/remove")]
    public async Task<IActionResult> Remove([FromBody] CodePayload p)
    {
        var r = await _mfa.RemoveAsync(Me, Company, Me, p.Code);
        if (r != MfaService.CodeResult.Ok) return Refused(r);
        MfaGateMiddleware.Forget(_cache, Me, Mark);
        return Ok(new { removed = true });
    }

    /* ------------------------------------------------------------ admin: policy and people */

    private bool Can(string scope, string perm) => DirectoryGuard.Has(User, scope, perm);

    /// <summary>The company policy and everyone's authenticator status.</summary>
    [HttpGet("access/mfa")]
    public async Task<IActionResult> Overview()
    {
        if (!Can("users", "usersList") && !Can("roles", "rolesList")) return StatusCode(403, new { message = "You don't have access to people's sign-in security." });
        var s = await _settings.GetAsync(Company);
        var rows = await _db.UserMfa.AsNoTracking().Where(r => r.CompanyId == Company).ToListAsync();
        var byUser = rows.ToDictionary(r => r.UserId);
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == Company && u.Kind != "service")
            // staff names are never shown to the organisation: the support account is "ValuePulse support" (as in the Users list)
            .Select(u => new { u.Id, Name = u.Kind == "support" ? SupportAccessService.PublicName : u.Name, u.Email, u.Status, u.CreatedDate }).ToListAsync();
        return Ok(new
        {
            policy = s.MfaPolicy,
            graceDays = s.MfaGraceDays,
            since = s.MfaSince,
            updatedBy = s.UpdatedBy,
            canEdit = Can("roles", "roleUpdate"),
            canReset = Can("users", "userUpdate"),
            users = users.Select(u =>
            {
                byUser.TryGetValue(u.Id, out var r);
                return new
                {
                    id = u.Id.ToString(),
                    u.Name,
                    u.Email,
                    u.Status,
                    mfa = r == null ? "off" : r.ConfirmedAt == null ? "pending" : "on",
                    confirmedAt = r?.ConfirmedAt,
                    lastUsedAt = r?.LastUsedAt,
                    recoveryLeft = r?.RecoveryHashes.Count ?? 0,
                };
            }).OrderBy(u => u.mfa == "on").ThenBy(u => u.Name),
        });
    }

    [HttpPut("access/mfa/policy")]
    public async Task<IActionResult> SetPolicy([FromBody] PolicyPayload p)
    {
        if (!Can("roles", "roleUpdate")) return StatusCode(403, new { message = "Only people who manage roles can change sign-in security." });
        if (p.Policy is not ("off" or "admins" or "everyone")) return BadRequest(new { message = "policy is off, admins or everyone." });
        var before = (await _settings.GetAsync(Company)).MfaPolicy;
        var s = await _settings.SaveMfaAsync(Company, p.Policy, p.GraceDays ?? 7, User.Identity?.Name);
        await _audit.WriteAsync(Company, "Company", Company.ToString(), Me, "mfa.policy", true, "mfa", detail: $"{before} → {s.MfaPolicy}, grace {s.MfaGraceDays} days", collapse: false);
        return Ok(new { policy = s.MfaPolicy, graceDays = s.MfaGraceDays, since = s.MfaSince });
    }

    /// <summary>Removes someone's authenticator (lost phone); they set up a new one at their next sign-in.</summary>
    [HttpDelete("access/users/{id:long}/mfa")]
    public async Task<IActionResult> Reset(long id)
    {
        if (!Can("users", "userUpdate")) return StatusCode(403, new { message = "Only people who can edit users can reset an authenticator." });
        if (id == Me) return BadRequest(new { message = "To change your own authenticator, use Sign-in security under your profile." });
        if (!await _db.Users.AnyAsync(u => u.Id == id && u.CompanyId == Company)) return NotFound();
        var r = await _mfa.RemoveAsync(id, Company, Me, code: null);
        return r == MfaService.CodeResult.Ok ? Ok(new { reset = true }) : Refused(r);
    }
}
