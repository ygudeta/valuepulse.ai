using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Models.API.AIModels;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class AiModelCatalogServiceTests
{
    [Fact]
    public void ProviderCatalog_IncludesOpenAIWithRequiredApiKeySetting()
    {
        var providers = AiProviderCatalog.CreateProviders();

        var openAi = providers.Single(p => p.Id == "wfrdzzmkiy");

        openAi.Name.Should().Be("OpenAI");
        openAi.Settings.Should().ContainSingle(s =>
            s.Key == "api-key" &&
            s.Label == "API Key" &&
            s.Required == true);
    }

    [Fact]
    public void ModelsDevMapper_MapsCostAndLimitToUiModel()
    {
        using var doc = JsonDocument.Parse("""
        {
          "id": "gpt-4o",
          "name": "GPT-4o",
          "description": "Fast multimodal model.",
          "cost": {
            "input": 2.5,
            "output": 10.0,
            "reasoning": 3.0,
            "cache_read": 1.25
          },
          "limit": {
            "context": 128000,
            "input": 64000,
            "output": 16384
          }
        }
        """);

        var model = ModelsDevModelMapper.Map(doc.RootElement, "/proto/images/models/openai.svg");

        model.Id.Should().Be("gpt-4o");
        model.Name.Should().Be("GPT-4o");
        model.Costs.Input.Should().Be(2.5m);
        model.Costs.Output.Should().Be(10.0m);
        model.Costs.Reason.Should().Be(3.0m);
        model.Costs.Cache.Should().Be(1.25m);
        model.Limits.Context.Should().Be(128000);
        model.Limits.Input.Should().Be(64000);
        model.Limits.Output.Should().Be(16384);
        model.Image.Should().Be("/proto/images/models/openai.svg");
    }

    [Fact]
    public void ComponentCatalog_IncludesSystemWideEntryWithNullModelWhenUnconfigured()
    {
        var entry = AiComponentCatalog.CreateSystemWideComponent(selection: null);

        entry.Id.Should().Be(AiComponentCatalog.SystemWideComponentId);
        entry.Name.Should().Be("System wide model for all");
        entry.IsFallback.Should().BeTrue();
        entry.Provider.Should().BeNull();
        entry.Model.Should().BeNull();
        entry.Tier.Info.Should().Be("Tool, Agent, Helper, Service");
    }

    [Fact]
    public void ComponentCatalog_ReturnsSavedModelOrFallback()
    {
        var fallback = AiComponentCatalog.CreateFallbackModel();
        var selections = new Dictionary<string, AiConfiguredComponentModel>
        {
            ["dashboard-sql-generation-tool"] = new()
            {
                ProviderId = "bkx4e4x0gr",
                ModelId = "f35eee913a"
            }
        };

        var components = AiComponentCatalog.CreateComponents(selections, fallback);

        var dashboardSql = components.Single(c => c.Id == "dashboard-sql-generation-tool");
        var summary = components.Single(c => c.Id == "summary-tool");

        dashboardSql.Provider?.Id.Should().Be("bkx4e4x0gr");
        dashboardSql.Model?.Id.Should().Be("f35eee913a");
        summary.Provider?.Id.Should().Be(fallback.Provider.Id);
        summary.Model?.Id.Should().Be(fallback.Model.Id);
    }

    [Fact]
    public void MaskSettings_RedactsSecretValuesButKeepsNonSecrets()
    {
        var masked = AiModelCatalogService.MaskSettings(new Dictionary<string, string?>
        {
            ["api-key"] = "sk-super-secret",
            ["resource-name"] = "my-azure-resource",
            ["api-key-empty"] = ""
        });

        masked["api-key"].Should().Be("********");
        masked["resource-name"].Should().Be("my-azure-resource");
        masked["api-key-empty"].Should().Be("", "empty secrets stay empty rather than showing a mask");
    }

    [Fact]
    public async Task ComponentSelections_SupportCreateUpdateAndDeleteRoutes()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        var components = await service.GetComponentsAsync(1);
        components[0].Id.Should().Be(AiComponentCatalog.SystemWideComponentId);
        components[0].IsFallback.Should().BeTrue();
        components[0].Name.Should().Be("Company default");
        components[0].Provider.Should().NotBeNull();
        components[0].Model.Should().NotBeNull();
        components[0].Provider!.Id.Should().Be("wfrdzzmkiy");
        components[0].Model!.Id.Should().Be("8144e2f9c7");
        components[0].Model!.Name.Should().Be("OpenAI: GPT-4.1 mini");
        CreateLocalCatalog().ResolveApiModelId("wfrdzzmkiy", components[0].Model!.Id).Should().Be("gpt-4.1-mini");

        await service.CreateComponentSelectionAsync(
            companyId: 1,
            componentId: "dashboard-sql-generation-tool",
            new AiComponentModelSelectionPayload
            {
                ModelId = "f35eee913a"
            });

        var afterCreate = await service.GetComponentsAsync(1);
        var savedComponent = afterCreate.Single(c => c.Id == "dashboard-sql-generation-tool");
        savedComponent.IsFallback.Should().BeFalse();
        savedComponent.Provider?.Id.Should().Be("bkx4e4x0gr");
        savedComponent.Model?.Id.Should().Be("f35eee913a");

        await service.UpdateComponentSelectionAsync(
            companyId: 1,
            componentId: "dashboard-sql-generation-tool",
            new AiComponentModelSelectionPayload
            {
                ModelId = "ad2658dac4"
            });

        var afterUpdate = await service.GetComponentsAsync(1);
        afterUpdate.Single(c => c.Id == "dashboard-sql-generation-tool").Provider?.Id.Should().Be("wfrdzzmkiy");

        await service.DeleteComponentSelectionAsync(companyId: 1, componentId: "dashboard-sql-generation-tool");

        var afterDelete = await service.GetComponentsAsync(1);
        var clearedComponent = afterDelete.Single(c => c.Id == "dashboard-sql-generation-tool");
        clearedComponent.Provider?.Id.Should().Be("wfrdzzmkiy");
        clearedComponent.Model?.Id.Should().Be("8144e2f9c7");
        clearedComponent.IsFallback.Should().BeFalse();
        (await db.AiComponentModelSelections.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveComponentSelection_SavesOverrideThenClearsBackToFallback()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        var saved = await service.SaveComponentSelectionAsync(
            companyId: 1,
            componentId: "dashboard-sql-generation-tool",
            new AiComponentModelSelectionPayload
            {
                ProviderId = "bkx4e4x0gr",
                ModelId = "claude-opus-4-7"
            });

        saved.Should().NotBeNull();
        (await db.AiComponentModelSelections.CountAsync()).Should().Be(1);

        var afterSave = await service.GetComponentsAsync(1);
        var savedComponent = afterSave.Single(c => c.Id == "dashboard-sql-generation-tool");
        savedComponent.IsFallback.Should().BeFalse();
        savedComponent.Provider?.Id.Should().Be("bkx4e4x0gr");
        savedComponent.Model?.Id.Should().Be("f35eee913a");
        savedComponent.Model?.Name.Should().Be("Anthropic: Claude Opus 4.7");

        var cleared = await service.SaveComponentSelectionAsync(
            companyId: 1,
            componentId: "dashboard-sql-generation-tool",
            new AiComponentModelSelectionPayload());

        cleared.Should().BeNull("an empty payload clears the override");
        (await db.AiComponentModelSelections.CountAsync()).Should().Be(0);

        var fallback = AiComponentCatalog.CreateFallbackModel();
        var afterClear = await service.GetComponentsAsync(1);
        var clearedComponent = afterClear.Single(c => c.Id == "dashboard-sql-generation-tool");
        clearedComponent.IsFallback.Should().BeFalse();
        clearedComponent.Provider?.Id.Should().Be(fallback.Provider.Id);
        clearedComponent.Model?.Id.Should().Be("8144e2f9c7");
        clearedComponent.Model?.Name.Should().Be("OpenAI: GPT-4.1 mini");
    }

    [Fact]
    public async Task GetProvidersAsync_ReturnsOnlySupportedProviders()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        var providers = await service.GetProvidersAsync(1);
        providers.Should().HaveCount(14);
        providers.Select(p => p.Id).Should().BeEquivalentTo(AiLocalModelCatalog.SupportedProviderIdsList);
        providers.Should().NotContain(p => p.Id == "mnupk04z01");
    }

    [Fact]
    public async Task GetAllModelsAsync_ReturnsFullUsCatalogWithApproximatedImages()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        var models = await service.GetAllModelsAsync();
        models.Should().HaveCount(525);
        models.Should().OnlyHaveUniqueItems(m => m.Id);

        var gpt4o = models.Single(m => m.Id == "f7d36437cc");
        gpt4o.Name.Should().Be("OpenAI: GPT-4o");
        gpt4o.Image.Should().Be("/proto/images/models/gpt-4o.png");

        var claudeOpus = models.Single(m => m.Id == "f35eee913a");
        claudeOpus.Image.Should().Be("/proto/images/models/claude-opus.png");
    }

    [Fact]
    public async Task CreateComponentSelectionAsync_AcceptsModelIdOnly()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        await service.CreateComponentSelectionAsync(
            companyId: 1,
            componentId: "summary-tool",
            new AiComponentModelSelectionPayload { ModelId = "ad2658dac4" });

        var selection = await db.AiComponentModelSelections.SingleAsync();
        selection.ProviderId.Should().Be("wfrdzzmkiy");
        selection.ModelId.Should().Be("ad2658dac4");
    }

    [Fact]
    public async Task UsageReporting_GroupsByModelAndSummarizesAcrossCompany()
    {
        await using var db = CreateDbContext();
        db.AiUsageRecords.AddRange(
            UsageRow(companyId: 1, model: "gpt-4.1-mini", input: 100, output: 50, cost: 0.10m),
            UsageRow(companyId: 1, model: "gpt-4.1-mini", input: 200, output: 80, cost: 0.20m),
            UsageRow(companyId: 1, model: "claude-opus-4-7", input: 300, output: 120, cost: 0.90m),
            UsageRow(companyId: 2, model: "gpt-4.1-mini", input: 999, output: 999, cost: 9.99m));
        await db.SaveChangesAsync();

        var service = CreateCatalogService(db);

        var groups = await service.GetUsageGroupsAsync(companyId: 1, groupBy: "model");
        groups.Should().HaveCount(2, "only company 1 rows, grouped by model");

        var gpt = groups.Single(g => g.Key == "gpt-4.1-mini");
        gpt.TotalRequests.Should().Be(2);
        gpt.InputTokens.Should().Be(300);
        gpt.OutputTokens.Should().Be(130);
        gpt.EstimatedTotalCost.Should().Be(0.30m);

        var summary = await service.GetUsageSummaryAsync(companyId: 1);
        summary.TotalRequests.Should().Be(3);
        summary.TotalTokens.Should().Be(150 + 280 + 420);
        summary.EstimatedTotalCost.Should().Be(1.20m);
    }

    private static AiUsageRecordDb UsageRow(long companyId, string model, int input, int output, decimal cost) =>
        new()
        {
            CompanyId = companyId,
            ProviderId = "provider",
            ModelId = model,
            InputTokens = input,
            OutputTokens = output,
            TotalTokens = input + output,
            EstimatedTotalCost = cost,
            Succeeded = true
        };

    [Fact]
    public async Task GetModelsAsync_ReturnsLocalUsCatalogForOpenAi()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        var models = await service.GetModelsAsync("wfrdzzmkiy");
        models.Should().NotBeEmpty();

        var gpt55Pro = models.Single(m => m.Id == "ad2658dac4");
        gpt55Pro.Name.Should().Be("OpenAI: GPT-5.5 Pro");
        gpt55Pro.Costs.Input.Should().Be(30m);
        gpt55Pro.Costs.Output.Should().Be(180m);
        gpt55Pro.Limits.Context.Should().Be(1050000);
        gpt55Pro.Limits.Output.Should().Be(128000);
        gpt55Pro.Image.Should().Be("/proto/images/models/openai.svg");
    }

    [Fact]
    public async Task GetModelsAsync_ReturnsLocalCatalogForBedrockAndAzure()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        (await service.GetModelsAsync("vzn4eixizl")).Should().NotBeEmpty();
        (await service.GetModelsAsync("6yv9ofkjoi")).Should().NotBeEmpty();
        (await service.GetModelsAsync("muutq96xuz")).Should().NotBeEmpty();
    }

    [Fact]
    public async Task GetModelsAsync_ReturnsEmptyForUnsupportedProvider()
    {
        await using var db = CreateDbContext();
        var service = CreateCatalogService(db);

        var models = await service.GetModelsAsync("mnupk04z01");
        models.Should().BeEmpty();
    }

    [Fact]
    public void LocalCatalog_ResolvesCatalogIdAndApiModelId()
    {
        var catalog = CreateLocalCatalog();

        catalog.TryResolveSelection("eb6523eabc", out var providerId, out var apiModelId).Should().BeTrue();
        providerId.Should().Be("wfrdzzmkiy");
        apiModelId.Should().Be("gpt-5.5");

        catalog.ResolveApiModelId("wfrdzzmkiy", "eb6523eabc").Should().Be("gpt-5.5");
        catalog.ResolveApiModelId("wfrdzzmkiy", "gpt-5.5").Should().Be("gpt-5.5");
    }

    [Fact]
    public void LocalCatalog_ThrowsOnDuplicateIds()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"ai-us-catalog-{Guid.NewGuid()}.json");
        File.WriteAllText(tempPath, """
            {
              "providers": {
                "wfrdzzmkiy": [
                  { "id": "dup123", "modelId": "gpt-4o", "name": "One" },
                  { "id": "dup123", "modelId": "gpt-4.1", "name": "Two" }
                ]
              }
            }
            """);

        try
        {
            var act = () => new AiLocalModelCatalog(tempPath, imageOverridesPath: null);
            act.Should().Throw<InvalidOperationException>().WithMessage("*Duplicate*");
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    private static string GetUsCatalogPath() =>
        Path.Combine(AppContext.BaseDirectory, "Data", "ai-models-us-catalog.json");

    private static string GetImageOverridesPath() =>
        Path.Combine(AppContext.BaseDirectory, "Data", "ai-models-image-overrides.json");

    private static AiLocalModelCatalog CreateLocalCatalog() =>
        new(GetUsCatalogPath(), GetImageOverridesPath());

    private static AiModelCatalogService CreateCatalogService(AppDbContext db) =>
        new(
            db,
            CreateLocalCatalog(),
            NullLogger<AiModelCatalogService>.Instance,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiModelRoutingOptions()),
            // same platform defaults the resolver tests use
            Options.Create(new AiDefaultProviderOptions { ProviderId = "wfrdzzmkiy", ModelId = "gpt-4.1-mini", DeploymentName = "gpt-4.1-mini" }),
            Options.Create(new AiEmbeddingOptions { ProviderId = "wfrdzzmkiy", ModelId = "text-embedding-3-small", DeploymentName = "text-embedding-3-small" }),
            new AiProviderDirectory(
                db,
                CreateLocalCatalog(),
                Options.Create(new AiProviderRuntimeOptions()),
                NullLogger<AiProviderDirectory>.Instance));

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }
}
