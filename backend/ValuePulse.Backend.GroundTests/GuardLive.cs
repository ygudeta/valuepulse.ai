using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
namespace GroundTests;
public class TestUser : ValuePulse.Backend.API.Services.Auth.ICurrentUserContext
{
    public TestUser(long u, long c) { UserId = u; CompanyId = c; }
    public long UserId { get; }
    public long CompanyId { get; }
    public long RoleId => 0;
}
public class GuardLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("GD_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        var key = "***REMOVED***";
        var lines = new List<string>();
        async Task<string> As(long userId, params string[] scopes)
        {
            using var scope = f.Services.CreateScope();
            var sp = scope.ServiceProvider;
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()), new("company_id", "2") };
            claims.AddRange(scopes.Select(s => new Claim("scope", s)));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "t"));
            var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            // the real evaluator and guard, as this user (the test host pins its own user otherwise)
            var who = new TestUser(userId, 2);
            var guard = new ValuePulse.Backend.API.Services.ResourceGrants.TableAccessGuard(new ValuePulse.Backend.API.Services.ResourceGrants.ResourceAccessEvaluator(db, who), db, who);
            try { return await guard.DenyReasonAsync(key, "repositoryQualityRead", principal) ?? "ALLOWED"; }
            catch (Exception e) { return "ERROR " + e.Message; }
        }
        var technical = new[] { "repositories:repositoryQualityRead", "products:productDetailsRead" };
        var business = new[] { "products:productDetailsRead" };
        Guid? created = null;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            var asset = db.Products.First(p => p.RepositoryId == key);
            lines.Add($"asset product: {asset.Id} '{asset.Name}' owner={asset.OwnerId}");
            lines.Add("existing grants on table: " + db.ResourceGrants.Count(g => g.ResourceKind == "repository" && g.ResourceId == key) + ", on asset product: " + db.ResourceGrants.Count(g => g.ResourceKind == "product" && g.ResourceId == asset.Id.ToString()));
            lines.Add("A technical, nothing restricted → " + await As(999, technical));
            lines.Add("B business role (no repository permission) → " + await As(999, business));
            // C: restrict the data product to user 2 only (temporary, local DB)
            var g = new ValuePulse.Backend.Models.DB.ResourceGrantDb
            {
                Id = Guid.NewGuid(), CompanyId = 2, ResourceKind = "product", ResourceId = asset.Id.ToString(), Name = "guard test (temporary)", OwnerUserId = 2, Status = "active",
                Permissions = { new() { PermissionKey = "productDetailsRead" } },
                Principals = { new() { PrincipalKind = "user", PrincipalId = 2 } },
            };
            db.ResourceGrants.Add(g);
            await db.SaveChangesAsync();
            created = g.Id;
        }
        try
        {
            lines.Add("C technical, data product restricted, no product access → " + await As(999, technical));
            lines.Add("C' user 2 (granted on the product) → " + await As(2, technical));
        }
        finally
        {
            using var scope = f.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            var g = db.ResourceGrants.Include(x => x.Permissions).Include(x => x.Principals).First(x => x.Id == created);
            db.ResourceGrants.Remove(g);
            await db.SaveChangesAsync();
            lines.Add("cleanup: temporary grant removed; grants on asset product now " + db.ResourceGrants.Count(x => x.ResourceKind == "product" && x.ResourceId == g.ResourceId));
        }
        File.WriteAllLines(outPath, lines);
    }
}
