using ValuePulse.Backend.Models.API.AIModels;

namespace ValuePulse.Backend.API.Services.AiModels;

public sealed class AiConfiguredComponentModel
{
    public string ProviderId { get; set; } = "";
    public string ModelId { get; set; } = "";
    public Dictionary<string, object>? Settings { get; set; }
}

public sealed class AiFallbackModel
{
    public AiProviderDto Provider { get; set; } = new();
    public AiModelDto Model { get; set; } = new();
}

public static class AiComponentCatalog
{
    public const string SystemWideComponentId = "system-wide";

    public static bool IsKnownComponentId(string componentId) =>
        string.Equals(componentId, SystemWideComponentId, StringComparison.Ordinal) ||
        Definitions().Any(d => string.Equals(d.Id, componentId, StringComparison.Ordinal));

    public static AiComponentDto CreateSystemWideComponent(AiConfiguredComponentModel? selection)
    {
        AiProviderDto? provider = null;
        AiModelDto? model = null;

        if (selection != null)
        {
            provider = AiProviderCatalog.GetProvider(selection.ProviderId)
                ?? new AiProviderDto { Id = selection.ProviderId, Name = selection.ProviderId };

            model = new AiModelDto
            {
                Id = selection.ModelId,
                Name = selection.ModelId,
                Costs = new AiModelCostsDto(),
                Limits = new AiModelLimitsDto(),
                Image = provider.Image
            };
        }

        return new AiComponentDto
        {
            Id = SystemWideComponentId,
            Name = "System wide model for all",
            Type = "All",
            Section = new AiComponentSectionDto { Key = "system", Label = "System" },
            Tier = new AiComponentTierDto
            {
                Key = "all-tiers",
                Label = "All Tiers",
                Info = "Tool, Agent, Helper, Service",
                Description = "Applies across all component tiers and types when configured."
            },
            Description = "Optional company-wide default model for all AI components. UI configuration only for now.",
            IsFallback = true,
            Provider = provider,
            Model = model,
            Settings = selection?.Settings
        };
    }

    public static AiFallbackModel CreateFallbackModel()
    {
        return new AiFallbackModel
        {
            Provider = AiProviderCatalog.GetProvider("wfrdzzmkiy") ?? new AiProviderDto
            {
                Id = "wfrdzzmkiy",
                Name = "OpenAI"
            },
            Model = new AiModelDto
            {
                Id = "8144e2f9c7",
                Name = "OpenAI: GPT-4.1 Mini",
                Costs = new AiModelCostsDto(),
                Limits = new AiModelLimitsDto(),
                Image = "/proto/images/models/openai.svg",
                Description = "Current default ValuePulse Azure OpenAI fallback model."
            }
        };
    }

    public static IReadOnlyList<AiComponentDto> CreateComponents(
        IReadOnlyDictionary<string, AiConfiguredComponentModel>? selections,
        AiFallbackModel fallback)
    {
        selections ??= new Dictionary<string, AiConfiguredComponentModel>();

        return Definitions()
            .Select(definition =>
            {
                selections.TryGetValue(definition.Id, out var selected);
                var provider = selected == null
                    ? fallback.Provider
                    : AiProviderCatalog.GetProvider(selected.ProviderId) ?? new AiProviderDto { Id = selected.ProviderId, Name = selected.ProviderId };

                var model = selected == null
                    ? fallback.Model
                    : new AiModelDto
                    {
                        Id = selected.ModelId,
                        Name = selected.ModelId,
                        Costs = new AiModelCostsDto(),
                        Limits = new AiModelLimitsDto(),
                        Image = provider.Image
                    };

                return new AiComponentDto
                {
                    Id = definition.Id,
                    Name = definition.Name,
                    Type = definition.Type,
                    Section = new AiComponentSectionDto { Key = definition.SectionKey, Label = definition.SectionLabel },
                    Tier = CreateTier(definition.TierKey),
                    Description = definition.Description,
                    IsFallback = false,
                    Provider = provider,
                    Model = model,
                    Settings = selected?.Settings
                };
            })
            .ToList();
    }

    public static AiComponentDto? GetComponent(string componentId, IReadOnlyDictionary<string, AiConfiguredComponentModel>? selections, AiFallbackModel fallback) =>
        CreateComponents(selections, fallback).FirstOrDefault(c => c.Id == componentId);

    private static AiComponentTierDto CreateTier(string tierKey) =>
        tierKey switch
        {
            "tier1" => new AiComponentTierDto { Key = "tier1", Label = "Tier 1", Info = "Complex Reasoning", Description = "Multi-step planning, large context windows, structured multi-output generation, or analytical decomposition. Highest token cost and latency sensitivity." },
            "tier2" => new AiComponentTierDto { Key = "tier2", Label = "Tier 2", Info = "Moderate Reasoning", Description = "Classification, summarization, single-step generation with moderate context. Mid-range token cost." },
            "tier3" => new AiComponentTierDto { Key = "tier3", Label = "Tier 3", Info = "Light / Formatting", Description = "Short-input labeling, icon assignment, title generation. Minimal tokens." },
            "tier4" => new AiComponentTierDto { Key = "tier4", Label = "Tier 4", Info = "Embeddings Only", Description = "No chat completion; only vector embedding generation." },
            _ => new AiComponentTierDto { Key = tierKey, Label = tierKey, Info = "AI Component", Description = "AI-powered component." }
        };

    /// <summary>Tier key ("tier1".."tier4") of a catalog component, or null when unknown.</summary>
    public static string? GetTierKey(string? componentId) =>
        string.IsNullOrWhiteSpace(componentId)
            ? null
            : Definitions().FirstOrDefault(d => string.Equals(d.Id, componentId, StringComparison.Ordinal))?.TierKey;

    private static IReadOnlyList<ComponentDefinition> Definitions() =>
        new List<ComponentDefinition>
        {
            new("industry-domain-generator", "Industry Domain Generator", "Agent", "company", "Company", "tier2", "Suggests business domains (name, acronym, icon) for an industry that isn't in the built-in catalog."),
            new("ontology-agent", "Ontology Agent", "Agent", "ontology", "Ontology", "tier1", "Discovers business concepts, join-backed relationships and attributes across a product's tables to build its ontology."),
            new("dashboard-suggestion-tool", "Dashboard Suggestion Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier1", "Translates a refined brief into a 9-12 widget strategy plan with global filters, layout roles, and visual patterns."),
            new("dashboard-sql-generation-tool", "Dashboard Sql Generation Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier1", "Generates batch SQL for each widget suggestion; routes to physical or virtual pipelines with dialect awareness."),
            new("schema-scoping-agent", "Schema Scoping Agent", "Agent", "dashboard-builder", "Dashboard Builder", "tier1", "Scopes full semantic schema down to the relevant subset of tables for the dashboard."),
            new("prompt-refinement-tool", "Prompt Refinement Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Translates raw user request into a structured analytic brief."),
            new("intelligent-dash-chart-selection-tool", "Intelligent Dash Chart Selection Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Resolves visualization type by comparing strategic intent against data shape."),
            new("widget-agent", "Widget Agent", "Agent", "dashboard-builder", "Dashboard Builder", "tier2", "Orchestrates single-widget creation and multi-turn drill-down analysis."),
            new("insight-generation-tool", "Insight Generation Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Analyzes query results to generate natural-language insights."),
            new("data-relationship-discovery-tool", "Data Relationship Discovery Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Discovers table relationships using topology analysis, AI verification, and SQL probing."),
            new("icon-selection-tool", "Icon Selection Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier3", "Assigns semantically relevant icons and colors."),
            new("sql-generation-tool", "Sql Generation Tool", "Tool", "product-chat", "Product Chat", "tier1", "Generates read-only SQL queries using semantic model and dialect rules."),
            new("sql-generation-agent", "Sql Generation Agent", "Agent", "product-chat", "Product Chat", "tier1", "Orchestrates SQL generation with full schema context and multi-step reasoning."),
            new("sql-assistant-tool", "Sql Assistant Tool", "Tool", "product-chat", "Product Chat", "tier1", "Refactors or generates SQL with conversation history."),
            new("root-cause-analysis-tool", "Root Cause Analysis Tool", "Tool", "product-chat", "Product Chat", "tier1", "Generates SQL to investigate anomaly root causes."),
            new("goal-decomposition-tool", "Goal Decomposition Tool", "Tool", "product-chat", "Product Chat", "tier1", "Breaks high-level analytical goals into step-by-step plans."),
            new("intent-agent", "Intent Agent", "Agent", "product-chat", "Product Chat", "tier2", "Classifies user intent with reasoning."),
            new("drilldown-tool", "Drilldown Tool", "Tool", "product-chat", "Product Chat", "tier2", "Generates SQL to drill down into a specific data segment."),
            new("semantic-analyst-tool", "Semantic Analyst Tool", "Tool", "product-chat", "Product Chat", "tier2", "Explains data definitions and business logic."),
            new("suggestion-tool", "Suggestion Tool", "Tool", "product-chat", "Product Chat", "tier2", "Generates insights and actionable next steps."),
            new("natural-language-summary-tool", "Natural Language Summary Tool", "Tool", "product-chat", "Product Chat", "tier2", "Generates rich narrative summaries of query results."),
            new("chat-tool", "Chat Tool", "Tool", "product-chat", "Product Chat", "tier2", "Handles general conversation with follow-up suggestions."),
            new("ambiguity-resolution-tool", "Ambiguity Resolution Tool", "Tool", "product-chat", "Product Chat", "tier2", "Formulates clarifying questions when requests are vague."),
            new("exploration-agent", "Exploration Agent", "Agent", "product-chat", "Product Chat", "tier2", "Explores database schema with guided discovery."),
            new("planner-agent", "Planner Agent", "Agent", "product-chat", "Product Chat", "tier2", "Creates execution plans and decides next steps."),
            new("summary-tool", "Summary Tool", "Tool", "product-chat", "Product Chat", "tier3", "Generates concise title and descriptive note for conversation threads."),
            new("kpi-suggestion-tool", "Kpi Suggestion Tool", "Tool", "product-chat", "Product Chat", "tier3", "Generates KPI suggestions from a business glossary."),
            new("metadata-grounding-tool", "Metadata Grounding Tool", "Tool", "product-chat", "Product Chat", "tier4", "Finds relevant tables via vector search."),
            new("ai-orchestrator-routing", "AI Orchestrator Routing", "Service", "search", "Search", "tier2", "Routes search queries and classifies search intent."),
            new("ai-orchestrator-summarization", "AI Orchestrator Summarization", "Service", "search", "Search", "tier2", "Summarizes search results into an at-a-glance section."),
            new("internal-search-service", "Internal Search Service", "Service", "search", "Search", "tier4", "Executes enterprise vector search against Qdrant."),
            new("openai-web-search", "OpenAI Web Search", "Service", "search", "Search", "tier2", "Executes provider-native web search.")
        };

    private sealed record ComponentDefinition(
        string Id,
        string Name,
        string Type,
        string SectionKey,
        string SectionLabel,
        string TierKey,
        string Description);
}
