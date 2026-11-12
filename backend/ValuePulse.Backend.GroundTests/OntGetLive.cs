using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class OntGetLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("OG_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var c = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.SemanticViewController>(scope.ServiceProvider);
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"), new Claim("scope", "products:productsList"), new Claim("scope", "products:productDetailsRead") }, "t")) } };
        var grounding = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.OntologyGrounding>();
        var r = await c.GetProductOntology(18, grounding);
        File.WriteAllText(outPath, JsonSerializer.Serialize(((ObjectResult)r).Value));
    }
}
