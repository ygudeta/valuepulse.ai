using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Repository;

namespace GroundTests;

public class ConnLive
{
    private sealed class Me : ICurrentUserContext { public long UserId => 2; public long CompanyId => 2; public long RoleId => 2; }
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s => { s.RemoveAll<IHostedService>(); s.RemoveAll<ICurrentUserContext>(); s.AddScoped<ICurrentUserContext, Me>(); });
        }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CONN_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var grants = sp.GetRequiredService<IResourceGrantService>();
        var risk = sp.GetRequiredService<AccessRiskService>();
        var levels = sp.GetRequiredService<AccessLevelService>();
        var db = sp.GetRequiredService<AppDbContext>();
        var user = new ClaimsPrincipal(new ClaimsIdentity());
        var role = new GrantPrincipalInputDto { From = "role", Entity = "2" };
        var owner = new GrantPrincipalInputDto { From = "user", Entity = "2" };
        try
        {
            var g1 = await grants.CreateAsync("connection", "1", new ResourceGrantWritePayload { Name = "zz-test conn read", Permissions = new() { "connectionDetailsRead", "connectionRepositoryRead", "connectionQuery" }, Principals = new() { role } }, user);
            log.Add($"read/no expiry -> {(g1.Expiry!.Value - DateTime.UtcNow).TotalDays:F1} days, access={g1.Access}");
            try
            {
                await grants.CreateAsync("connection", "1", new ResourceGrantWritePayload { Name = "zz-test conn update 10d", Permissions = new() { "connectionUpdate" }, Principals = new() { role }, Expiry = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd") }, user);
                log.Add("elevated 10d -> UNEXPECTEDLY ACCEPTED");
            }
            catch (InvalidOperationException ex) { log.Add($"elevated 10d -> refused: {ex.Message}"); }
            var g3 = await grants.CreateAsync("connection", "1", new ResourceGrantWritePayload { Name = "zz-test conn update default", Permissions = new() { "connectionUpdate" }, Principals = new() { role } }, user);
            log.Add($"elevated/no expiry -> {(g3.Expiry!.Value - DateTime.UtcNow).TotalDays:F1} days");
            var g4 = await grants.CreateAsync("connection", "1", new ResourceGrantWritePayload { Name = "zz-test conn owner", Permissions = new() { "connectionUpdate" }, Principals = new() { owner } }, user);
            log.Add($"owner/no expiry -> {(g4.Expiry == null ? "permanent allowed" : g4.Expiry.ToString())}");
            var lvl = await levels.CreateAsync("connection", new() { Name = "zz-test Catalog Browser", Permissions = new() { "connectionDetailsRead", "connectionRepositoryRead" } });
            log.Add($"connection level -> {lvl.Name} [{lvl.Access}]");
            try { await levels.CreateAsync("connection", new() { Name = "zz-test bad", Permissions = new() { "productQuery" } }); log.Add("product key on connection level -> UNEXPECTEDLY ACCEPTED"); }
            catch (InvalidOperationException ex) { log.Add($"product key on connection level -> refused: {ex.Message}"); }
            var summary = await risk.GetAsync();
            foreach (var r in summary.Grants.Where(r => r.GrantName.StartsWith("zz-test")))
                log.Add($"  risk row: {r.Resource.Kind}/{r.Resource.Kit} {r.Resource.Name} {r.Identity.Name} {r.Access} exp={(r.Expiry?.ToString("yyyy-MM-dd") ?? "PERMANENT")} steward={r.Steward} risks=[{string.Join(",", r.Risks)}]");
            log.Add("policies: " + string.Join(", ", summary.Policies.Select(p => $"{p.Key} read {p.Value.MaxReadDays}d / elevated {p.Value.MaxElevatedDays}d")));
        }
        catch (Exception ex) { log.Add("ERROR: " + ex); }
        finally
        {
            var lg = await db.ResourceGrants.Where(g => g.CompanyId == 2 && g.Name.StartsWith("zz-test")).ToListAsync();
            db.ResourceGrants.RemoveRange(lg);
            var ll = await db.AccessLevels.Where(l => l.CompanyId == 2 && l.Name.StartsWith("zz-test")).ToListAsync();
            db.AccessLevels.RemoveRange(ll);
            await db.SaveChangesAsync();
            log.Add($"cleanup: removed {lg.Count} grants, {ll.Count} levels");
            File.WriteAllLines(outPath!, log);
        }
    }
}
