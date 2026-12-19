using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The agent page's Tools panel says what a call would do: every tool maps to the role permissions its handler checks
/// (no tool is "always usable" by default), a role lacking one sees the tool unavailable with the permission named, a
/// role holding them sees it usable, and a tool without a mapping fails closed.
/// </summary>
public class AgentToolAvailabilityTests
{
    private static Dictionary<string, List<string>> Role(params string[] scopes) =>
        scopes.GroupBy(s => s.Split(':')[0]).ToDictionary(g => g.Key, g => g.Select(s => s.Split(':')[1]).ToList());

    /// <summary>The tools the review found mapped to no permission, and what their handlers really check.</summary>
    public static IEnumerable<object[]> Checked() => new[]
    {
        new object[] { "list_work_items", new[] { "work:read" } },
        new object[] { "create_work_item", new[] { "work:read", "work:write" } },
        new object[] { "update_work_item", new[] { "work:read", "work:write" } },
        new object[] { "comment_work_item", new[] { "work:read", "work:write" } },
        new object[] { "create_scenario", new[] { "products:productOntologyRead", "products:productQuery" } },
        new object[] { "request_action", new[] { "products:productQuery" } },
        new object[] { "create_dashboard", new[] { "products:productQuery", "bi:biBoardCreate" } },
        new object[] { "get_tile_data", new[] { "bi:biBoardDetailsRead", "products:productQuery" } },
        new object[] { "search_glossary", new[] { "products:productGlossaryRead" } },
        new object[] { "search_kpis", new[] { "repositories:repositoryDetailsRead" } },
        new object[] { "create_document", new[] { "workiq:workiqAccess", "workiq:workiqFileCreate" } },
        new object[] { "create_deck", new[] { "workiq:workiqAccess", "workiq:workiqFileCreate" } },
        new object[] { "create_wiki_page", new[] { "workiq:workiqAccess", "workiq:workiqFileCreate" } },
        new object[] { "update_document", new[] { "workiq:workiqAccess", "workiq:workiqFileCreate" } },
        new object[] { "create_drawing", new[] { "workiq:workiqAccess", "workiq:workiqFileCreate" } },
        new object[] { "get_drawing", new[] { "workiq:workiqAccess" } },
        new object[] { "update_drawing", new[] { "workiq:workiqAccess" } },
        new object[] { "comment_drawing", new[] { "workiq:workiqAccess" } },
        new object[] { "export_drawing", new[] { "workiq:workiqAccess" } },
    };

    [Fact]
    public void No_tool_has_an_unknown_permission()
    {
        foreach (var t in OntologyMcpController.AllTools)
        {
            AgentToolCatalogue.IsMapped(t.Name).Should().BeTrue($"{t.Name} needs an entry in AgentToolCatalogue.Meta");
            AgentToolCatalogue.MetaFor(t.Name).Scopes.Should().NotBeNull(t.Name);
            AgentToolCatalogue.Unavailable(t.Name, Role()).Should().NotBe(AgentToolCatalogue.UnknownPermission, t.Name);
        }
    }

    [Theory]
    [MemberData(nameof(Checked))]
    public void The_mapping_is_what_the_handler_checks(string tool, string[] scopes) =>
        AgentToolCatalogue.MetaFor(tool).Scopes.Should().BeEquivalentTo(scopes);

    [Theory]
    [MemberData(nameof(Checked))]
    public void A_role_lacking_any_one_permission_sees_it_unavailable_naming_that_permission(string tool, string[] scopes)
    {
        foreach (var lacking in scopes)
        {
            var why = AgentToolCatalogue.Unavailable(tool, Role(scopes.Where(s => s != lacking).ToArray()));
            why.Should().Be($"the agent's role does not include {lacking.Split(':')[1]}", $"{tool} without {lacking}");
        }
        AgentToolCatalogue.Unavailable(tool, null).Should().StartWith("the agent's role does not include");
    }

    [Theory]
    [MemberData(nameof(Checked))]
    public void A_role_with_the_permissions_sees_it_usable(string tool, string[] scopes) =>
        AgentToolCatalogue.Unavailable(tool, Role(scopes)).Should().BeNull();

    [Fact]
    public void Every_tool_is_usable_with_its_permissions_and_unavailable_with_none()
    {
        foreach (var t in OntologyMcpController.AllTools)
        {
            var scopes = AgentToolCatalogue.MetaFor(t.Name).Scopes!;
            AgentToolCatalogue.Unavailable(t.Name, Role(scopes.ToArray())).Should().BeNull(t.Name);
            if (scopes.Count > 0) AgentToolCatalogue.Unavailable(t.Name, Role()).Should().NotBeNull(t.Name);
        }
    }

    [Fact]
    public void Vault_tools_need_no_role_permission_and_their_handler_checks_none()
    {
        // access to a secret is granted per secret by its owner, not by the role
        AgentToolCatalogue.MetaFor("list_secrets").Scopes.Should().BeEmpty();
        AgentToolCatalogue.MetaFor("request_secret_access").Scopes.Should().BeEmpty();
        AgentToolCatalogue.Unavailable("list_secrets", Role()).Should().BeNull();
        Source("Services", "Vault", "VaultService.cs").Should().NotContain("HasScope");
    }

    [Fact]
    public void A_tool_without_a_mapping_fails_closed()
    {
        AgentToolCatalogue.IsMapped("factory_test_new_tool").Should().BeFalse();
        AgentToolCatalogue.MetaFor("factory_test_new_tool").Scopes.Should().BeNull();
        AgentToolCatalogue.Unavailable("factory_test_new_tool", Role("products:productQuery", "workiq:workiqAccess"))
            .Should().Be(AgentToolCatalogue.UnknownPermission);
    }

    /// <summary>Which source file holds each tool's permission checks.</summary>
    private static string HandlerOf(string tool) =>
        AgentToolCatalogue.IsNew(tool) ? Source("Services", "Mcp", "AgentToolService.cs")
        : tool.EndsWith("_drawing") ? Source("Controllers", "OntologyMcpController.Drawings.cs")
        : WorkMcpTools.Names.Contains(tool) || WorkMcpTools.ReleaseNames.Contains(tool) ? Source("Services", "WorkTracker", "WorkTrackerService.cs")
        : tool is "create_document" or "create_deck" or "create_wiki_page" or "update_document" ? Source("Services", "WorkIq", "AgentContentService.cs")
        : Source("Controllers", "OntologyMcpController.cs");

    [Fact]
    public void Every_mapped_permission_is_checked_in_the_tools_handler()
    {
        foreach (var t in OntologyMcpController.AllTools)
        {
            var code = HandlerOf(t.Name);
            foreach (var scope in AgentToolCatalogue.MetaFor(t.Name).Scopes!)
            {
                var (module, permission) = (scope.Split(':')[0], scope.Split(':')[1]);
                code.Should().Contain($"\"{permission}\"", $"{t.Name} is mapped to {scope}");
                if (module != "products" && module != "bi") // product and board permissions go through the resource evaluator
                    code.Should().Contain($"\"{module}\"", $"{t.Name} is mapped to {scope}");
            }
        }
    }

    // ---- the work tracker's own check agrees with the panel ----

    [Fact]
    public async Task A_read_only_tracker_role_can_list_but_not_change_work_items_as_the_panel_says()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new UserDB { Id = 5, CompanyId = 1, Name = "factory-test reader", Email = "reader@factory-test.local", Kind = "person", Status = "active", RoleId = 1 });
        await db.SaveChangesAsync();
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var targets = new WorkLinkTargets(db, new WorkIqService(db, null!, null!, null!), new CollabChatService(db, null!, null!, null!, null!));
        var work = new WorkTrackerService(db, audit, targets);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "work:read") }, "test"));

        var actor = await work.ActorAsync(principal, 1, 5, false);

        actor.CanRead.Should().Be(AgentToolCatalogue.Unavailable("list_work_items", Role("work:read")) == null);
        actor.CanWrite.Should().Be(AgentToolCatalogue.Unavailable("create_work_item", Role("work:read")) == null);
        actor.CanWrite.Should().BeFalse();
    }

    // ---- the Tools panel end to end ----

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; set; } = 1;
        public long CompanyId { get; set; } = 1;
        public long RoleId => 9;
    }

    [Fact]
    public async Task The_panel_shows_a_lacking_role_unavailable_with_the_reason_and_a_full_role_usable()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.Add(new RoleDB { Id = 2, CompanyId = 1, Name = "Agent · Reader", Status = "active", Note = "", Scopes = Role("products:productQuery") });
        db.Roles.Add(new RoleDB { Id = 3, CompanyId = 1, Name = "Agent · Builder", Status = "active", Note = "",
            Scopes = Role("work:read", "work:write", "products:productQuery", "products:productOntologyRead") });
        db.Users.Add(new UserDB { Id = 20, CompanyId = 1, Name = "factory-test reader (AI agent)", Email = "a20@factory-test.local", Kind = "service", Status = "active", RoleId = 2 });
        db.Users.Add(new UserDB { Id = 21, CompanyId = 1, Name = "factory-test builder (AI agent)", Email = "a21@factory-test.local", Kind = "service", Status = "active", RoleId = 3 });
        await db.SaveChangesAsync();
        var controller = new AgentToolsController(db, new Me())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:rolesList") }, "test")) },
            },
        };

        async Task<Dictionary<string, JsonElement>> Panel(long id)
        {
            var ok = (await controller.ForAgent(id, default)).Should().BeOfType<OkObjectResult>().Subject;
            var json = JsonSerializer.SerializeToElement(ok.Value);
            return json.GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("Name").GetString()!);
        }

        var reader = await Panel(20);
        foreach (var tool in new[] { "create_work_item", "list_work_items", "create_scenario" })
            reader[tool].GetProperty("Usable").GetBoolean().Should().BeFalse(tool);
        reader["create_work_item"].GetProperty("Reason").GetString().Should().Be("the agent's role does not include read or write");
        reader["create_scenario"].GetProperty("Reason").GetString().Should().Be("the agent's role does not include productOntologyRead");
        reader["request_action"].GetProperty("Usable").GetBoolean().Should().BeTrue();
        reader["list_secrets"].GetProperty("Usable").GetBoolean().Should().BeTrue();

        var builder = await Panel(21);
        foreach (var tool in new[] { "create_work_item", "update_work_item", "comment_work_item", "list_work_items", "create_scenario", "request_action" })
        {
            builder[tool].GetProperty("Usable").GetBoolean().Should().BeTrue(tool);
            builder[tool].GetProperty("Reason").ValueKind.Should().Be(JsonValueKind.Null, tool);
        }
        builder["create_drawing"].GetProperty("Reason").GetString().Should().Be("the agent's role does not include workiqAccess or workiqFileCreate");
    }

    private static string Source(params string[] parts)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "backend", "ValuePulse.Backend"))) d = d.Parent;
        d.Should().NotBeNull("the tests run inside the repository");
        return File.ReadAllText(Path.Combine(new[] { d!.FullName, "backend", "ValuePulse.Backend" }.Concat(parts).ToArray()));
    }
}
