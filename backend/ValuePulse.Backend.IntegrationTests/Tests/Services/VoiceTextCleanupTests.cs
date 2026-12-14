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

    [Theory]
    [InlineData("Recently I posted: \U0001F916 After recording", "Recently I posted: After recording")]
    [InlineData("Done \u2705 and shipped \U0001F680!", "Done and shipped!")]
    [InlineData("Team \U0001F468\u200D\U0001F4BB\U0001F3FD ready \u2764\uFE0F", "Team ready")]
    [InlineData("This is **really** `important`", "This is really important")]
    [InlineData("Caf\u00e9 na\u00efve 50% \u2013 ok", "Caf\u00e9 na\u00efve 50% \u2013 ok")]
    public void Emoji_and_markup_are_not_read_aloud(string input, string expected) =>
        EmotionTags.Normalise(input, "kokoro").Text.Should().Be(expected);
}
