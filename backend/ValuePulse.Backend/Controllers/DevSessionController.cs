using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Local testing only: turns a bearer token into a browser (cookie) session, so the sign-in gates that apply to
/// browser sessions (second factor) can be exercised without Google/Microsoft. Exists only when the environment is
/// Development AND <c>Auth:DevSessionBridge</c> is true (set by local-dev/dev-env.sh); otherwise 404.
/// </summary>
[ApiController]
public sealed class DevSessionController : ControllerBase
{
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _cfg;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;

    public DevSessionController(IWebHostEnvironment env, IConfiguration cfg, AppDbContext db, ICurrentUserContext current)
    {
        _env = env;
        _cfg = cfg;
        _db = db;
        _current = current;
    }

    [HttpPost("bff/dev/session")]
    public async Task<IActionResult> Create()
    {
        if (!_env.IsDevelopment() || !string.Equals(_cfg["Auth:DevSessionBridge"], "true", StringComparison.OrdinalIgnoreCase)) return NotFound();
        if (!Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return BadRequest();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _current.UserId);
        if (user == null) return NotFound();
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, ApplicationSessionPrincipalFactory.Create(user, role));
        return Ok(new { session = true });
    }
}
