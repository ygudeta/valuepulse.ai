using System.Text.Json;
using ValuePulse.Backend.Connectors.AI;

namespace ValuePulse.Backend.API.Services.AiModels;

/// <summary>The model (and output-token cap) a component really runs on, and where that choice comes from.</summary>
public sealed record AiEffectiveChoice(
    string ProviderId,
    string ModelId,
    string Source,
    string SourceLabel,
    int? MaxTokens,
    string? MaxTokensSource);

/// <summary>
/// One place for the precedence the AI Models page shows and the resolver applies:
/// component override → company default → platform routing (component, then tier) → platform default.
/// Embedding components (tier 4) always use the embedding default. An override may set only max tokens
/// (empty model), in which case the model is inherited.
/// </summary>
public static class AiEffectiveModel
{
    public const string MaxTokensKey = "maxTokens";
    public const int MinMaxTokens = 256;
    public const int MaxMaxTokens = 64000;

    public static bool IsEmbedding(string componentId) => AiComponentCatalog.GetTierKey(componentId) == "tier4";

    public static AiEffectiveChoice Resolve(
        string componentId,
        AiConfiguredComponentModel? own,
        AiConfiguredComponentModel? companyDefault,
        AiModelRoutingOptions routing,
        AiDefaultProviderOptions chat,
        AiEmbeddingOptions embeddings)
    {
        var inherited = Inherited(componentId, companyDefault, routing, chat, embeddings);
        var ownMax = MaxTokensOf(own?.Settings);
        var (max, maxSource) = ownMax != null ? (ownMax, "override") : (inherited.MaxTokens, inherited.MaxTokensSource);

        if (own != null && !string.IsNullOrWhiteSpace(own.ModelId))
            return new AiEffectiveChoice(own.ProviderId, own.ModelId, "override", "Overridden here", max, maxSource);

        return inherited with { MaxTokens = max, MaxTokensSource = maxSource };
    }

    /// <summary>What the component uses without its own override.</summary>
    public static AiEffectiveChoice Inherited(
        string componentId,
        AiConfiguredComponentModel? companyDefault,
        AiModelRoutingOptions routing,
        AiDefaultProviderOptions chat,
        AiEmbeddingOptions embeddings)
    {
        if (IsEmbedding(componentId))
            return new AiEffectiveChoice(embeddings.ProviderId, embeddings.ModelId, "default", "Platform default (embeddings)", null, null);

        var companyMax = MaxTokensOf(companyDefault?.Settings);
        var companySource = companyMax != null ? "company" : null;

        if (companyDefault != null && !string.IsNullOrWhiteSpace(companyDefault.ModelId))
            return new AiEffectiveChoice(companyDefault.ProviderId, companyDefault.ModelId, "company", "Company default", companyMax, companySource);

        var provider = string.IsNullOrWhiteSpace(routing.ProviderId) ? chat.ProviderId : routing.ProviderId!;
        if (routing.Components.TryGetValue(componentId, out var byComponent) && !string.IsNullOrWhiteSpace(byComponent))
            return new AiEffectiveChoice(provider, byComponent.Trim(), "routing", "Platform routing", companyMax, companySource);

        var tier = AiComponentCatalog.GetTierKey(componentId);
        if (tier != null && routing.Tiers.TryGetValue(tier, out var byTier) && !string.IsNullOrWhiteSpace(byTier))
            return new AiEffectiveChoice(provider, byTier.Trim(), "routing", $"Platform routing · {TierLabel(tier)}", companyMax, companySource);

        return new AiEffectiveChoice(chat.ProviderId, chat.ModelId, "default", "Platform default", companyMax, companySource);
    }

    /// <summary>The max output tokens stored in a selection's settings, if a sensible one is set.</summary>
    public static int? MaxTokensOf(Dictionary<string, object>? settings)
    {
        if (settings == null || !settings.TryGetValue(MaxTokensKey, out var raw) || raw == null)
            return null;
        int? value = raw switch
        {
            int i => i,
            long l => (int)Math.Min(l, int.MaxValue),
            double d => (int)d,
            decimal m => (int)m,
            string s when int.TryParse(s, out var p) => p,
            JsonElement { ValueKind: JsonValueKind.Number } e when e.TryGetInt32(out var n) => n,
            JsonElement { ValueKind: JsonValueKind.String } e when int.TryParse(e.GetString(), out var n) => n,
            _ => null
        };
        return value is >= MinMaxTokens and <= MaxMaxTokens ? value : null;
    }

    private static string TierLabel(string tier) => tier.StartsWith("tier") ? "Tier " + tier[4..] : tier;
}
