using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
namespace GroundTests;
public class BoardListLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("BL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
        bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"), new Claim("scope", "bi:biBoardsList"), new Claim("scope", "bi:biBoardDetailsRead"), new Claim("scope", "bi:biBoardDelete"), new Claim("scope", "bi:biBoardBulkDelete") }, "t")) } };
        var del = Environment.GetEnvironmentVariable("BL_DELETE");
        if (!string.IsNullOrEmpty(del))
        {
            var d = await bi.DeleteBoards(new ValuePulse.Backend.Models.API.Resources.BoardDeletePayload { Boards = del.Split(',').ToList() }) as ObjectResult;
            File.WriteAllText(outPath + ".deleted.json", JsonSerializer.Serialize(d?.Value));
        }
        var res = await bi.GetBoards(false) as ObjectResult;
        File.WriteAllText(outPath, JsonSerializer.Serialize(res?.Value));
    }
}
