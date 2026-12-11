using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class AiModelSelectionResolverTests
{
    [Fact]
    public async Task ResolveChatAsync_UsesFallbackWhenComponentHasNoSelection()
    {
        await using var db = CreateDbContext();
        var resolver = CreateResolver(db);

        var resolved = await resolver.ResolveChatAsync(new AiModelRequestContext
        {
            CompanyId = 1,
            ComponentId = "summary-tool"
        });

        resolved.ProviderId.Should().Be("wfrdzzmkiy");
        resolved.ProviderKind.Should().Be(AiProviderKind.OpenAi);
        resolved.ModelId.Should().Be("gpt-4.1-mini");
        resolved.DeploymentName.Should().Be("gpt-4.1-mini");
        resolved.Endpoint.Should().Be("https://fallback.example.com/");
        resolved.ApiKey.Should().Be("fallback-key");
    }

    [Fact]
    public async Task ResolveChatAsync_UsesComponentSelectionAndProviderSettingsWhenPresent()
    {
        await using var db = CreateDbContext();
        db.AiComponentModelSelections.Add(new AiComponentModelSelectionDb
        {
            CompanyId = 1,
            ComponentId = "dashboard-sql-generation-tool",
            ProviderId = "bkx4e4x0gr",
            ModelId = "claude-opus-4-7"
        });
        db.AiProviderConfigurations.Add(new AiProviderConfigurationDb
        {
            CompanyId = 1,
            ProviderId = "bkx4e4x0gr",
            Settings = new Dictionary<string, string?> { ["api-key"] = "anthropic-key" }
        });
        await db.SaveChangesAsync();

        var resolver = CreateResolver(db);

        var resolved = await resolver.ResolveChatAsync(new AiModelRequestContext
        {
            CompanyId = 1,
            ComponentId = "dashboard-sql-generation-tool"
        });

        resolved.ProviderId.Should().Be("bkx4e4x0gr");
        resolved.ProviderKind.Should().Be(AiProviderKind.Anthropic);
        resolved.ModelId.Should().Be("claude-opus-4-7");
        resolved.DeploymentName.Should().Be("claude-opus-4-7");
        resolved.Endpoint.Should().Be("https://api.anthropic.com/v1");
        resolved.ApiKey.Should().Be("anthropic-key");
    }

    [Fact]
    public async Task ResolveChatAsync_UsesOpenAiCompatibleEndpointAndConfiguredApiKey()
    {
        await using var db = CreateDbContext();
        db.AiComponentModelSelections.Add(new AiComponentModelSelectionDb
        {
            CompanyId = 1,
            ComponentId = "summary-tool",
            ProviderId = "iv8mszjx6m",
            ModelId = "llama-3.3"
        });
        db.AiProviderConfigurations.Add(new AiProviderConfigurationDb
        {
            CompanyId = 1,
            ProviderId = "iv8mszjx6m",
            Settings = new Dictionary<string, string?> { ["api-key"] = "groq-key" }
        });
        await db.SaveChangesAsync();

        var resolver = CreateResolver(db);

        var resolved = await resolver.ResolveChatAsync(new AiModelRequestContext
        {
            CompanyId = 1,
            ComponentId = "summary-tool"
        });

        resolved.ProviderKind.Should().Be(AiProviderKind.OpenAiCompatible);
        resolved.Endpoint.Should().Be("https://api.groq.com/openai/v1");
        resolved.ApiKey.Should().Be("groq-key");
    }

    [Fact]
    public async Task ResolveEmbeddingAsync_UsesComponentSelectionAndProviderSettingsWhenPresent()
    {
        await using var db = CreateDbContext();
        db.AiComponentModelSelections.Add(new AiComponentModelSelectionDb
        {
            CompanyId = 1,
            ComponentId = "internal-search-service",
            ProviderId = "zzrurgiyon",
            ModelId = "sentence-transformers/all-MiniLM-L6-v2"
        });
        db.AiProviderConfigurations.Add(new AiProviderConfigurationDb
        {
            CompanyId = 1,
            ProviderId = "zzrurgiyon",
            Settings = new Dictionary<string, string?> { ["token"] = "hf-token" }
        });
        await db.SaveChangesAsync();

        var resolver = CreateResolver(db);

        var resolved = await resolver.ResolveEmbeddingAsync(new AiModelRequestContext
        {
            CompanyId = 1,
            ComponentId = "internal-search-service"
        });

        resolved.ProviderId.Should().Be("zzrurgiyon");
        resolved.ProviderKind.Should().Be(AiProviderKind.OpenAiCompatible);
        resolved.ModelId.Should().Be("sentence-transformers/all-MiniLM-L6-v2");
        resolved.Endpoint.Should().Be("https://router.huggingface.co/v1");
        resolved.ApiKey.Should().Be("hf-token");
    }

    [Fact]
    public async Task ResolveChatAsync_ResolvesCatalogModelIdToApiModelId()
    {
        await using var db = CreateDbContext();
        db.AiComponentModelSelections.Add(new AiComponentModelSelectionDb
        {
            CompanyId = 1,
            ComponentId = "summary-tool",
            ProviderId = "wfrdzzmkiy",
            ModelId = "ad2658dac4"
        });
        await db.SaveChangesAsync();

        var resolver = CreateResolver(db);
        var resolved = await resolver.ResolveChatAsync(new AiModelRequestContext
        {
            CompanyId = 1,
            ComponentId = "summary-tool"
        });

        resolved.ProviderId.Should().Be("wfrdzzmkiy");
        resolved.ModelId.Should().Be("gpt-5.5-pro");
        resolved.DeploymentName.Should().Be("gpt-5.5-pro");
    }

    private static AiLocalModelCatalog CreateLocalCatalog() =>
        new(
            Path.Combine(AppContext.BaseDirectory, "Data", "ai-models-us-catalog.json"),
            Path.Combine(AppContext.BaseDirectory, "Data", "ai-models-image-overrides.json"));

    private static AiModelSelectionResolver CreateResolver(AppDbContext db) =>
        new(
            CreateScopeFactory(db),
            new MemoryCache(new MemoryCacheOptions()),
            CreateLocalCatalog(),
            Options.Create(new AiDefaultProviderOptions
            {
                ProviderId = "wfrdzzmkiy",
                ModelId = "gpt-4.1-mini",
                DeploymentName = "gpt-4.1-mini",
                Endpoint = "https://fallback.example.com/",
                ApiKey = "fallback-key"
            }),
            Options.Create(new AiEmbeddingOptions
            {
                ProviderId = "wfrdzzmkiy",
                ModelId = "text-embedding-3-small",
                DeploymentName = "text-embedding-3-small",
                Endpoint = "https://fallback.example.com/",
                ApiKey = "fallback-key"
            }),
            Options.Create(new AiProviderRuntimeOptions()),
            Options.Create(new AiModelRoutingOptions()));

    // The resolver opens its own scope per lookup; hand every scope the test's in-memory context.
    private static IServiceScopeFactory CreateScopeFactory(AppDbContext db) =>
        new ServiceCollection()
            .AddSingleton(db)
            .BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }
}
