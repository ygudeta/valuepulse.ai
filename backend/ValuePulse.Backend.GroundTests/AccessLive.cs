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
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// Live check of time-bound data-product access against the LOCAL database (company 2, user 2 = owner).
/// Creates test grants named "zz-test ...", verifies policy + risk view + expire/revoke, then deletes them.
public class AccessLive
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
        var outPath = Environment.GetEnvironmentVariable("ACCESS_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var grants = sp.GetRequiredService<IResourceGrantService>();
        var risk = sp.GetRequiredService<AccessRiskService>();
        var db = sp.GetRequiredService<AppDbContext>();
        var user = new ClaimsPrincipal(new ClaimsIdentity());
        var role = new GrantPrincipalInputDto { From = "role", Entity = "2" };
        var owner = new GrantPrincipalInputDto { From = "user", Entity = "2" };
        try
        {
            // 1. read-only, no expiry -> default 30 days
            var g1 = await grants.CreateAsync("product", "1", new ResourceGrantWritePayload { Name = "zz-test read default", Permissions = new() { "productDetailsRead", "productAIChat" }, Principals = new() { role } }, user);
            log.Add($"1 read/no expiry -> expiry {g1.Expiry:yyyy-MM-dd HH:mm} ({(g1.Expiry!.Value - DateTime.UtcNow).TotalDays:F1} days), access={g1.Access}");

            // 2. elevated asking for 60 days -> refused
            try
            {
                await grants.CreateAsync("product", "18", new ResourceGrantWritePayload { Name = "zz-test elevated 60d", Permissions = new() { "productUpdate" }, Principals = new() { role }, Expiry = DateTime.UtcNow.AddDays(60).ToString("yyyy-MM-dd") }, user);
                log.Add("2 elevated 60d -> UNEXPECTEDLY ACCEPTED");
            }
            catch (InvalidOperationException ex) { log.Add($"2 elevated 60d -> refused: {ex.Message}"); }

            // 3. elevated, no expiry -> default 7 days
            var g3 = await grants.CreateAsync("product", "18", new ResourceGrantWritePayload { Name = "zz-test elevated default", Permissions = new() { "productUpdate", "productCertify" }, Principals = new() { role } }, user);
            log.Add($"3 elevated/no expiry -> {(g3.Expiry!.Value - DateTime.UtcNow).TotalDays:F1} days, access={g3.Access}");

            // 4. owner, elevated, no expiry -> may stay permanent
            var g4 = await grants.CreateAsync("product", "1", new ResourceGrantWritePayload { Name = "zz-test owner standing", Permissions = new() { "productUpdate" }, Principals = new() { owner } }, user);
            log.Add($"4 owner/no expiry -> expiry {(g4.Expiry == null ? "none (permanent allowed)" : g4.Expiry.ToString())}");

            // 5+6. legacy rows written before the policy: permanent+old+unused, and an expired one
            var legacy = new ResourceGrantDb { Id = Guid.NewGuid(), CompanyId = 2, ResourceKind = "product", ResourceId = "5", Name = "zz-test legacy permanent", OwnerUserId = 2, CreatedUtc = DateTime.UtcNow.AddDays(-45) };
            legacy.Permissions.Add(new ResourceGrantPermissionDb { GrantId = legacy.Id, PermissionKey = "productDetailsRead" });
            legacy.Principals.Add(new ResourceGrantPrincipalDb { GrantId = legacy.Id, PrincipalKind = "role", PrincipalId = 2 });
            var expired = new ResourceGrantDb { Id = Guid.NewGuid(), CompanyId = 2, ResourceKind = "product", ResourceId = "7", Name = "zz-test expired", OwnerUserId = 2, CreatedUtc = DateTime.UtcNow.AddDays(-20), Expiry = DateTime.UtcNow.AddDays(-2) };
            expired.Permissions.Add(new ResourceGrantPermissionDb { GrantId = expired.Id, PermissionKey = "productQuery" });
            expired.Principals.Add(new ResourceGrantPrincipalDb { GrantId = expired.Id, PrincipalKind = "role", PrincipalId = 2 });
            db.ResourceGrants.AddRange(legacy, expired);
            await db.SaveChangesAsync();
            log.Add($"IsLive(expired)={ResourceAccessEvaluator.IsLive(expired, DateTime.UtcNow)}, IsLive(legacy)={ResourceAccessEvaluator.IsLive(legacy, DateTime.UtcNow)}");

            // risk view
            var summary = await risk.GetAsync();
            log.Add("cards: " + string.Join(", ", summary.Cards.Select(c => $"{c.Key}={c.Count}")));
            log.Add("suggestions: " + string.Join(" | ", summary.Suggestions.Select(s => $"{s.Title} [{s.Action} {s.GrantIds.Count}]")));
            foreach (var r in summary.Grants)
                log.Add($"  row: {r.GrantName,-28} {r.Identity.Kind}:{r.Identity.Name,-12} {r.Resource.Kit,-5} {r.Resource.Name[..Math.Min(28, r.Resource.Name.Length)],-28} {r.Access,-8} exp={(r.Expiry?.ToString("yyyy-MM-dd") ?? "PERMANENT"),-10} steward={r.Steward} risks=[{string.Join(",", r.Risks)}]");

            // fixes: expire legacy in 30 days, then revoke the expired one
            var fixedLegacy = await grants.SetExpiryAsync("product", "5", legacy.Id, DateTime.UtcNow.AddDays(30), user);
            log.Add($"expire legacy -> {fixedLegacy?.Expiry:yyyy-MM-dd}");
            log.Add($"revoke expired -> {await grants.DeleteAsync("product", "7", expired.Id, user)}");
            var after = await risk.GetAsync();
            log.Add("after fixes cards: " + string.Join(", ", after.Cards.Select(c => $"{c.Key}={c.Count}")));
        }
        catch (Exception ex) { log.Add("ERROR: " + ex); }
        finally
        {
            var leftovers = await db.ResourceGrants.Where(g => g.CompanyId == 2 && g.Name.StartsWith("zz-test")).ToListAsync();
            db.ResourceGrants.RemoveRange(leftovers);
            await db.SaveChangesAsync();
            log.Add($"cleanup: removed {leftovers.Count} test grants; remaining test grants = {await db.ResourceGrants.CountAsync(g => g.Name.StartsWith("zz-test"))}");
            File.WriteAllLines(outPath!, log);
        }
    }
}
