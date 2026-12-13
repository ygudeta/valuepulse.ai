using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

/// <summary>
/// The hub timing that keeps a busy or long-polling PulseIQ session from being dropped mid-answer.
/// These read the options the way the server does (through DI), without needing the database.
/// </summary>
public class HubTimeoutsTests
{
    private static HubOptions ConfiguredHubOptions()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR(HubTimeouts.Apply);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<HubOptions>>().Value;
    }

    [Fact]
    public void HubOptions_KeepAlive15s_ClientTimeout60s()
    {
        var o = ConfiguredHubOptions();
        Assert.Equal(TimeSpan.FromSeconds(15), o.KeepAliveInterval);
        Assert.Equal(TimeSpan.FromSeconds(60), o.ClientTimeoutInterval);
    }

    [Fact]
    public void ClientTimeout_IsAtLeastTwiceKeepAlive()
    {
        var o = ConfiguredHubOptions();
        Assert.True(o.ClientTimeoutInterval >= TimeSpan.FromTicks(o.KeepAliveInterval!.Value.Ticks * 2));
    }

    [Fact]
    public void LongPollTimeout_IsExplicit_AndBelowClientTimeout()
    {
        var d = new HttpConnectionDispatcherOptions();
        HubTimeouts.Apply(d);
        Assert.Equal(TimeSpan.FromSeconds(30), d.LongPolling.PollTimeout);
        Assert.True(d.LongPolling.PollTimeout < ConfiguredHubOptions().ClientTimeoutInterval);
    }
}
