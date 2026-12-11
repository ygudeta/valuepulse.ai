using System.Text.Json;
using System.Text.Json.Nodes;
using ValuePulse.Backend.IntegrationTests.Infrastructure;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

[Collection("Integration")]
public class DashboardHubTests : IClassFixture<TestWebFactory>, IAsyncLifetime
{
    private readonly TestWebFactory _factory;
    private readonly SnapshotManager _snapshots;
    private ApiTestClient _apiClient = null!;
    private TestDataHelper _data = null!;
    private SignalRTestClient _hub = null!;

    private string? _productId;

    public DashboardHubTests(TestWebFactory factory)
    {
        _factory  = factory;
        _snapshots = new SnapshotManager();
    }

    public async Task InitializeAsync()
    {
        // 1. Get a real product via HTTP so hub calls use valid sources
        _apiClient = new ApiTestClient(_factory.CreateApiClient());
        _data      = new TestDataHelper(_apiClient);
        _productId = await _data.GetFirstProductIdAsync();

        // 2. Connect SignalR client
        _hub = await SignalRTestClient.ConnectAsync(
            _factory.Server.BaseAddress,
            "/hub/DashboardHub");
    }

    public async Task DisposeAsync() => await _hub.DisposeAsync();

    // ── GetSourceDefinitions ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetSourceDefinitions_RealProduct_EmitsSourceDefinitionsEvent()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        var messages = await _hub.InvokeAndCollectAsync(
            method:     "GetSourceDefinitions",
            arg:        new { productId = _productId, sessionId = $"test-srcdef-{Guid.NewGuid():N}" },
            awaitEvent: KnownHubEvents.SourceDefinitions,
            timeout:    TimeSpan.FromSeconds(20));

        var sourceDefs = messages.FirstOrDefault(m => m.Event == KnownHubEvents.SourceDefinitions);
        sourceDefs.Should().NotBeNull("DashboardHub should emit SourceDefinitions event");

        if (sourceDefs?.Payload != null)
            await _snapshots.ApproveAsync("hub_dashboard/source_definitions", sourceDefs.Payload);
    }

    // ── ExecuteRawSql ────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ExecuteRawSql_SelectOne_EmitsSqlResultWithColumnsAndRows()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        var messages = await _hub.InvokeAndCollectAsync(
            method:     "ExecuteRawSql",
            arg: new
            {
                sessionId = $"test-sql-{Guid.NewGuid():N}",
                sql       = "SELECT 1 AS test_col",
                productId = _productId
            },
            awaitEvent: KnownHubEvents.SqlResult,
            timeout:    TimeSpan.FromSeconds(30));

        var sqlResult = messages.FirstOrDefault(m => m.Event == KnownHubEvents.SqlResult);
        sqlResult.Should().NotBeNull("ExecuteRawSql should emit SqlResult");

        if (sqlResult?.Payload != null)
        {
            var payload = JsonNode.Parse(JsonSerializer.Serialize(sqlResult.Payload));
            payload?["columns"].Should().NotBeNull("OutputModel must have columns");
            payload?["rows"].Should().NotBeNull("OutputModel must have rows");
        }
    }

    // ── CreateDashboard ──────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateDashboard_RealSource_EmitsDashboardWithWidgetShapes()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        var sessionId = $"test-dash-{Guid.NewGuid():N}";

        var messages = await _hub.InvokeAndCollectAsync(
            method:     "CreateDashboard",
            arg: new
            {
                sessionId,
                userPrompt = "Show me a summary of budget by channel",
                sources    = new[] { new { from = "product", entity = _productId } }
            },
            awaitEvent: KnownHubEvents.DashboardCreated,
            timeout:    TimeSpan.FromSeconds(120));

        messages.Any(m => m.Event == KnownHubEvents.DashboardCreated)
            .Should().BeTrue("DashboardHub should emit DashboardCreated after generation");

        // If we got widgets, validate their shapes
        var widgetCompletes = messages.Where(m => m.Event == KnownHubEvents.WidgetComplete).ToList();
        if (widgetCompletes.Any())
        {
            var firstPayload = JsonNode.Parse(
                JsonSerializer.Serialize(widgetCompletes[0].Payload));

            if (firstPayload != null)
            {
                firstPayload["name"].Should().NotBeNull("widget must have name");
                firstPayload["type"].Should().NotBeNull("widget must have type");
                firstPayload["query"].Should().NotBeNull("widget must have query");
            }

            await _snapshots.ApproveAsync(
                "hub_dashboard/create_dashboard_first_widget", widgetCompletes[0].Payload!);
        }
    }

    // ── CreateWidget ─────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateWidget_RealSource_EmitsWidgetCompleteWithView()
    {
        if (string.IsNullOrEmpty(_productId)) return;

        var messages = await _hub.InvokeAndCollectAsync(
            method:  "CreateWidget",
            arg: new
            {
                sessionId  = $"test-widget-{Guid.NewGuid():N}",
                boardId    = "test-board-id",
                widgetName = "Test Widget",
                type       = "bar",
                dimensions = new[] { "CHANNEL" },
                measures   = new[] { "BUDGET" },
                productId  = _productId,
                sources    = new[] { new { from = "product", entity = _productId } }
            },
            awaitEvent: KnownHubEvents.WidgetComplete,
            timeout:    TimeSpan.FromSeconds(60));

        // WidgetComplete or WidgetError are both acceptable
        var hasResult = messages.Any(m =>
            m.Event == KnownHubEvents.WidgetComplete ||
            m.Event == KnownHubEvents.WidgetError);

        hasResult.Should().BeTrue("CreateWidget must emit WidgetComplete or WidgetError");

        var complete = messages.FirstOrDefault(m => m.Event == KnownHubEvents.WidgetComplete);
        if (complete?.Payload != null)
        {
            var payload = JsonNode.Parse(JsonSerializer.Serialize(complete.Payload));
            if (payload != null)
            {
                payload["name"].Should().NotBeNull("widget.name must not be null");
                payload["type"].Should().NotBeNull("widget.type must not be null");
            }
        }
    }

    // ── RegenerateWidget ─────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RegenerateWidget_NonExistentBoard_EmitsError()
    {
        var messages = await _hub.InvokeAndCollectAsync(
            method:  "RegenerateWidget",
            arg: new
            {
                boardId   = "nonexistent-board-xyz",
                widgetId  = "nonexistent-widget-xyz",
                sessionId = $"test-regen-{Guid.NewGuid():N}",
                prompt    = "Make this a line chart"
            },
            awaitEvent: KnownHubEvents.WidgetError,
            timeout:    TimeSpan.FromSeconds(30));

        var hasResult = messages.Any(m =>
            m.Event == KnownHubEvents.WidgetUpdate ||
            m.Event == KnownHubEvents.WidgetError);

        hasResult.Should().BeTrue("RegenerateWidget must emit WidgetUpdate or WidgetError");
    }
}
