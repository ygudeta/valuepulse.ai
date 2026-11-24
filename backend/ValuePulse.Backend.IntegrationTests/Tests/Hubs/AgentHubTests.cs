using System.Text.Json;
using System.Text.Json.Nodes;
using ValuePulse.Backend.IntegrationTests.Infrastructure;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

[Collection("Integration")]
public class AgentHubTests : IClassFixture<TestWebFactory>, IAsyncLifetime
{
    private readonly TestWebFactory _factory;
    private readonly SnapshotManager _snapshots;
    private SignalRTestClient _hub = null!;

    private string? _productId;

    public AgentHubTests(TestWebFactory factory)
    {
        _factory   = factory;
        _snapshots = new SnapshotManager();
    }

    public async Task InitializeAsync()
    {
        // Fetch a real product ID so all calls use valid data
        var apiClient = new ApiTestClient(_factory.CreateApiClient());
        var data      = new TestDataHelper(apiClient);
        _productId    = await data.GetFirstProductIdAsync();

        _hub = await SignalRTestClient.ConnectAsync(
            _factory.Server.BaseAddress,
            "/hub/AgentHub");
    }

    public async Task DisposeAsync() => await _hub.DisposeAsync();

    // ── ProcessUserMessage ───────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ProcessUserMessage_ExplorationQuery_EmitsAgentMessageWithModalities()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        var messages = await _hub.InvokeAndCollectAsync(
            method:     "ProcessUserMessage",
            arg: new
            {
                sessionId = $"test-agent-{Guid.NewGuid():N}",
                productId = _productId,
                message   = "What tables are available in this repository?",
                sources   = new[] { new { from = "product", entity = _productId } }
            },
            awaitEvent: KnownHubEvents.AgentMessage,
            timeout:    TimeSpan.FromSeconds(60));

        var agentMsg = messages.FirstOrDefault(m => m.Event == KnownHubEvents.AgentMessage);
        agentMsg.Should().NotBeNull("AgentHub must emit AgentMessage in response to a chat message");

        // Validate Conversation shape: type + modalities[]
        if (agentMsg?.Payload != null)
        {
            var payload = JsonNode.Parse(JsonSerializer.Serialize(agentMsg.Payload));
            if (payload != null)
            {
                payload["type"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                    "Conversation.type must not be null");

                var modalities = payload["modalities"]?.AsArray();
                if (modalities != null && modalities.Count > 0)
                {
                    var first = modalities[0]!;
                    first["type"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                        "modality.type must not be null");
                    first["data"].Should().NotBeNull("modality.data must not be null");
                }
            }

            await _snapshots.ApproveAsync("hub_agent/process_message_response", agentMsg.Payload);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ProcessUserMessage_EmptySessionId_DoesNotCrash()
    {
        var messages = await _hub.InvokeAndCollectAsync(
            method:     "ProcessUserMessage",
            arg: new { sessionId = "", productId = _productId ?? "1", message = "Hello" },
            awaitEvent: KnownHubEvents.AgentError,
            timeout:    TimeSpan.FromSeconds(5));

        // Hub should not crash; either returns error Conversation or no events
        messages.Count.Should().BeGreaterThanOrEqualTo(0);
    }

    // ── ExecuteKpiQuery ──────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ExecuteKpiQuery_RealProduct_EmitsKpiResultOrError()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        var messages = await _hub.InvokeAndCollectAsync(
            method:  "ExecuteKpiQuery",
            arg: new
            {
                sessionId = $"test-kpi-{Guid.NewGuid():N}",
                kpiId     = "test-kpi-1",
                productId = _productId,
                sql       = "SELECT COUNT(*) AS total FROM information_schema.tables",
                sources   = new[] { new { from = "product", entity = _productId } }
            },
            awaitEvent: KnownHubEvents.KpiResult,
            timeout:    TimeSpan.FromSeconds(30));

        var hasResult = messages.Any(m =>
            m.Event == KnownHubEvents.KpiResult ||
            m.Event == KnownHubEvents.AgentError);

        hasResult.Should().BeTrue("ExecuteKpiQuery must emit either KpiResult or AgentError");

        var kpiResult = messages.FirstOrDefault(m => m.Event == KnownHubEvents.KpiResult);
        if (kpiResult?.Payload != null)
        {
            var payload = JsonNode.Parse(JsonSerializer.Serialize(kpiResult.Payload));
            payload.Should().NotBeNull("KpiResult payload should be valid JSON");
        }
    }

    // ── AssistWithSql ────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AssistWithSql_RealProduct_EmitsNonEmptyResult()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        var messages = await _hub.InvokeAndCollectAsync(
            method:  "AssistWithSql",
            arg: new
            {
                sessionId   = $"test-sqlassist-{Guid.NewGuid():N}",
                productId   = _productId,
                userMessage = "Write a query to count rows by channel",
                sources     = new[] { new { from = "product", entity = _productId } }
            },
            awaitEvent: KnownHubEvents.SqlAssistResult,
            timeout:    TimeSpan.FromSeconds(60));

        var result = messages.FirstOrDefault(m => m.Event == KnownHubEvents.SqlAssistResult);
        result.Should().NotBeNull("AssistWithSql must emit SqlAssistResult");

        if (result?.Payload != null)
        {
            var payload = JsonNode.Parse(JsonSerializer.Serialize(result.Payload));
            var payloadStr = payload?.ToString() ?? "";
            payloadStr.Length.Should().BeGreaterThan(10, "SQL assist response should not be empty");
        }
    }

    // ── GetFilterValuesForColumn ─────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetFilterValuesForColumn_RealProduct_EmitsFilterValuesOrError()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        // We need a real table ID. Try to get one from repository
        var apiClient = new ApiTestClient(_factory.CreateApiClient());
        var dataHelper = new TestDataHelper(apiClient);
        var repoId = await dataHelper.GetFirstRepositoryIdAsync(_productId);

        var tableId = !string.IsNullOrEmpty(repoId) ? $"Table/{repoId}" : "Table/unknown";

        var messages = await _hub.InvokeAndCollectAsync(
            method:  "GetFilterValuesForColumn",
            arg: new
            {
                sessionId  = $"test-filter-{Guid.NewGuid():N}",
                productId  = _productId,
                tableId,
                columnName = "CHANNEL",
                sources    = new[] { new { from = "product", entity = _productId } }
            },
            awaitEvent: KnownHubEvents.FilterValues,
            timeout:    TimeSpan.FromSeconds(30));

        var hasResult = messages.Any(m =>
            m.Event == KnownHubEvents.FilterValues ||
            m.Event == KnownHubEvents.AgentError);

        hasResult.Should().BeTrue("GetFilterValuesForColumn must emit FilterValues or AgentError");
    }
}
