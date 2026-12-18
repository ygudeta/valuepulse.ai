using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Sharing a file through MCP needs the same role permission as sharing it in WorkIQ.</summary>
public class McpFileSharePermissionTests
{
    public class FakeUser : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name switch
        {
            "get_UserId" => 7L, "get_CompanyId" => 3L, "get_RoleId" => 1L, _ => throw new NotSupportedException(m.Name),
        };
    }

    private sealed class Stored(string kind) : McpApprovalService(null!, null!, null!, null!, DispatchProxy.Create<ICurrentUserContext, FakeUser>())
    {
        public McpPendingDoc Doc { get; } = new() { Key = "p1", CompanyId = 3, OwnerId = 7, Kind = kind, ResourceId = "r1", Change = new() { ["role"] = "viewer", ["person"] = "12" } };
        public int Applied { get; private set; }
        protected override Task<McpPendingDoc?> LoadAsync(string key) => Task.FromResult<McpPendingDoc?>(Doc);
        protected override Task SaveAsync(McpPendingDoc d) => Task.CompletedTask;
        protected override Task ApplyAsync(McpPendingDoc d, CancellationToken ct) { Applied++; return Task.CompletedTask; }
        protected override Task AuditDecisionAsync(McpPendingDoc d, string action, string detail, CancellationToken ct) => Task.CompletedTask;
    }

    private static McpApprovalsController Session(McpApprovalService s, params string[] scopes)
    {
        var claims = scopes.Select(x => new Claim("scope", x)).Append(new Claim("principal_type", "user"));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")) };
        return new McpApprovalsController(s) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Fact]
    public async Task Approving_a_file_share_without_the_share_permission_is_refused_and_applies_nothing()
    {
        var s = new Stored("document_share");
        var res = await Session(s, "workiq:workiqFileCreate").Approve("p1", null, CancellationToken.None) as ObjectResult;
        res!.StatusCode.Should().Be(403);
        s.Applied.Should().Be(0);
        s.Doc.Status.Should().Be("pending");
    }

    [Fact]
    public async Task Approving_a_file_share_with_the_permission_applies_it()
    {
        var s = new Stored("document_share");
        (await Session(s, "workiq:workiqFileShare").Approve("p1", null, CancellationToken.None)).Should().BeOfType<OkObjectResult>();
        s.Applied.Should().Be(1);
    }

    [Fact]
    public async Task Rejecting_a_file_share_needs_no_share_permission()
    {
        var s = new Stored("document_share");
        (await Session(s).Reject("p1", null, CancellationToken.None)).Should().BeOfType<OkObjectResult>();
        s.Applied.Should().Be(0);
        s.Doc.Status.Should().Be("rejected");
    }

    [Fact]
    public async Task Asking_to_share_a_file_without_the_share_permission_is_refused_before_anything_is_created()
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "workiq:workiqFileCreate") }, "Bearer")) };
        var c = new OntologyMcpController(null!, null!, null!, null!, null!, null!, null!) { ControllerContext = new ControllerContext { HttpContext = http } };
        var args = JsonDocument.Parse("""{"title":"factory-test","answer":"Atlanta leads.","share_with":{"team":"everyone"}}""").RootElement.Clone();
        var method = typeof(OntologyMcpController).GetMethod("CreateDocumentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var act = () => (Task<JsonObject>)method.Invoke(c, new object[] { args, CancellationToken.None })!;
        (await act.Should().ThrowAsync<UnauthorizedAccessException>()).Which.Message.Should().Contain("sharing");
    }
}
