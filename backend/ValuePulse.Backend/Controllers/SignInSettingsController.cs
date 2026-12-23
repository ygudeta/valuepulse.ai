using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Access management → Sign-in security → Organization sign-in: the Microsoft Entra tenants and Google Workspace
/// domains this company trusts, and whether their people may join on their own (as New member).
/// <para>Ownership is proven by signing in: an admin can add only the tenant / Workspace domain of their own current
/// sign-in (a back-office operator may add any, when setting up a customer). Each tenant or domain belongs to one
/// company.</para>
/// </summary>
[ApiController]
[GovernanceSettingsUnavailableFilter]
[Route("access/signin")]
public sealed class SignInSettingsController : ControllerBase
{
    private static readonly HashSet<string> PublicDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "live.com", "msn.com", "yahoo.com", "icloud.com",
        "me.com", "aol.com", "proton.me", "protonmail.com", "gmx.com", "mail.com", "yandex.com",
    };

    private readonly GovernanceSettingsService _settings;
    private readonly ICurrentUserContext _current;
    private readonly AccessEventLog _audit;
    private readonly IAuthorizationService _auth;

    public SignInSettingsController(GovernanceSettingsService settings, ICurrentUserContext current, AccessEventLog audit, IAuthorizationService auth)
    {
        _settings = settings;
        _current = current;
        _audit = audit;
        _auth = auth;
    }

    public sealed record AddPayload(string? Value);
    public sealed record AutoJoinPayload(bool AutoJoin);

    private bool CanView => DirectoryGuard.Has(User, "users", "usersList") || DirectoryGuard.Has(User, "roles", "rolesList");
    private bool CanEdit => DirectoryGuard.Has(User, "roles", "roleUpdate");
    private async Task<bool> IsOperatorAsync() => (await _auth.AuthorizeAsync(User, null, "BackofficeAdmin")).Succeeded;

    private async Task<object> ViewAsync()
    {
        var s = await _settings.GetAsync(_current.CompanyId);
        return new
        {
            tenants = s.EntraTenantIds,
            domains = s.GoogleDomains,
            autoJoin = s.AutoJoin,
            canEdit = CanEdit,
            operatorMode = await IsOperatorAsync(),
            current = new
            {
                provider = User.FindFirst("vp_idp")?.Value,
                tenant = User.FindFirst("vp_idp_tid")?.Value,
                domain = User.FindFirst("vp_idp_hd")?.Value,
            },
        };
    }

    [HttpGet]
    public async Task<IActionResult> Get() =>
        CanView ? Ok(await ViewAsync()) : StatusCode(403, new { message = "You don't have access to sign-in settings." });

    [HttpPost("tenants")]
    public Task<IActionResult> AddTenant([FromBody] AddPayload? p) => AddAsync(tenant: true, p?.Value);

    [HttpPost("domains")]
    public Task<IActionResult> AddDomain([FromBody] AddPayload? p) => AddAsync(tenant: false, p?.Value);

    private async Task<IActionResult> AddAsync(bool tenant, string? asked)
    {
        if (!CanEdit) return StatusCode(403, new { message = "Only people who manage roles can change sign-in settings." });
        var mine = User.FindFirst(tenant ? "vp_idp_tid" : "vp_idp_hd")?.Value;
        string? value;
        if (!string.IsNullOrWhiteSpace(asked) && !string.Equals(asked.Trim(), mine, StringComparison.OrdinalIgnoreCase))
        {
            // another tenant/domain than the one you're signed in with: only the platform operator may vouch for it
            if (!await IsOperatorAsync())
                return BadRequest(new { message = tenant
                    ? "Sign in with Microsoft from that organization to add it (this proves it is yours)."
                    : "Sign in with a Google Workspace account of that domain to add it (this proves it is yours)." });
            value = asked.Trim().ToLowerInvariant();
        }
        else value = mine;
        if (string.IsNullOrWhiteSpace(value))
            return BadRequest(new { message = tenant
                ? "You're not signed in with a Microsoft work account. Sign out and sign in with Microsoft to add your organization."
                : "You're not signed in with a Google Workspace account. Sign out and sign in with Google using your work address." });
        if (tenant && !Guid.TryParse(value, out _)) return BadRequest(new { message = "A Microsoft tenant id is a GUID." });
        if (!tenant && (PublicDomains.Contains(value) || !value.Contains('.'))) return BadRequest(new { message = $"{value} is a public email domain; it can't belong to one company." });

        var owner = await _settings.OwnerOfAsync(tenant ? value : null, tenant ? null : value);
        if (owner != null && owner.CompanyId != _current.CompanyId)
            return Conflict(new { message = "This organization is already connected to another ValuePulse company." });

        var s = await _settings.GetAsync(_current.CompanyId);
        var tenants = s.EntraTenantIds.ToList();
        var domains = s.GoogleDomains.ToList();
        (tenant ? tenants : domains).Add(value);
        await _settings.SaveSignInAsync(_current.CompanyId, tenants, domains, s.AutoJoin, User.Identity?.Name);
        await _audit.WriteAsync(_current.CompanyId, "Company", _current.CompanyId.ToString(), _current.UserId,
            tenant ? "signin.tenant.add" : "signin.domain.add", true, "signin", detail: value, collapse: false);
        return Ok(await ViewAsync());
    }

    [HttpDelete("tenants/{value}")]
    public Task<IActionResult> RemoveTenant(string value) => RemoveAsync(tenant: true, value);

    [HttpDelete("domains/{value}")]
    public Task<IActionResult> RemoveDomain(string value) => RemoveAsync(tenant: false, value);

    private async Task<IActionResult> RemoveAsync(bool tenant, string value)
    {
        if (!CanEdit) return StatusCode(403, new { message = "Only people who manage roles can change sign-in settings." });
        var s = await _settings.GetAsync(_current.CompanyId);
        var v = value.Trim().ToLowerInvariant();
        var tenants = s.EntraTenantIds.Where(t => t != v || !tenant).ToList();
        var domains = s.GoogleDomains.Where(d => d != v || tenant).ToList();
        await _settings.SaveSignInAsync(_current.CompanyId, tenants, domains, s.AutoJoin, User.Identity?.Name);
        await _audit.WriteAsync(_current.CompanyId, "Company", _current.CompanyId.ToString(), _current.UserId,
            tenant ? "signin.tenant.remove" : "signin.domain.remove", true, "signin", detail: v, collapse: false);
        return Ok(await ViewAsync());
    }

    [HttpPut("autojoin")]
    public async Task<IActionResult> SetAutoJoin([FromBody] AutoJoinPayload p)
    {
        if (!CanEdit) return StatusCode(403, new { message = "Only people who manage roles can change sign-in settings." });
        var s = await _settings.GetAsync(_current.CompanyId);
        await _settings.SaveSignInAsync(_current.CompanyId, s.EntraTenantIds, s.GoogleDomains, p.AutoJoin, User.Identity?.Name);
        await _audit.WriteAsync(_current.CompanyId, "Company", _current.CompanyId.ToString(), _current.UserId,
            "signin.autojoin", true, "signin", detail: p.AutoJoin ? "on" : "off", collapse: false);
        return Ok(await ViewAsync());
    }
}
