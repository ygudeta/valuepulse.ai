using FluentAssertions;
using ValuePulse.Backend.API.Services.Voice;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Tidying spoken text must not change the words themselves.</summary>
public class VoiceTextCleanupTests
{
    [Theory]
    [InlineData("the .NET team", "the .NET team")]
    [InlineData("save it as a .wav file.", "save it as a .wav file.")]
    [InlineData("All done [cough] .", "All done.")]
    [InlineData("Ready [cough] , set [cough] !", "Ready, set!")]
    public void Keeps_words_that_start_with_a_dot(string input, string expected) =>
        EmotionTags.Normalise(input, "kokoro").Text.Should().Be(expected);
}
