using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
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

    private bool Enabled =>
        _env.IsDevelopment() && string.Equals(_cfg["Auth:DevSessionBridge"], "true", StringComparison.OrdinalIgnoreCase)
        && HttpContext.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip);

    /// <summary>
    /// Local testing of tenants: every user of every company, one click signs this browser in as them (cookie session,
    /// so second-factor rules apply as for a real sign-in). Development + Auth:DevSessionBridge + this machine only.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("bff/dev/switch")]
    public async Task<IActionResult> SwitchPage()
    {
        if (!Enabled) return NotFound();
        var companies = await _db.Companies.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, c.Name }).ToListAsync();
        var users = await _db.Users.AsNoTracking().OrderBy(u => u.Id)
            .Select(u => new { u.Id, u.Name, u.Email, u.CompanyId, u.Status, Role = _db.Roles.Where(r => r.Id == u.RoleId).Select(r => r.Name).FirstOrDefault() }).ToListAsync();
        var products = await _db.Products.AsNoTracking().Where(p => p.Status != "deleted").GroupBy(p => p.CompanyId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
        long? me = User.Identity?.IsAuthenticated == true ? _current.UserId : null;
        static string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        var sb = new System.Text.StringBuilder();
        sb.Append(@"<!doctype html><html><head><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>Switch user (dev)</title>
<style>:root{color-scheme:light dark;--b:#e5e7eb;--m:#6b7280;--a:#4f46e5}body{font:14px system-ui;margin:0 auto;max-width:980px;padding:24px 16px}
h1{font-size:20px;margin:0 0 4px}p{color:var(--m);margin:0 0 20px}section{border:1px solid var(--b);border-radius:12px;margin:0 0 16px;overflow:hidden}
h2{font-size:15px;margin:0;padding:12px 16px;border-bottom:1px solid var(--b);display:flex;gap:8px;align-items:baseline}h2 small{color:var(--m);font-weight:400}
table{width:100%;border-collapse:collapse}td{padding:8px 16px;border-top:1px solid var(--b)}tr:first-child td{border-top:0}td.m{color:var(--m)}
button{font:inherit;border:1px solid var(--a);color:var(--a);background:none;border-radius:8px;padding:4px 12px;cursor:pointer;white-space:nowrap}button:hover{background:var(--a);color:#fff}
.me{font-weight:600;color:var(--a)}</style></head><body>
<h1>Switch user</h1><p>Local development only. Each company is a separate tenant; sign in as anyone to see the platform as they do. Two-step verification still applies to people who set it up.</p>");
        foreach (var c in companies)
        {
            sb.Append($"<section><h2>{H(c.Name)} <small>company {c.Id} · {products.GetValueOrDefault(c.Id)} products</small></h2><table>");
            foreach (var u in users.Where(u => u.CompanyId == c.Id))
            {
                var current = me == u.Id;
                sb.Append($"<tr><td>{H(u.Name)}{(current ? " <span class=me>· you are signed in as this user</span>" : "")}</td><td class=m>{H(u.Email)}</td><td class=m>{H(u.Role)}</td><td class=m>{H(u.Status)}</td>")
                  .Append($"<td style='text-align:right'><form method=post action='switch/{u.Id}'><button>Sign in as</button></form></td></tr>");
            }
            sb.Append("</table></section>");
        }
        sb.Append("</body></html>");
        // the API's default no-referrer policy makes a browser send this form with Origin "null", which the
        // cross-site request check refuses once a session cookie exists; same-origin keeps the real origin
        Response.Headers["Referrer-Policy"] = "same-origin";
        return Content(sb.ToString(), "text/html; charset=utf-8");
    }

    [AllowAnonymous]
    [HttpPost("bff/dev/switch/{userId:long}")]
    public async Task<IActionResult> SwitchTo(long userId)
    {
        if (!Enabled) return NotFound();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return NotFound();
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, ApplicationSessionPrincipalFactory.Create(user, role));
        return Redirect("/");
    }
}
