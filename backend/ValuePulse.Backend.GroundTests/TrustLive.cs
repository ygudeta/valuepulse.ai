using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class TrustLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("TR_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var id = Environment.GetEnvironmentVariable("TR_ID")!;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
        bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"), new Claim("scope", "bi:biBoardsList"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead") }, "t")) } };
        string Show(IActionResult r) => r is ObjectResult o ? $"{o.StatusCode ?? 200} {JsonSerializer.Serialize(o.Value, new JsonSerializerOptions { WriteIndented = true })}" : r.GetType().Name;
        var lines = new List<string> { "trust: " + Show(await bi.GetTrust(id)) };
        // the requester may not certify their own request
        lines.Add("certify (not the assigned reviewer): " + Show(await bi.Certify(id, new() { Action = "certify", Attested = new() { "reconciled", "scope" } })));
        lines.Add("request without reviewer: " + Show(await bi.Certify("264250663", new() { Action = "request" })));
        lines.Add("request myself as reviewer: " + Show(await bi.Certify("264250663", new() { Action = "request", ReviewerId = 2 })));
        lines.Add("request unknown reviewer: " + Show(await bi.Certify("264250663", new() { Action = "request", ReviewerId = 999999 })));
        File.WriteAllLines(outPath, lines);
    }
}
