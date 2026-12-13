using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Ontology action events when the actor is an AI agent account: the real controller, service and audit log run behind
/// the agent recorder. Each action step keeps its names-only detail, next to the agent's own row for the request.
/// </summary>
public partial class AgentAuditTests
{
    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, false, null)]
    [InlineData(false, true, null)]
    [InlineData(true, false, "factory-test nightly")]
    public async Task An_agents_ontology_action_events_keep_their_detail_next_to_the_requests_own_row(
        bool requiresApproval, bool writeFails, string? automation)
    {
        using var r = new Resources();
        await r.SaveAsync(new ProductDB { Id = 901, CompanyId = Company, OwnerId = Agent, Kit = "asset", Name = "factory-test orders", Status = "draft" });
        var ontology = new OntologyVertex
        {
            Key = "ontology_901",
            Content = new BusinessOntology
            {
                Entities = new() { new() { Id = "order", Name = "Order" } },
                Actions = new()
                {
                    new() { Id = "hold", Name = "factory-test hold", EntityId = "order", RequiresApproval = requiresApproval, Fields = new() { new() { Column = "status" } } },
                },
            },
        };
        r.Graph.Documents["Ontology/ontology_901"] = JsonSerializer.SerializeToNode(ontology, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        var data = Stub.Of<IOntologyGraphExplorerService>(m => m.Name switch
        {
            "ActionTargetAsync" => Task.FromResult(new OntologyGraphExplorerService.ActionTarget(new ConnectionDB { Id = 3 }, "postgres", "t", "orders", new List<Models.Graph.ColumnVertex>(), "id")),
            "ReadActionRowAsync" => Task.FromResult(new Dictionary<string, object> { ["status"] = "factory-test-old-value" }),
            "ApplyActionAsync" => writeFails
                ? Task.FromException<(string, string)>(new InvalidOperationException("factory-test refused"))
                : Task.FromResult(("UPDATE orders", "direct")),
            _ => null,
        });

        var done = await r.ActAsync("OntologyActions", "Run", "POST", new() { ["id"] = "901", ["actionId"] = "hold" }, async (sp, ctx) =>
        {
            var service = new OntologyActionService(sp.GetRequiredService<ArangoGraphService>(), Given<AppDbContext>(sp), data, Given<ICurrentUserContext>(sp),
                null!, new ConfigurationBuilder().Build(), NullLogger<OntologyActionService>.Instance, Given<AccessEventLog>(sp));
            var request = new ActionRunRequest { Key = "1", Values = new() { ["status"] = "factory-test-new-value" } };
            if (automation == null)
                return await For(new OntologyActionsController(service, Given<IResourceAccessEvaluator>(sp)), ctx).Run(901, "hold", request, default);
            return new Microsoft.AspNetCore.Mvc.OkObjectResult(await service.RequestAsync(901, "hold", request, default, automation));
        });

        var expected = writeFails ? new[] { "action.failed", "action.request" } : new[] { "action.request" };
        var steps = done.Rows.Where(e => S(e, "action").StartsWith("action.")).ToList();
        steps.Select(e => S(e, "action")).Should().BeEquivalentTo(expected);
        var state = requiresApproval ? "pending" : "auto-applied";
        foreach (var step in steps)
        {
            (S(step, "kind"), S(step, "resourceId"), S(step, "result"), S(step, "actorType")).Should().Be(("product", "901", "success", "agent"));
            S(step, "detail").Should().Contain("action \"factory-test hold\"").And.Contain("id = 1").And.Contain("columns: status").And.Contain("; run ")
                .And.NotContain("factory-test-old-value").And.NotContain("factory-test-new-value");
        }
        S(steps.Single(e => S(e, "action") == "action.request"), "detail").Should().StartWith(state);
        if (automation != null) S(steps.Single(), "detail").Should().Contain($"automation \"{automation}\"");

        var own = done.Rows.Should().ContainSingle(e => S(e, "action") == "ontologyactions.Run", "the agent's request keeps its own row").Subject;
        (S(own, "kind"), S(own, "resourceId"), S(own, "result")).Should().Be(("ontologyaction", "hold", "success"));
    }

    [Theory]
    [InlineData("action.request")]
    [InlineData("action.approve")]
    [InlineData("action.reject")]
    [InlineData("action.undo")]
    [InlineData("action.failed")]
    public void Every_action_step_keeps_its_detail_for_an_agent(string action)
    {
        const string detail = "approved; action \"factory-test hold\"; id = 1; columns: status; run abc";
        AgentActionScope.SafeDetail(action, null, detail).Should().Be(detail);
    }
}
