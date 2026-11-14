using ValuePulse.Backend.API.Services.AiModels;

namespace GroundTests;

public class ReadableModelNameTests
{
    [Theory]
    [InlineData("databricks-claude-sonnet-5-5", "Claude Sonnet 5.5")]
    [InlineData("databricks-claude-opus-4-8", "Claude Opus 4.8")]
    [InlineData("databricks-claude-opus-5", "Claude Opus 5")]
    [InlineData("databricks-llama-4-maverick", "Llama 4 Maverick")]
    [InlineData("databricks-meta-llama-3-3-70b-instruct", "Meta Llama 3.3 70b Instruct")]
    [InlineData("databricks-gpt-oss-120b", "Gpt Oss 120b")]
    [InlineData("databricks-gemma-3-12b", "Gemma 3 12b")]
    [InlineData("gpt-oss:20b", "Gpt Oss 20b")]
    public void Readable(string id, string expected) => AiProviderDirectory.Readable(id).Should().Be(expected);
}
