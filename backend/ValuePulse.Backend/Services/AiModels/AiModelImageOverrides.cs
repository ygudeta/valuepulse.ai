using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.API.Services.AiModels;

internal sealed class AiModelImageOverrides
{
    private readonly Dictionary<string, string> _byExactName;
    private readonly IReadOnlyList<NameContainsRule> _nameContainsRules;
    private readonly Dictionary<string, string> _providerDefaults;

    private AiModelImageOverrides(
        Dictionary<string, string> byExactName,
        IReadOnlyList<NameContainsRule> nameContainsRules,
        Dictionary<string, string> providerDefaults)
    {
        _byExactName = byExactName;
        _nameContainsRules = nameContainsRules;
        _providerDefaults = providerDefaults;
    }

    public static AiModelImageOverrides Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new AiModelImageOverrides(new Dictionary<string, string>(), BuildNameContainsRules(), BuildProviderDefaults());

        using var stream = File.OpenRead(path);
        var entries = JsonSerializer.Deserialize<List<ImageOverrideEntry>>(stream, SerializerOptions) ?? [];
        var byExactName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Image))
                continue;

            byExactName[entry.Name.Trim()] = entry.Image;
        }

        return new AiModelImageOverrides(byExactName, BuildNameContainsRules(), BuildProviderDefaults());
    }

    public string? Resolve(string modelName, string providerId, string? fallbackImage = null)
    {
        if (_byExactName.TryGetValue(modelName.Trim(), out var exact))
            return exact;

        foreach (var rule in _nameContainsRules)
        {
            if (modelName.Contains(rule.Contains, StringComparison.OrdinalIgnoreCase))
                return rule.Image;
        }

        if (_providerDefaults.TryGetValue(providerId, out var providerDefault))
            return providerDefault;

        return fallbackImage;
    }

    private static IReadOnlyList<NameContainsRule> BuildNameContainsRules() =>
    [
        new("GPT-4o", "/proto/images/models/gpt-4o.png"),
        new("Claude Opus", "/proto/images/models/claude-opus.png"),
        new("Claude Sonnet", "/proto/images/models/claude-sonnet.png"),
        new("Claude Haiku", "/proto/images/models/claude-haiku.png"),
        new("Gemini 2.5", "/proto/images/models/gemini-2-5.png"),
        new("Devstral", "/proto/images/models/devstral-2.png"),
        new("Llama 3.3", "/proto/images/models/llama-3-3.png"),
        new("Nemotron", "/proto/images/models/nemotron-3.png"),
        new("Grok", "/proto/images/models/grok.png"),
        new("Nova", "/proto/images/models/amazon.svg"),
        new("Phi 4", "/proto/images/models/microsoft.svg"),
        new("OpenAI:", "/proto/images/models/openai.svg"),
        new("Anthropic:", "/proto/images/models/claude-sonnet.png"),
        new("Google Vertex:", "/proto/images/models/google.svg"),
        new("Google:", "/proto/images/models/google.svg"),
        new("Mistral", "/proto/images/models/mistral.svg"),
        new("Meta:", "/proto/images/models/meta.svg"),
        new("Llama", "/proto/images/models/meta.svg"),
        new("xAI:", "/proto/images/models/grok.png"),
        new("Amazon Bedrock:", "/proto/images/models/amazon.svg"),
        new("Amazon:", "/proto/images/models/amazon.svg"),
        new("Azure:", "/proto/images/models/microsoft.svg"),
        new("Microsoft:", "/proto/images/models/microsoft.svg"),
        new("Cohere", "/proto/images/models/cohere.svg"),
        new("Perplexity", "/proto/images/models/perplexity.svg"),
        new("IBM:", "/proto/images/models/ibm.svg"),
        new("Granite", "/proto/images/models/ibm.svg"),
        new("AI21", "/proto/images/models/ai21.svg"),
        new("Jamba", "/proto/images/models/ai21.svg"),
        new("Writer", "/proto/images/models/writer.svg"),
        new("Reka", "/proto/images/models/reka.svg"),
        new("Arcee", "/proto/images/models/arcee.svg"),
        new("Nous", "/proto/images/models/nous.svg"),
        new("Cogito", "/proto/images/models/deepcogito.svg"),
        new("Olmo", "/proto/images/models/allenai.svg"),
        new("Perceptron", "/proto/images/models/perceptron.svg"),
        new("Inflection", "/proto/images/models/inflection.svg"),
        new("LiquidAI", "/proto/images/models/liquidai.svg"),
        new("MythoMax", "/proto/images/models/mythomax.svg"),
        new("Mancer", "/proto/images/models/mancer.svg"),
        new("INTELLECT", "/proto/images/models/prime-intellect.svg"),
        new("Relace", "/proto/images/models/relace.svg"),
        new("Sao10K", "/proto/images/models/sao10k.svg"),
        new("Groq:", "/proto/images/models/groq.svg"),
        new("Cerebras:", "/proto/images/models/cerebras.svg")
    ];

    private static Dictionary<string, string> BuildProviderDefaults() =>
        new(StringComparer.Ordinal)
        {
            ["wfrdzzmkiy"] = "/proto/images/models/openai.svg",
            ["bkx4e4x0gr"] = "/proto/images/models/claude-sonnet.png",
            ["vzn4eixizl"] = "/proto/images/models/amazon.svg",
            ["6yv9ofkjoi"] = "/proto/images/models/microsoft.svg",
            ["muutq96xuz"] = "/proto/images/models/microsoft.svg",
            ["mo7syy6z8w"] = "/proto/images/models/google.svg",
            ["zvxt7dckls"] = "/proto/images/models/grok.png",
            ["iv8mszjx6m"] = "/proto/images/models/groq.svg",
            ["scmhi4p9k1"] = "/proto/images/models/cerebras.svg"
        };

    private static JsonSerializerOptions SerializerOptions => new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private sealed class ImageOverrideEntry
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("image")]
        public string Image { get; set; } = "";
    }

    private sealed record NameContainsRule(string Contains, string Image);
}
