using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;

namespace GroundTests;

/// <summary>Times what opening a product loads. Runs when PT_OUT is set.</summary>
public class ProductTimingLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("PT_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        var log = new List<string>();
        var scopes = string.Join(" ", new[] { "productsList", "productDetailsRead", "productInsightsRead", "productGlossaryRead", "productOntologyRead", "productAIChat" }.Select(p => "products:" + p));
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }
            .Concat(scopes.Split(' ').Select(s => new Claim("scope", s))), "test"));

        async Task Time(string name, Func<IServiceProvider, Task> run)
        {
            using var scope = f.Services.CreateScope();
            var sw = Stopwatch.StartNew();
            string result = "ok";
            try { await run(scope.ServiceProvider); } catch (Exception ex) { result = ex.GetType().Name + ": " + ex.Message[..Math.Min(120, ex.Message.Length)]; }
            log.Add($"{name,-38} {sw.Elapsed.TotalSeconds,6:0.00}s  {result}");
        }
        ProductsController Ctrl(IServiceProvider sp)
        {
            var c = ActivatorUtilities.CreateInstance<ProductsController>(sp);
            c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = sp } };
            return c;
        }

        await Time("warm-up: products list", sp => Ctrl(sp).List(null, null));
        await Time("products list", sp => Ctrl(sp).List(null, null));
        await Time("product 18 (Airline 360) details", sp => Ctrl(sp).Get(18));
        await Time("product 18 details (2nd time)", sp => Ctrl(sp).Get(18));
        await Time("product 18 glossary", sp => Ctrl(sp).GetGlossary(18));
        await Time("product 18 insights", sp => Ctrl(sp).GetInsights(18));
        if (Environment.GetEnvironmentVariable("PT_IDLE") == "1")
        {
            await Task.Delay(TimeSpan.FromSeconds(40));
            await Time("products list after 40s idle", sp => Ctrl(sp).List(null, null));
        }
        await Time("PulseIQ context build (open chat)", async sp =>
        {
            var sm = sp.GetRequiredService<ISessionManager>();
            await sm.GetActiveContextForRequestAsync(new UserMessageRequest { SessionId = "timing-" + Guid.NewGuid().ToString("N")[..8], ProductId = 18, UserId = 2, TenantId = 2, Message = "hi" }, "timing");
        });
        File.WriteAllLines(outPath, log);
    }
}
