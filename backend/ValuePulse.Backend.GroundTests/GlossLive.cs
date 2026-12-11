using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class GlossLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("GL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var pc = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.ProductsController>(scope.ServiceProvider);
        pc.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) } };
        string Show(object r) => r switch { ObjectResult o => $"{o.StatusCode ?? 200} {Trim(o.Value)}", ActionResult<ValuePulse.Backend.Models.API.Base.DocumentApiResponse<ValuePulse.Backend.Models.API.Products.Glossary>> a => Show((object?)a.Result ?? a.Value!), _ => r.GetType().Name };
        string Trim(object? v) { var j = JsonSerializer.Serialize(v); var d = JsonDocument.Parse(j).RootElement; if (d.TryGetProperty("Data", out var data)) return $"governance={data.GetProperty("Governance")} reviewers={data.GetProperty("Reviewers")} me={data.GetProperty("Me")} contentLen={data.GetProperty("Content").GetString()?.Length}"; return j; }
        var lines = new List<string> { "get: " + Show(await pc.GetGlossary(18)) };
        lines.Add("request no reviewer: " + Show(await pc.CertifyGlossary(18, new() { Action = "request" })));
        lines.Add("request self: " + Show(await pc.CertifyGlossary(18, new() { Action = "request", ReviewerId = 2 })));
        lines.Add("certify w/o request: " + Show(await pc.CertifyGlossary(18, new() { Action = "certify" })));
        lines.Add("suggestion none: " + Show(await pc.GlossarySuggestion(18, new() { Action = "accept" })));
        File.WriteAllLines(outPath, lines);
    }
}
