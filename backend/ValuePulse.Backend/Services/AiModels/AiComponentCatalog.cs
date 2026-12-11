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
            new("table-description-generator", "Table Description Generator", "Agent", "metadata", "Metadata", "tier2", "Writes each table's business description when a connection is loaded or refreshed."),
            new("semantic-profile-generator", "Semantic Profile Generator", "Agent", "metadata", "Metadata", "tier2", "Describes what a table's columns mean (its semantic profile) during metadata load."),
            new("column-classifier", "Column Classifier", "Agent", "metadata", "Metadata", "tier2", "Labels each column (identifier, measure, date, sensitive data...) from its name and sample values."),
            new("dq-rule-suggester", "Data Quality Rule Suggester", "Agent", "metadata", "Metadata", "tier2", "Suggests the starting data quality checks for each table."),
            new("kpi-generator", "KPI Generator", "Agent", "metadata", "Metadata", "tier2", "Proposes KPIs and the SQL behind them for each table."),
            new("workiq-router", "WorkIQ Router", "Agent", "workiq", "WorkIQ", "tier3", "Decides what PulseIQ does with a request in WorkIQ: write, polish, research, find data, search files or the catalog."),
            new("workiq-assistant", "WorkIQ Assistant", "Agent", "workiq", "WorkIQ", "tier2", "Summarizes, outlines, rewrites and drafts inside WorkIQ documents, spreadsheets and presentations."),
            new("collab-notes", "CollabIQ Meeting Notes", "Agent", "collab", "CollabIQ", "tier2", "Writes the summary, decisions, action items and open questions from a meeting transcript."),
            new("bi-reference", "Dashboard Reference Reader", "Agent", "dashboard-builder", "Dashboard Builder", "tier1", "Reads a dashboard screenshot or PDF (Power BI, Tableau…) so PulseBI can rebuild it on your data."),
            new("collab-brief", "CollabIQ Briefs", "Agent", "collab", "CollabIQ", "tier3", "Inbox and channel catch-ups, reply ideas and meeting prep briefs."),
            new("collab-mail", "CollabIQ Mail Writer", "Agent", "collab", "CollabIQ", "tier3", "Drafts emails from a short description, in the sender's voice."),
            new("column-facts-agent", "Column Facts Agent", "Agent", "metadata", "Metadata", "tier2", "Drafts each column's short label and rule of use from its observed profile (people can confirm)."),
            new("value-meaning-agent", "Value Meaning Agent", "Agent", "metadata", "Metadata", "tier2", "Drafts what each stored value of a categorical column means (people can certify it)."),
            new("semantic-model-coauthor", "Semantic Model Co-author", "Agent", "metadata", "Metadata", "tier1", "Revises a product's or table's Ossie semantic model YAML on request before it is certified."),
            new("metric-discovery-agent", "Metric Discovery Agent", "Agent", "metadata", "Metadata", "tier2", "Finds the measures and dimensions when a table's semantic view is built."),
            new("product-description-generator", "Product Description Generator", "Tool", "products", "Products", "tier2", "Suggests names and descriptions for data products and 360 products."),
            new("explorer-description-generator", "Explorer Description Generator", "Tool", "products", "Products", "tier2", "Describes a saved Explorer query."),
            new("glossary-generator", "Glossary Generator", "Agent", "products", "Products", "tier2", "Drafts a product's business glossary from its tables and sample data."),
            new("quality-investigation", "Quality Investigation", "Agent", "data-quality", "Data Quality", "tier2", "Explains why a quality check failed and proposes a fix (sensitive columns are masked)."),
            new("quality-report-writer", "Quality Report Writer", "Tool", "data-quality", "Data Quality", "tier2", "Writes the bottom line of each data quality report."),
            new("ontology-agent", "Ontology Agent", "Agent", "ontology", "Ontology", "tier1", "Discovers business concepts, join-backed relationships and attributes across a product's tables to build its ontology."),
            new("ontology-investigation", "Ontology Investigation", "Agent", "ontology", "Ontology", "tier1", "Plans an investigation across the ontology graph; the SQL is compiled from verified joins and columns."),
            new("ontology-instance-sql-tool", "Ontology Instance SQL Tool", "Tool", "ontology", "Ontology", "tier1", "Generates read-only SQL that returns entity rows for the ontology instance graph."),
            new("ontology-graph-summary", "Ontology Graph Summary", "Tool", "ontology", "Ontology", "tier2", "Summarizes an ontology graph view in plain language."),
            new("dashboard-suggestion-tool", "Dashboard Suggestion Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier1", "Translates a refined brief into a 9-12 widget strategy plan with global filters, layout roles, and visual patterns."),
            new("dashboard-sql-generation-tool", "Dashboard Sql Generation Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier1", "Generates batch SQL for each widget suggestion; routes to physical or virtual pipelines with dialect awareness."),
            new("schema-scoping-agent", "Schema Scoping Agent", "Agent", "dashboard-builder", "Dashboard Builder", "tier1", "Scopes full semantic schema down to the relevant subset of tables for the dashboard."),
            new("prompt-refinement-tool", "Prompt Refinement Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Translates raw user request into a structured analytic brief."),
            new("intelligent-dash-chart-selection-tool", "Intelligent Dash Chart Selection Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Resolves visualization type by comparing strategic intent against data shape."),
            new("insight-generation-tool", "Insight Generation Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Analyzes query results to generate natural-language insights."),
            new("data-relationship-discovery-tool", "Data Relationship Discovery Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Discovers table relationships using topology analysis, AI verification, and SQL probing."),
            new("icon-selection-tool", "Icon Selection Tool", "Tool", "dashboard-builder", "Dashboard Builder", "tier3", "Assigns semantically relevant icons and colors."),
            new("chart-directive-refinement", "Chart Directive Refinement", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Refines the chart choice and its settings for a widget from the data shape."),
            new("dashboard-analyst", "Dashboard Analyst", "Agent", "dashboard-builder", "Dashboard Builder", "tier2", "Reviews the returned data before publishing: spots level shifts and data-feed issues, and writes one insight per widget plus the dashboard headline."),
            new("widget-namer", "Widget Namer", "Tool", "dashboard-builder", "Dashboard Builder", "tier2", "Writes short titles for new widgets."),
            new("dashboard-sql-repair", "Dashboard Sql Repair", "Tool", "dashboard-builder", "Dashboard Builder", "tier1", "Fixes widget SQL that failed against the warehouse."),
            new("sql-generation-tool", "Sql Generation Tool", "Tool", "product-chat", "Product Chat", "tier1", "Generates read-only SQL queries using semantic model and dialect rules."),
            new("sql-assistant-tool", "Sql Assistant Tool", "Tool", "product-chat", "Product Chat", "tier1", "Refactors or generates SQL with conversation history."),
            new("explorer-formula", "Explorer Formula Writer", "Tool", "product-chat", "Product Chat", "tier3", "Writes a grid formula from plain English with the company's KPI and glossary definitions."),
            new("explorer-ai-column", "Explorer AI Column", "Tool", "product-chat", "Product Chat", "tier3", "Answers a prompt for each distinct value of a column (classify, extract, summarize)."),
            new("root-cause-analysis-tool", "Root Cause Analysis Tool", "Tool", "product-chat", "Product Chat", "tier1", "Generates SQL to investigate anomaly root causes."),
            new("goal-decomposition-tool", "Goal Decomposition Tool", "Tool", "product-chat", "Product Chat", "tier1", "Breaks high-level analytical goals into step-by-step plans."),
            new("intent-agent", "Intent Agent", "Agent", "product-chat", "Product Chat", "tier2", "Classifies user intent with reasoning."),
            new("concept-resolution-tool", "Concept Resolution Tool", "Tool", "product-chat", "Product Chat", "tier2", "Matches the words in a question to the product's ontology concepts."),
            new("clarification-tool", "Clarification Tool", "Tool", "product-chat", "Product Chat", "tier2", "Asks a clarifying question when a request can't be answered as asked."),
            new("drilldown-tool", "Drilldown Tool", "Tool", "product-chat", "Product Chat", "tier2", "Generates SQL to drill down into a specific data segment."),
            new("semantic-analyst-tool", "Semantic Analyst Tool", "Tool", "product-chat", "Product Chat", "tier2", "Explains data definitions and business logic."),
            new("suggestion-tool", "Suggestion Tool", "Tool", "product-chat", "Product Chat", "tier2", "Generates insights and actionable next steps."),
            new("natural-language-summary-tool", "Natural Language Summary Tool", "Tool", "product-chat", "Product Chat", "tier2", "Generates rich narrative summaries of query results."),
            new("chat-tool", "Chat Tool", "Tool", "product-chat", "Product Chat", "tier2", "Handles general conversation with follow-up suggestions."),
            new("ambiguity-resolution-tool", "Ambiguity Resolution Tool", "Tool", "product-chat", "Product Chat", "tier2", "Formulates clarifying questions when requests are vague."),
            new("planner-agent", "Planner Agent", "Agent", "product-chat", "Product Chat", "tier2", "Creates execution plans and decides next steps."),
            new("summary-tool", "Summary Tool", "Tool", "product-chat", "Product Chat", "tier3", "Generates concise title and descriptive note for conversation threads."),
            new("pulseiq-sql-engine", "PulseIQ SQL Engine", "Agent", "product-chat", "Product Chat", "tier2", "Picks the tables a question needs and writes, runs and checks two candidate SQL queries (literal and grain-first)."),
            new("pulseiq-product-overview", "PulseIQ Product Overview", "Tool", "product-chat", "Product Chat", "tier3", "Describes what a data product holds (entities, relationships, row counts) and suggests starter questions."),
            new("pulseiq-sql-tiebreak", "PulseIQ SQL Tie-break", "Agent", "product-chat", "Product Chat", "tier2", "Writes the deciding SQL query when the SQL engine's two candidates disagree, seeing both attempts."),
            new("research-planner", "Research Planner", "Agent", "product-chat", "Product Chat", "tier1", "Plans the steps of a deep research answer."),
            new("research-report", "Research Report", "Agent", "product-chat", "Product Chat", "tier1", "Writes the deep research report from the steps' results."),
            new("kpi-suggestion-tool", "Kpi Suggestion Tool", "Tool", "product-chat", "Product Chat", "tier3", "Generates KPI suggestions from a business glossary."),
            new("pulseiq-supervisor", "PulseIQ Supervisor", "Agent", "search", "Search", "tier3", "Routes each PulseIQ question to a data product, enterprise search or the web, or to several at once."),
            new("pulseiq-connectors", "PulseIQ Connectors Agent", "Agent", "search", "Search", "tier2", "Answers from the person's connected apps (Gmail, Drive, Calendar, Microsoft 365, MCP servers) with read-only tools."),
            new("pulseiq-attention", "PulseIQ Attention Triage", "Service", "search", "Search", "tier3", "Picks the unread emails that need the person to act, for Needs your attention."),
            new("pulseiq-work-planner", "PulseIQ Work Planner", "Agent", "search", "Search", "tier2", "Plans a requested deck or report: the format, the storyline and the research questions."),
            new("pulseiq-work-writer", "PulseIQ Work Writer", "Agent", "search", "Search", "tier1", "Writes a researched deck or report (slides or sections, figures, citations) from the research notes."),
            new("pulseiq-answer-composer", "PulseIQ Answer Composer", "Service", "search", "Search", "tier2", "Writes one cited answer (title, lead, stories) from web findings."),
            new("pulseiq-synthesis", "PulseIQ Answer Synthesis", "Service", "search", "Search", "tier2", "Merges the answers of several agents into one answer with sources."),
            new("pulseiq-general", "PulseIQ General Answer", "Agent", "search", "Search", "tier2", "Answers creative and general requests (names, ideas, drafts) from general knowledge, without sources."),
            new("pulseiq-knowledge-answer", "PulseIQ Knowledge Answer", "Service", "search", "Search", "tier2", "Answers from the full text of the wiki pages and WorkIQ files the person can open, with quotes and links."),
            new("ai-orchestrator-routing", "AI Orchestrator Routing", "Service", "search", "Search", "tier2", "Routes search queries and classifies search intent."),
            new("ai-orchestrator-summarization", "AI Orchestrator Summarization", "Service", "search", "Search", "tier2", "Summarizes search results into an at-a-glance section."),
            new("external-search-synthesizer", "External Search Synthesizer", "Service", "search", "Search", "tier2", "Turns external search results into documents the search page can show."),
            new("web-search", "Web Search", "Service", "search", "Search", "tier2", "Searches the web with Claude's web search tool (Claude models only)."),
            new("search-reranker", "Search Reranker", "Service", "search", "Search", "tier2", "Reorders enterprise search results by how well they answer the question, and drops unrelated ones (Search:Rerank)."),
            new("bi-calc-assistant", "PulseBI Formula Assistant", "Agent", "dashboard-builder", "Dashboard Builder", "tier2", "Writes a calculated field's formula from a plain-language description."),
            new("pulseiq-decisioniq", "PulseIQ · DecisionIQ", "Agent", "search", "Search", "tier2", "Answers what-if and optimisation questions with DecisionIQ scenarios."),
            new("workiq-title", "WorkIQ File Title", "Service", "workiq", "WorkIQ", "tier3", "Names new WorkIQ files from their content."),
            new("sql-result-insight", "SQL Result Insight", "Agent", "explorer", "Explorer", "tier1", "Explains what a query's results show."),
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
