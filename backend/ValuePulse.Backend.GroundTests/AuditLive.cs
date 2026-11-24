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

public class AuditLive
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
        var outPath = Environment.GetEnvironmentVariable("AUDIT_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        var start = DateTime.UtcNow.AddSeconds(-1);
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var eval = sp.GetRequiredService<IResourceAccessEvaluator>();
        var grants = sp.GetRequiredService<IResourceGrantService>();
        var audit = sp.GetRequiredService<AuditService>();
        var db = sp.GetRequiredService<AppDbContext>();
        var withScopes = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "products:productDetailsRead"), new Claim("scope", "products:productAuditRead") }, "test"));
        var none = new ClaimsPrincipal(new ClaimsIdentity());
        try
        {
            log.Add($"owner opens details -> {await eval.HasProductPermissionAsync(18, "productDetailsRead", withScopes)}");
            log.Add($"query without role permission -> {await eval.HasProductPermissionAsync(18, "productQuery", withScopes)}");
            log.Add($"repeat open (collapsed) -> {await eval.HasProductPermissionAsync(18, "productDetailsRead", withScopes)}");
            var g = await grants.CreateAsync("product", "18", new ResourceGrantWritePayload { Name = "zz-test audit", Permissions = new() { "productDetailsRead" }, Principals = new() { new GrantPrincipalInputDto { From = "role", Entity = "2" } } }, none);
            await grants.DeleteAsync("product", "18", Guid.Parse(g.Id), none);

            var trail = await audit.GetTrailAsync("product", "18", 30);
            log.Add($"trail summary: events={trail.Summary.Events} people={trail.Summary.People} denied={trail.Summary.Denied} changes={trail.Summary.Changes}");
            foreach (var e in trail.Events.Where(e => e.At >= start).Take(6))
                log.Add($"  {e.At:HH:mm:ss} {e.User?.Name} {e.Action} allowed={e.Allowed} via={e.Via} {e.Detail}");

            foreach (var (kind, id) in new[] { ("product", "1"), ("product", "18"), ("connection", "1") })
            {
                var src = await audit.GetSourceAsync(kind, id, 30);
                log.Add($"source {kind}/{id}: available={src.Available} platform={src.Platform} scope=[{string.Join(", ", src.Scope.Take(4))}{(src.Scope.Count > 4 ? $" +{src.Scope.Count - 4}" : "")}] events={src.Events.Count} {src.Reason}");
                foreach (var e in src.Events.Where(x => x.WhoName != null).GroupBy(x => x.WhoName).Select(g => g.First()).Take(3)) log.Add($"    {e.At} whoName={e.WhoName} email={e.Who} runAs={e.RunAs} acting={e.ActingResource} {e.Service}/{e.Action} status={e.Status} err={e.ErrorMessage} level={e.AuditLevel} session={e.SessionId?[..Math.Min(12, e.SessionId.Length)]} params={e.Params?[..Math.Min(90, e.Params.Length)]}");
            }
        }
        catch (Exception ex) { log.Add("ERROR: " + ex); }
        finally
        {
            var ev = await db.AccessEvents.Where(e => e.CompanyId == 2 && e.AtUtc >= start).ToListAsync();
            db.AccessEvents.RemoveRange(ev);
            var gr = await db.ResourceGrants.Where(x => x.Name.StartsWith("zz-test")).ToListAsync();
            db.ResourceGrants.RemoveRange(gr);
            await db.SaveChangesAsync();
            log.Add($"cleanup: removed {ev.Count} test events, {gr.Count} grants");
            File.WriteAllLines(outPath!, log);
        }
    }
}
