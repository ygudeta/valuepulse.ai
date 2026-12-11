using System.Security.Claims;
using System.Text.Json;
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

public class WhoLive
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
        var outPath = Environment.GetEnvironmentVariable("WHO_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var who = scope.ServiceProvider.GetRequiredService<WhoHasAccessService>();
        var grants = scope.ServiceProvider.GetRequiredService<IResourceGrantService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new ClaimsPrincipal(new ClaimsIdentity());
        string J(object o) => JsonSerializer.Serialize(o);
        try
        {
            var before = await who.GetAsync("product", "18", user);
            log.Add($"before: restricted={before.Restricted} roles={string.Join(",", before.Roles.Select(r => r.Name + (r.CanView ? ":opens" : "")))}");
            var g = await grants.CreateAsync("product", "18", new ResourceGrantWritePayload { Name = "zz-test Restricted (owner only)", Permissions = new() { "productDetailsRead" }, Principals = new() { new GrantPrincipalInputDto { From = "user", Entity = "2" } } }, user);
            log.Add($"restrict grant: expiry={(g.Expiry == null ? "standing (owner)" : g.Expiry.ToString())}");
            var mid = await who.GetAsync("product", "18", user);
            log.Add($"after restrict: restricted={mid.Restricted} grants={mid.Grants.Count} (owner-only)");
            await grants.DeleteAsync("product", "18", Guid.Parse(g.Id), user);
            var after = await who.GetAsync("product", "18", user);
            log.Add($"after revoking it: restricted={after.Restricted}");
        }
        catch (Exception ex) { log.Add("ERROR: " + ex); }
        finally
        {
            var left = await db.ResourceGrants.Where(g => g.CompanyId == 2 && g.Name.StartsWith("zz-test")).ToListAsync();
            db.ResourceGrants.RemoveRange(left);
            await db.SaveChangesAsync();
            log.Add($"cleanup: removed {left.Count}");
            File.WriteAllLines(outPath!, log);
        }
    }
}
