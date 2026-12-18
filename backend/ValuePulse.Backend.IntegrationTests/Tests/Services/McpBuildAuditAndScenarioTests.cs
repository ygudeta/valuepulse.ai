using System.Text.Json;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class McpBuildAuditAndScenarioTests
{
    [Theory]
    [InlineData("mcp.create_dashboard.created", "bi_board", "Created a board")]
    [InlineData("mcp.create_dashboard.pending", "bi_board", "Asked to share a board")]
    [InlineData("mcp.create_dashboard.approved", "bi_board", "Approved sharing a board")]
    [InlineData("mcp.create_document.rejected", "workiq_file", "Rejected sharing a file")]
    [InlineData("mcp.create_scenario.created", "decisioniq_scenario", "Created a scenario")]
    public void The_audit_log_says_what_each_build_step_did(string action, string kind, string sentence) =>
        Assert.Equal(sentence, AuditSentence.Of(action, kind, null, "1"));

    [Fact]
    public void A_new_scenario_starts_from_the_bindings_suggested_for_its_template()
    {
        var suggested = new List<DatasetBinding> { new() { Dataset = "Flights" } };
        var workspace = new DecisionIqWorkspaceDto
        {
            Templates =
            {
                new() { Spec = JsonDocument.Parse("""{"id":"other"}""").RootElement, Suggested = new() },
                new() { Spec = JsonDocument.Parse("""{"id":"recovery"}""").RootElement, Suggested = suggested },
            },
        };

        Assert.Same(suggested, McpBuildInputs.SuggestedBindings(workspace, "recovery"));
        Assert.Null(McpBuildInputs.SuggestedBindings(workspace, "unknown"));
    }
}
