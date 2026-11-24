using Microsoft.AspNetCore.SignalR.Client;
using System.Text.Json;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Wraps a SignalR HubConnection for tests.
/// Captures all server-to-client messages in a thread-safe queue so
/// test assertions can await specific event types.
/// </summary>
public sealed class SignalRTestClient : IAsyncDisposable
{
    private readonly HubConnection _connection;
    private readonly List<IDisposable> _registrations = new();
    private readonly List<ReceivedMessage> _received = new();
    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);

    public IReadOnlyList<ReceivedMessage> Received => _received.AsReadOnly();

    private SignalRTestClient(HubConnection connection)
    {
        _connection = connection;
    }

    /// <summary>
    /// Creates and connects a SignalR test client to <paramref name="hubPath"/>.
    /// </summary>
    public static async Task<SignalRTestClient> ConnectAsync(
        Uri serverBaseUri,
        string hubPath,
        CancellationToken ct = default)
    {
        var hubUri = new Uri(serverBaseUri, hubPath);

        var connection = new HubConnectionBuilder()
            .WithUrl(hubUri, o =>
            {
                // Skip TLS validation for test HTTP server
                o.HttpMessageHandlerFactory = _ => new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (_, _, _, _) => true
                };
            })
            .Build();

        var client = new SignalRTestClient(connection);
        client.RegisterWildcardCapture();

        await connection.StartAsync(ct);
        return client;
    }

    /// <summary>
    /// Invokes a hub method and waits for at least one matching
    /// server→client event within the timeout.
    /// </summary>
    public async Task<List<ReceivedMessage>> InvokeAndCollectAsync(
        string method,
        object? arg,
        string awaitEvent,
        int maxMessages = 50,
        TimeSpan? timeout = null)
    {
        timeout ??= TimeSpan.FromSeconds(30);
        var cts = new CancellationTokenSource(timeout.Value);

        if (arg != null) await _connection.InvokeAsync(method, arg, cts.Token);
        else await _connection.InvokeAsync(method, cts.Token);

        // Drain until we see the awaited event or timeout
        while (!cts.IsCancellationRequested)
        {
            await _signal.WaitAsync(cts.Token).ConfigureAwait(false);
            if (_received.Any(r => r.Event == awaitEvent)) break;
        }

        return _received.ToList();
    }

    /// <summary>
    /// Subscribes to known hub events the DashboardHub / AgentHub emit.
    /// Add more as needed.
    /// </summary>
    private void RegisterWildcardCapture()
    {
        foreach (var evt in KnownHubEvents.All)
        {
            var captured = evt; // closure capture
            var reg = _connection.On<object>(captured, payload =>
            {
                _received.Add(new ReceivedMessage(captured, payload));
                _signal.Release();
            });
            _registrations.Add(reg);
        }
    }

    /// <summary>Filters captured messages by event name.</summary>
    public List<ReceivedMessage> MessagesFor(string eventName) =>
        _received.Where(m => m.Event == eventName).ToList();

    /// <summary>Returns a deserialized payload for the first matching event.</summary>
    public T? FirstPayload<T>(string eventName)
    {
        var msg = _received.FirstOrDefault(m => m.Event == eventName);
        if (msg == null) return default;
        var json = JsonSerializer.Serialize(msg.Payload);
        return JsonSerializer.Deserialize<T>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var r in _registrations) r.Dispose();
        if (_connection.State != HubConnectionState.Disconnected)
            await _connection.StopAsync();
        await _connection.DisposeAsync();
    }
}

public record ReceivedMessage(string Event, object? Payload);

/// <summary>All SignalR events emitted by DashboardHub and AgentHub.</summary>
public static class KnownHubEvents
{
    // DashboardHub events
    public const string DashboardCreated        = "DashboardCreated";
    public const string WidgetUpdate            = "WidgetUpdate";
    public const string WidgetComplete          = "WidgetComplete";
    public const string WidgetError             = "WidgetError";
    public const string DashboardComplete       = "DashboardComplete";
    public const string DashboardError          = "DashboardError";
    public const string SourceDefinitions       = "SourceDefinitions";
    public const string SqlResult               = "SqlResult";
    public const string ChatResponse            = "ChatResponse";

    // AgentHub events
    public const string AgentMessage            = "AgentMessage";
    public const string AgentComplete           = "AgentComplete";
    public const string AgentError              = "AgentError";
    public const string ProgressUpdate          = "ProgressUpdate";
    public const string FilterValues            = "FilterValues";
    public const string KpiResult               = "KpiResult";
    public const string SqlAssistResult         = "SqlAssistResult";

    public static readonly string[] All =
    [
        DashboardCreated, WidgetUpdate, WidgetComplete, WidgetError,
        DashboardComplete, DashboardError, SourceDefinitions, SqlResult,
        ChatResponse, AgentMessage, AgentComplete, AgentError,
        ProgressUpdate, FilterValues, KpiResult, SqlAssistResult
    ];
}
