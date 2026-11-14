using System;
namespace ValuePulse.Backend.Connectors.AI;

public enum AiProviderKind
{
    OpenAiCompatible,
    OpenAi,
    Azure,
    Anthropic,
    GoogleVertex,
    AmazonBedrock,
    SapAiCore,
    Unsupported
}

public sealed record AiProviderRuntimeDescriptor(
    string ProviderId,
    AiProviderKind Kind,
    string? DefaultEndpoint,
    string ApiKeySettingKey,
    IReadOnlyList<string> ExtraSettingKeys);

public sealed record AiResolvedProviderRuntime(
    string ProviderId,
    AiProviderKind Kind,
    string? Endpoint,
    string ApiKeySettingKey,
    IReadOnlyList<string> ExtraSettingKeys);

public static class AiProviderRuntimeCatalog
{
    private static readonly IReadOnlyList<AiProviderRuntimeDescriptor> Descriptors =
    [
        Descriptor("vzn4eixizl", AiProviderKind.AmazonBedrock, null, "bearer-token", "access-key-id", "secret-access-key", "region"),
        Descriptor("bkx4e4x0gr", AiProviderKind.Anthropic, "https://api.anthropic.com/v1", "api-key"),
        Descriptor("6yv9ofkjoi", AiProviderKind.Azure, null, "api-key", "resource-name"),
        Descriptor("muutq96xuz", AiProviderKind.Azure, null, "api-key", "resource-name"),
        Descriptor("spguw8qcjt", AiProviderKind.OpenAiCompatible, "https://inference.baseten.co/v1", "api-key"),
        Descriptor(AiProviderIds.Databricks, AiProviderKind.OpenAiCompatible, null, "token", "host"),
        Descriptor(AiProviderIds.Ollama, AiProviderKind.OpenAiCompatible, "http://localhost:11434/v1", "api-key", "base-url"),
        Descriptor(AiProviderIds.LmStudio, AiProviderKind.OpenAiCompatible, "http://127.0.0.1:1234/v1", "api-key", "base-url"),
        Descriptor("scmhi4p9k1", AiProviderKind.OpenAiCompatible, "https://api.cerebras.ai/v1", "api-key"),
        Descriptor("km3ho01mzf", AiProviderKind.OpenAiCompatible, null, "api-token", "account-id", "gateway-id"),
        Descriptor("vsjg4fhfjk", AiProviderKind.OpenAiCompatible, null, "api-key", "account-id"),
        Descriptor("2bewooo7ak", AiProviderKind.OpenAiCompatible, "https://api.cortecs.ai/v1", "api-key"),
        Descriptor("10u4rfj78a", AiProviderKind.OpenAiCompatible, "https://api.deepinfra.com/v1/openai", "api-key"),
        Descriptor("bo84c01gsc", AiProviderKind.OpenAiCompatible, "https://inference.do-ai.run/v1", "access-token"),
        Descriptor("sqpiwmaczz", AiProviderKind.OpenAiCompatible, "https://api.fireworks.ai/inference/v1", "api-key"),
        Descriptor("srxkuxyd8g", AiProviderKind.OpenAiCompatible, "https://api.frogbot.ai/v1", "api-key"),
        Descriptor("seks5n3sww", AiProviderKind.OpenAiCompatible, "https://api.githubcopilot.com/v1", "token"),
        Descriptor("a3veanegh8", AiProviderKind.OpenAiCompatible, "https://api.gitlab.com/ai/v1", "token"),
        Descriptor("mo7syy6z8w", AiProviderKind.GoogleVertex, null, "credentials", "project-id", "location"),
        Descriptor("iv8mszjx6m", AiProviderKind.OpenAiCompatible, "https://api.groq.com/openai/v1", "api-key"),
        Descriptor("hzt9b41ah3", AiProviderKind.OpenAiCompatible, "https://oai.helicone.ai/v1", "api-key"),
        Descriptor("zzrurgiyon", AiProviderKind.OpenAiCompatible, "https://router.huggingface.co/v1", "token"),
        Descriptor("m8p2xdovgs", AiProviderKind.OpenAiCompatible, "https://api.io.net/v1", "api-key"),
        Descriptor("t8aebofew6", AiProviderKind.OpenAiCompatible, "https://api.llmgateway.io/v1", "api-key"),
        Descriptor("d5fh5lxivu", AiProviderKind.OpenAiCompatible, "https://api.studio.nebius.com/v1", "api-key"),
        Descriptor("hy55bug8e8", AiProviderKind.OpenAiCompatible, "https://integrate.api.nvidia.com/v1", "api-key"),
        Descriptor("f3plys452b", AiProviderKind.OpenAiCompatible, "https://oai.endpoints.kepler.ai.cloud.ovh.net/v1", "api-key"),
        Descriptor("wfrdzzmkiy", AiProviderKind.OpenAi, "https://api.openai.com/v1", "api-key"),
        Descriptor("lu7qyfmw1j", AiProviderKind.OpenAiCompatible, "https://api.opencode.ai/v1", "api-key"),
        Descriptor("mnupk04z01", AiProviderKind.OpenAiCompatible, "https://openrouter.ai/api/v1", "api-key"),
        Descriptor("0azkiid5hu", AiProviderKind.SapAiCore, null, "service-key"),
        Descriptor("qiaob4clm1", AiProviderKind.OpenAiCompatible, "https://api.openai.stackit.cloud/v1", "api-key"),
        Descriptor("g8q61sdz9r", AiProviderKind.OpenAiCompatible, "https://api.scaleway.ai/v1", "api-key"),
        Descriptor("xju8rvxinr", AiProviderKind.OpenAiCompatible, "https://api.together.xyz/v1", "api-key"),
        Descriptor("ivfxewm514", AiProviderKind.OpenAiCompatible, "https://api.venice.ai/api/v1", "api-key"),
        Descriptor("edca6cx03t", AiProviderKind.OpenAiCompatible, "https://ai-gateway.vercel.sh/v1", "api-key"),
        Descriptor("umov16kaft", AiProviderKind.OpenAiCompatible, "https://api.zenmux.ai/v1", "api-key"),
        Descriptor("zvxt7dckls", AiProviderKind.OpenAiCompatible, "https://api.x.ai/v1", "api-key")
    ];

    public static IReadOnlyList<AiProviderRuntimeDescriptor> All => Descriptors;

    public static AiResolvedProviderRuntime Resolve(
        string? providerId,
        AiProviderRuntimeOptions options,
        IReadOnlyDictionary<string, string?>? providerSettings = null)
    {
        var descriptor = Descriptors.FirstOrDefault(d => d.ProviderId == providerId);
        if (descriptor == null)
        {
            return new AiResolvedProviderRuntime(
                providerId ?? "",
                AiProviderKind.Unsupported,
                null,
                "api-key",
                Array.Empty<string>());
        }

        var endpoint = ResolveEndpoint(descriptor, options, providerSettings);
        return new AiResolvedProviderRuntime(
            descriptor.ProviderId,
            descriptor.Kind,
            endpoint,
            descriptor.ApiKeySettingKey,
            descriptor.ExtraSettingKeys);
    }

    private static string? ResolveEndpoint(
        AiProviderRuntimeDescriptor descriptor,
        AiProviderRuntimeOptions options,
        IReadOnlyDictionary<string, string?>? providerSettings)
    {
        if (options.OpenAiCompatibleEndpoints.TryGetValue(descriptor.ProviderId, out var configuredEndpoint) &&
            !string.IsNullOrWhiteSpace(configuredEndpoint))
            return configuredEndpoint.TrimEnd('/');

        // a server address set for the provider (local model servers, self-hosted gateways)
        if (TryGetSetting(providerSettings, "base-url", out var baseUrl))
            return baseUrl.TrimEnd('/');

        // Databricks model serving: OpenAI-compatible at https://<workspace>/serving-endpoints
        if (descriptor.ProviderId == AiProviderIds.Databricks && TryGetSetting(providerSettings, "host", out var host))
            return AiProviderIds.DatabricksServingUrl(host);

        if (descriptor.ProviderId == "km3ho01mzf" &&
            TryGetSetting(providerSettings, "account-id", out var accountId) &&
            TryGetSetting(providerSettings, "gateway-id", out var gatewayId))
        {
            return $"https://gateway.ai.cloudflare.com/v1/{Uri.EscapeDataString(accountId)}/{Uri.EscapeDataString(gatewayId)}/openai";
        }

        if (descriptor.ProviderId == "vsjg4fhfjk" &&
            TryGetSetting(providerSettings, "account-id", out var workersAccountId))
        {
            return $"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(workersAccountId)}/ai/v1";
        }

        return descriptor.DefaultEndpoint;
    }

    private static bool TryGetSetting(IReadOnlyDictionary<string, string?>? settings, string key, out string value)
    {
        value = "";
        if (settings == null ||
            !settings.TryGetValue(key, out var rawValue) ||
            string.IsNullOrWhiteSpace(rawValue))
            return false;

        value = rawValue;
        return true;
    }

    private static AiProviderRuntimeDescriptor Descriptor(
        string providerId,
        AiProviderKind kind,
        string? defaultEndpoint,
        string apiKeySettingKey,
        params string[] extraSettingKeys) =>
        new(providerId, kind, defaultEndpoint?.TrimEnd('/'), apiKeySettingKey, extraSettingKeys);
}

/// <summary>Providers added beyond the models.dev catalog: Databricks model serving and local model servers.</summary>
public static class AiProviderIds
{
    public const string Databricks = "dbx7srv0me";
    public const string Ollama = "olm4lcl8hs";
    public const string LmStudio = "lms2lcl9dv";

    /// <summary>Their model lists come from the provider itself (workspace endpoints, models pulled locally).</summary>
    public static bool IsLive(string? providerId) => providerId is Databricks or Ollama or LmStudio;

    /// <summary>Local servers need no key.</summary>
    public static bool IsKeyless(string? providerId) => providerId is Ollama or LmStudio;

    public static string DatabricksServingUrl(string host)
    {
        var h = host.Trim().TrimEnd('/');
        if (!h.StartsWith("http", StringComparison.OrdinalIgnoreCase)) h = "https://" + h;
        return h + "/serving-endpoints";
    }
}
