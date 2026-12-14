using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Sandboxes;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Every refused sandbox call is on the company record.</summary>
public class SandboxRefusalAuditTests
{
    private const long Company = 10, Nova = 100, Ada = 101;

    private sealed class Caller(long user) : ICurrentUserContext
    {
        public long UserId => user;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    private readonly ServiceProvider _services;
    private readonly Guid _sandbox = Guid.NewGuid();

    public SandboxRefusalAuditTests()
    {
        var database = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
        services.AddDbContext<SandboxDbContext>(o => o.UseInMemoryDatabase(database + "-sandboxes"));
        services.AddScoped<AccessEventLog>();
        services.AddSingleton<SandboxCoordinator>();
        services.AddSingleton<ISandboxCheckout>(_ => null!);
        services.AddScoped<SandboxService>();
        _services = services.BuildServiceProvider();
        using var scope = _services.CreateScope();
        var app = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (id, name) in new[] { (Nova, "factory-test Nova (AI agent)"), (Ada, "factory-test Ada (AI agent)") })
            app.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = "service" });
        app.SaveChanges();
        var db = scope.ServiceProvider.GetRequiredService<SandboxDbContext>();
        db.Sandboxes.Add(new SandboxDb
        {
            Id = _sandbox, CompanyId = Company, AgentId = Nova, AgentName = "factory-test Nova (AI agent)", TaskKey = "T-1",
            State = SandboxStates.Removed, StopReason = "Released",
        });
        db.SaveChanges();
    }

    private async Task<(int Status, List<AccessEventDb> Rows)> Call(long user, string[] permissions, Func<SandboxesController, Task<IActionResult>> call)
    {
        using var scope = _services.CreateScope();
        var services = scope.ServiceProvider;
        var controller = new SandboxesController(services.GetRequiredService<SandboxService>(), services.GetRequiredService<SandboxDbContext>(),
            services.GetRequiredService<AppDbContext>(), new Caller(user),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sandboxes:LocalDocker:Enabled"] = "true" }).Build())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(permissions.Select(p => new Claim("scope", $"sandboxes:{p}")), "test")),
                },
            },
        };
        var result = await call(controller);
        var rows = await services.GetRequiredService<AppDbContext>().AccessEvents.AsNoTracking().Where(e => e.ResourceKind == "sandbox").ToListAsync();
        return (((ObjectResult)result).StatusCode ?? 200, rows);
    }

    [Fact]
    public async Task A_command_on_another_agents_sandbox_is_on_record_with_what_was_tried()
    {
        var (status, rows) = await Call(Ada, new[] { "sandboxUse" },
            c => c.Command(_sandbox, new SandboxesController.CommandPayload("cat notes password=hunter2"), default));

        status.Should().Be(404);
        var row = rows.Should().ContainSingle().Subject;
        (row.Action, row.Allowed, row.UserId, row.ResourceId).Should().Be(("sandbox.command", false, Ada, _sandbox.ToString()));
        row.Detail.Should().Contain("refused (404)").And.Contain("Tried: cat notes").And.Contain("task T-1").And.NotContain("hunter2");
    }

    [Fact]
    public async Task A_command_on_a_released_sandbox_is_refused_on_record()
    {
        var (status, rows) = await Call(Nova, new[] { "sandboxUse" },
            c => c.Command(_sandbox, new SandboxesController.CommandPayload("ls"), default));

        status.Should().Be(409);
        rows.Should().ContainSingle(e => e.Action == "sandbox.command" && !e.Allowed && e.Detail!.Contains("not ready"));
    }

    [Fact]
    public async Task Someone_who_only_manages_cannot_run_a_command_and_that_is_on_record()
    {
        var (status, rows) = await Call(Ada, new[] { "sandboxManage" },
            c => c.Command(_sandbox, new SandboxesController.CommandPayload("ls"), default));

        status.Should().Be(403);
        rows.Should().ContainSingle(e => e.Action == "sandbox.command" && !e.Allowed);
    }

    [Fact]
    public async Task A_refused_request_is_recorded_once()
    {
        var (status, rows) = await Call(Ada, Array.Empty<string>(),
            c => c.Start(new SandboxesController.RequestPayload("web", new SandboxesController.TaskPayload("T-2", "x", null)), default));

        status.Should().Be(403);
        rows.Should().ContainSingle(e => e.Action == "sandbox.request" && !e.Allowed);
    }
}
