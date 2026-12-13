using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;

namespace ValuePulse.Backend.API.Services;

/// <summary>
/// Timing for the SignalR hubs. A busy server, or a browser stuck on long polling, can miss the 30 s default and the
/// server closes the connection in the middle of an answer. The client timeout stays at least twice the keep-alive.
/// </summary>
public static class HubTimeouts
{
    public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    /// <summary>How long one long-poll request waits for data; kept below the client timeout so a quiet poll is answered in time.</summary>
    public static readonly TimeSpan LongPollTimeout = TimeSpan.FromSeconds(30);

    public static void Apply(HubOptions options)
    {
        options.KeepAliveInterval = KeepAliveInterval;
        options.ClientTimeoutInterval = ClientTimeoutInterval;
    }

    public static void Apply(HttpConnectionDispatcherOptions options)
    {
        options.LongPolling.PollTimeout = LongPollTimeout;
    }
}
