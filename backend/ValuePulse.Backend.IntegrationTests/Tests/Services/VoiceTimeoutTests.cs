using FluentAssertions;
using ValuePulse.Backend.API.Services.Voice;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A sidecar that never answers must give a reason (503), not an unhandled timeout.</summary>
public sealed class VoiceTimeoutTests
{
    private sealed class Hangs : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    private static VoiceClient Client() =>
        new(new HttpClient(new Hangs()) { BaseAddress = new Uri("http://localhost:8765/"), Timeout = TimeSpan.FromMilliseconds(100) });

    [Fact]
    public async Task Speak_that_times_out_is_503_with_a_reason()
    {
        var act = () => Client().SpeakAsync(new SidecarRequest("kokoro", "Hi", "bf_emma", null, 1.0, null));
        (await act.Should().ThrowAsync<VoiceException>()).Which.Status.Should().Be(503);
    }

    [Fact]
    public async Task Reference_upload_that_times_out_is_503_with_a_reason()
    {
        var act = () => Client().PutReferenceAsync("1-2", new byte[64]);
        (await act.Should().ThrowAsync<VoiceException>()).Which.Status.Should().Be(503);
    }
}
