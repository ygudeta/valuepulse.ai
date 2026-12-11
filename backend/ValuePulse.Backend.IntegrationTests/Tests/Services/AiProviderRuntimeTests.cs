using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class AiProviderRuntimeTests
{
    [Fact]
    public void RuntimeCatalog_CoversEveryCatalogProvider()
    {
        var providerIds = AiProviderCatalog.CreateProviders()
            .Select(p => p.Id)
            .Order()
            .ToArray();

        var runtimeIds = AiProviderRuntimeCatalog.All
            .Select(p => p.ProviderId)
            .Order()
            .ToArray();

        runtimeIds.Should().Equal(providerIds);
    }

    [Fact]
    public void Resolve_AppliesConfiguredEndpointOverride()
    {
        var options = new AiProviderRuntimeOptions
        {
            OpenAiCompatibleEndpoints = new Dictionary<string, string>
            {
                ["iv8mszjx6m"] = "https://proxy.example.com/openai/v1"
            }
        };

        var runtime = AiProviderRuntimeCatalog.Resolve("iv8mszjx6m", options);

        runtime.Kind.Should().Be(AiProviderKind.OpenAiCompatible);
        runtime.Endpoint.Should().Be("https://proxy.example.com/openai/v1");
        runtime.ApiKeySettingKey.Should().Be("api-key");
    }

    [Fact]
    public void Resolve_BuildsCloudflareGatewayEndpointFromSettings()
    {
        var runtime = AiProviderRuntimeCatalog.Resolve(
            "km3ho01mzf",
            new AiProviderRuntimeOptions(),
            new Dictionary<string, string?>
            {
                ["account-id"] = "account",
                ["gateway-id"] = "gateway"
            });

        runtime.Kind.Should().Be(AiProviderKind.OpenAiCompatible);
        runtime.Endpoint.Should().Be("https://gateway.ai.cloudflare.com/v1/account/gateway/openai");
        runtime.ApiKeySettingKey.Should().Be("api-token");
    }
}
