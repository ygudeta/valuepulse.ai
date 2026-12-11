using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Settings → About &amp; Stats: the build, the caller's company and its counts. Signed-in people only; nothing secret.</summary>
[ApiController]
[Route("system")]
public sealed class SystemInfoController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly ICurrentUserContext _me;
    private readonly IWebHostEnvironment _env;

    public SystemInfoController(AppDbContext db, ArangoGraphService graph, ICurrentUserContext me, IWebHostEnvironment env)
    {
        _db = db; _graph = graph; _me = me; _env = env;
    }

    [HttpGet("info")]
    public async Task<IActionResult> Info(CancellationToken ct)
    {
        var company = _me.CompanyId;
        var asm = Assembly.GetEntryAssembly();
        var version = asm?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
                      ?? asm?.GetName().Version?.ToString() ?? "dev";
        var built = asm?.Location is { Length: > 0 } loc && System.IO.File.Exists(loc) ? System.IO.File.GetLastWriteTimeUtc(loc) : (DateTime?)null;
        var co = await _db.Companies.AsNoTracking().Where(c => c.Id == company).Select(c => new { c.Id, c.Name, c.Status }).FirstOrDefaultAsync(ct);
        async Task<int> Boards()
        {
            try
            {
                return (await _graph.QueryAsync<int>("RETURN LENGTH(FOR b IN Board FILTER b.companyId == @c RETURN 1)",
                    new Dictionary<string, object> { { "c", company } })).FirstOrDefault();
            }
            catch { return 0; }
        }
        var uptime = DateTime.Now - Process.GetCurrentProcess().StartTime;
        return Ok(new
        {
            version,
            build = built?.ToString("yyyyMMdd.HHmm"),
            released = built,
            environment = _env.EnvironmentName.ToLowerInvariant(),
            about = "valuepulse is a self-hosted data and AI workspace: governed data products, BI, documents, collaboration and decisions on your own cloud.",
            company = co == null ? null : new { id = co.Id.ToString(), co.Name, co.Status },
            stats = new
            {
                users = await _db.Users.CountAsync(u => u.CompanyId == company && u.Kind != "service", ct),
                products = await _db.Products.CountAsync(p => p.CompanyId == company && p.Status != "deleted", ct),
                connections = await _db.Connections.CountAsync(c => c.CompanyId == company, ct),
                roles = await _db.Roles.CountAsync(r => r.CompanyId == company, ct),
                biboards = await Boards(),
                workflows = await _db.Workflows.CountAsync(w => w.CompanyId == company, ct),
            },
            runtime = new
            {
                uptime = $"{(int)uptime.TotalDays}d {uptime.Hours}h {uptime.Minutes}m",
                timezone = "UTC",
            },
            links = new { website = "https://www.valuepulse.ai", docs = "https://github.com/ygudeta/valuepulse.ai/tree/main/guide", source = "https://github.com/ygudeta/valuepulse.ai" },
        });
    }
}
