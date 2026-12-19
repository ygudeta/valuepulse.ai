using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>The company default for "Certified sources only": admin-only change, fail-closed reading, and the refusal reply.</summary>
public class CertifiedSourcesControllerTests
{
    private static ClaimsPrincipal User(params string[] scopes) =>
        new(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)).Append(new Claim("company_id", "7")), "test"));

    private static CertifiedSourcesController Controller(ClaimsPrincipal user, IConfiguration? config = null) =>
        new(config ?? new ConfigurationBuilder().Build(), null!, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = user } },
        };

    [Fact]
    public async Task Put_ByNonAdmin_IsForbidden()
    {
        var res = await Controller(User("governance:governancePage")).Put(new CertifiedSourcesController.ModePayload("on"));
        Assert.Equal(403, Assert.IsType<ObjectResult>(res).StatusCode);
    }

    [Fact]
    public async Task Put_WithoutAnyScope_IsForbidden()
    {
        var res = await Controller(User()).Put(new CertifiedSourcesController.ModePayload("on"));
        Assert.Equal(403, Assert.IsType<ObjectResult>(res).StatusCode);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Put_ByAdmin_WithUnknownMode_IsRejected(string? mode)
    {
        var res = await Controller(User("governance:governancePage", "roles:roleUpdate")).Put(new CertifiedSourcesController.ModePayload(mode));
        Assert.IsType<BadRequestObjectResult>(res);
    }

    [Theory]
    [InlineData(null, "off")]
    [InlineData("", "off")]
    [InlineData("garbage", "on")] // an unreadable saved value fails closed
    [InlineData("ON", "on")]
    [InlineData("choose", "choose")]
    public async Task CompanyMode_FallsBackToConfig_UnsetMeansOff_UnknownFailsClosed(string? configured, string expected)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["PulseIQ:CertifiedSourcesMode"] = configured }).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(cfg).BuildServiceProvider();
        var mode = await CertifiedSourcesController.CompanyModeAsync(services, "7");
        Assert.Equal(expected, Valuepulse.Backend.Agents.Pipeline.CertifiedSourcesPolicy.NormalizeMode(mode));
    }

    [Fact]
    public async Task Get_ReturnsTheCompanyDefault()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["PulseIQ:CertifiedSourcesMode:7"] = "on" }).Build();
        var c = Controller(User(), cfg);
        c.ControllerContext.HttpContext.RequestServices = new ServiceCollection().AddSingleton<IConfiguration>(cfg).BuildServiceProvider();
        var ok = Assert.IsType<OkObjectResult>(await c.Get());
        Assert.Equal("on", ok.Value!.GetType().GetProperty("mode")!.GetValue(ok.Value));
    }

    [Fact]
    public void Refusal_IsPlain_ShowsModeOnAndUsesNothing()
    {
        var conv = AgentHub.CertifiedRefusalConversation("how many cancelled flights?", "No certified data product covers it.");
        var html = conv.Chunks!.OfType<ValuePulse.Backend.API.Hubs.Mapper.FormatHtmlDto>().Single().Data;
        Assert.Contains("can&#39;t answer this from certified data", html, StringComparison.OrdinalIgnoreCase);
        var ctx = conv.Chunks!.OfType<ValuePulse.Backend.API.Hubs.Mapper.FormatAnswerContextDto>().Single().Data;
        Assert.True(ctx.Certified!.Refused);
        Assert.Empty(ctx.Certified.Products);
        Assert.Empty(ctx.Certified.Metrics);
    }
}
