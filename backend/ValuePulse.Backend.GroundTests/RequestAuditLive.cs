using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using System.Text.Json;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// Live check, against the LOCAL database, that data access request create / withdraw / reject / approve each write a
/// request.* AccessEvent through the REAL AccessEventLog SQL insert, and that GET /audit/log and /audit/log/facets
/// (AuditLogController) and the product Audit tab (AuditService) return them with the actor.
/// The requester is an ordinary factory-test user (no admin scopes, no access to the product); everything it creates is removed.
public class RequestAuditLive
{
    private const long Company = 2, ProductOwner = 2;
    private sealed class Holder { public static long UserId = ProductOwner; }
    private sealed class Me : ICurrentUserContext { public long UserId => Holder.UserId; public long CompanyId => Company; public long RoleId => 2; }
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
        var outPath = Environment.GetEnvironmentVariable("REQUEST_AUDIT_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        var start = DateTime.UtcNow.AddSeconds(-2);
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var requests = sp.GetRequiredService<DataAccessRequests>();
        var tag = "factory-test-" + Guid.NewGuid().ToString("N")[..8];
        UserDB? user = null; ProductDB? product = null;
        var none = new ClaimsPrincipal(new ClaimsIdentity());
        var admin = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test"));
        try
        {
            user = new UserDB { CompanyId = Company, RoleId = 2, Status = "active", Kind = "person", Name = tag + " requester", Email = tag + "@example.test" };
            db.Users.Add(user);
            product = new ProductDB { CompanyId = Company, Name = tag + " product", Kit = "360", Status = "active", OwnerId = ProductOwner };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            log.Add($"setup: ordinary user {user.Id} (no scopes), product {product.Id} owned by user {ProductOwner}");

            var why = "factory-test: needs the data for the quarterly review";
            Holder.UserId = user.Id;
            var r1 = await requests.CreateAsync(none, product.Id, why, 3, default);
            log.Add($"create #{r1.Id} -> {r1.Status}");
            var w1 = await requests.WithdrawAsync(none, r1.Id, default);
            log.Add($"withdraw #{r1.Id} -> {w1.Status}");
            var r2 = await requests.CreateAsync(none, product.Id, why, 3, default);
            Holder.UserId = ProductOwner;
            var rej = await requests.RejectAsync(none, r2.Id, "factory-test: not this quarter", default);
            log.Add($"reject #{r2.Id} -> {rej.Status}");
            Holder.UserId = user.Id;
            var r3 = await requests.CreateAsync(none, product.Id, why, 3, default);
            Holder.UserId = ProductOwner;
            var app = await requests.ApproveAsync(none, r3.Id, null, "factory-test: ok", default);
            log.Add($"approve #{r3.Id} -> {app.Status}");

            // 1. the real rows in AccessEvents (written by the real SQL insert)
            var rows = await db.AccessEvents.AsNoTracking().Where(e => e.CompanyId == Company && e.ResourceKind == "product" && e.ResourceId == product.Id.ToString() && e.AtUtc >= start)
                .OrderBy(e => e.Id).ToListAsync();
            log.Add($"AccessEvents rows for the product: {rows.Count}");
            foreach (var e in rows) log.Add($"  {e.AtUtc:HH:mm:ss} user={e.UserId} {e.Action} allowed={e.Allowed} via={e.Via} grant={e.GrantId} channel={e.Channel} detail={e.Detail}");
            var actions = rows.Select(e => e.Action).ToList();
            log.Add("CHECK request.create x3: " + (actions.Count(a => a == "request.create") == 3));
            log.Add("CHECK request.withdraw/reject/approve once each: " + (actions.Count(a => a == "request.withdraw") == 1 && actions.Count(a => a == "request.reject") == 1 && actions.Count(a => a == "request.approve") == 1));
            log.Add("CHECK actors: create/withdraw by requester, reject/approve by owner: " + rows.All(e => e.UserId == (e.Action is "request.reject" or "request.approve" ? ProductOwner : user.Id)));
            log.Add("CHECK timestamps within 30s: " + rows.All(e => (DateTime.UtcNow - e.AtUtc).TotalSeconds < 30));

            // 2. GET /audit/log and /audit/log/facets as an admin; and as the ordinary user (must be refused)
            var ctl = new AuditLogController(db, new Me(), null!, sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>())
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = sp, User = admin } } };
            var facets = JsonSerializer.Serialize(((OkObjectResult)await ctl.Facets(default)).Value);
            foreach (var a in new[] { "request.create", "request.withdraw", "request.approve", "request.reject" })
                log.Add($"CHECK facets lists {a}: {facets.Contains("\"" + a + "\"")}");
            var list = (OkObjectResult)await ctl.List(new AuditLogController.Filter(null, null, null, null, "request.", "product", null, null, 0, 50), default);
            var listJson = JsonSerializer.Serialize(list.Value);
            log.Add($"CHECK /audit/log returns the requester by name for this product: {listJson.Contains(tag + " requester")} ; resource named: {listJson.Contains(tag + " product")}");
            var denied = new AuditLogController(db, new Me(), null!, sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>())
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = sp, User = none } } };
            var d1 = await denied.Facets(default);
            var d2 = await denied.List(new AuditLogController.Filter(null, null, null, null, null, null, null, null), default);
            log.Add($"CHECK ordinary user is refused: facets {(d1 as ObjectResult)?.StatusCode}, log {(d2 as ObjectResult)?.StatusCode}");

            // 3. the product Audit tab
            var trail = await sp.GetRequiredService<AuditService>().GetTrailAsync("product", product.Id.ToString(), 30);
            var shown = trail.Events.Where(e => e.Action.StartsWith("request.")).Select(e => $"{e.User?.Name}:{e.Action}").ToList();
            log.Add($"Audit tab trail request events: {shown.Count} -> {string.Join(", ", shown)}");
        }
        catch (Exception ex) { log.Add("ERROR: " + ex); }
        finally
        {
            Holder.UserId = ProductOwner;
            if (product != null)
            {
                var pid = product.Id.ToString();
                var ev = await db.AccessEvents.Where(e => e.CompanyId == Company && ((e.ResourceId == pid && e.AtUtc >= start) || e.Detail!.Contains(tag))).ToListAsync();
                db.AccessEvents.RemoveRange(ev);
                var gs = await db.ResourceGrants.Where(g => g.CompanyId == Company && g.ResourceKind == "product" && g.ResourceId == pid).ToListAsync();
                db.ResourceGrants.RemoveRange(gs);
                var ws = await db.Workflows.Where(w => w.CompanyId == Company && w.ProductId == product.Id && w.Type == "access").ToListAsync();
                db.Workflows.RemoveRange(ws);
                db.Products.Remove(product);
                log.Add($"cleanup: {ev.Count} events, {gs.Count} grants, {ws.Count} requests, 1 product");
            }
            if (user != null) db.Users.Remove(user);
            try { await db.SaveChangesAsync(); } catch (Exception ex) { log.Add("CLEANUP ERROR: " + ex.Message); }
            File.WriteAllLines(outPath!, log);
        }
    }
}
