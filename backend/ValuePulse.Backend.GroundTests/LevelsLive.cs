using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace GroundTests;

public class LevelsLive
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
        var outPath = Environment.GetEnvironmentVariable("LEVELS_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<AccessLevelService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        async Task Try(string label, Func<Task<object?>> act)
        {
            try { var r = await act(); log.Add($"{label}: OK {(r is AccessLevelDto d ? $"{d.Name} [{d.Access}] {d.Permissions.Count} perms" : r)}"); }
            catch (InvalidOperationException ex) { log.Add($"{label}: refused - {ex.Message}"); }
        }
        try
        {
            AccessLevelDto? created = null;
            await Try("create read level", async () => created = await svc.CreateAsync("product", new() { Name = "zz-test Finance Auditor", Description = "Quarterly audits", Permissions = new() { "productDetailsRead", "productAuditRead", "productQuery" } }));
            await Try("create elevated level", async () => await svc.CreateAsync("product", new() { Name = "zz-test Certifier", Permissions = new() { "productDetailsRead", "productCertify" } }));
            await Try("duplicate name (case-insensitive)", async () => await svc.CreateAsync("product", new() { Name = "ZZ-TEST finance auditor", Permissions = new() { "productDetailsRead" } }));
            await Try("built-in name", async () => await svc.CreateAsync("product", new() { Name = "Analyst", Permissions = new() { "productDetailsRead" } }));
            await Try("unknown permission", async () => await svc.CreateAsync("product", new() { Name = "zz-test bad", Permissions = new() { "dropDatabase" } }));
            await Try("no permissions", async () => await svc.CreateAsync("product", new() { Name = "zz-test empty", Permissions = new() }));
            var list = await svc.ListAsync("product");
            log.Add("list: " + string.Join(", ", list.Select(l => $"{l.Name} (by {l.CreatedBy})")));
            await Try("rename", async () => await svc.UpdateAsync("product", Guid.Parse(created!.Id), new() { Name = "zz-test Auditor", Permissions = created.Permissions }));
            log.Add($"delete: {await svc.DeleteAsync("product", Guid.Parse(created!.Id))}");
        }
        catch (Exception ex) { log.Add("ERROR: " + ex); }
        finally
        {
            var left = await db.AccessLevels.Where(l => l.CompanyId == 2 && l.Name.StartsWith("zz-test")).ToListAsync();
            db.AccessLevels.RemoveRange(left);
            await db.SaveChangesAsync();
            log.Add($"cleanup: removed {left.Count}; remaining test levels = {await db.AccessLevels.CountAsync(l => l.Name.StartsWith("zz-test"))}");
            File.WriteAllLines(outPath!, log);
        }
    }
}
