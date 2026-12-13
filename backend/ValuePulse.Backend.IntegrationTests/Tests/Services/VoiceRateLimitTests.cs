using ValuePulse.Backend.API.Services.Voice;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Only the requests that generate audio get the lower voice rate limit.</summary>
public class VoiceRateLimitTests
{
    [Theory]
    [InlineData("POST", "/voice/speak", true)]
    [InlineData("post", "/Voice/Speak/", true)]
    [InlineData("POST", "/access/integrations/42/voice/status-update", true)]
    [InlineData("GET", "/voice/engines", false)]
    [InlineData("PUT", "/access/integrations/42/voice", false)]
    [InlineData("POST", "/voice/speaker", false)]
    public void Generation_requests_are_recognised(string method, string path, bool expected) =>
        VoiceService.IsSpeechRequest(method, path).Should().Be(expected);
}
