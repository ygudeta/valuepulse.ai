# ValuePulse — Tool & Agent Complexity Tiers

Reference inventory of every AI-powered tool and agent, grouped by product flow and complexity tier.
Deterministic (no-LLM) components are listed for completeness but are not assigned a tier.

---

## 1. Dashboard Builder

> Flow: `DashboardHub` → `DashboardOrchestrator` → `DashboardAgent`

### Tier 1 — Complex Reasoning

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `DashboardSuggestionTool` | Tool | Translates a refined brief into a 9-12 widget strategy plan with global filters, layout roles, and visual patterns | Multi-object structured output; requires spatial reasoning and data-aware planning |
| `DashboardSqlGenerationTool` | Tool | Generates batch SQL for each widget suggestion; routes to physical or virtual (CTE) pipelines with dialect awareness | Multi-query generation with semantic schema context; must respect data contracts and filter templates |
| `SchemaScopingAgent` | Agent | Scopes full semantic schema down to the relevant subset of tables for the dashboard | Vector search + LLM pruning; currently disabled but designed for token-cost reduction on large schemas |

### Tier 2 — Moderate Reasoning

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `PromptRefinementTool` | Tool | Translates raw user request into a structured Analytic Brief (title, KPIs, dimensions, intent) | Single structured output; reasoning about ambiguous user intent |
| `IntelligentDashChartSelectionTool` | Tool | Resolves visualization type by comparing strategic intent against data shape | Multi-column classification with directive output; moderate context |
| `WidgetAgent` | Agent | Orchestrates single-widget creation and multi-turn drill-down analysis with conversation state | Delegates to tools; manages scoped context and conversation history |
| `InsightGenerationTool` | Tool | Analyzes query results to generate natural-language insights and KPI vs Gauge format decisions | Structured output from tabular data; moderate reasoning |
| `DataRelationshipDiscoveryTool` | Tool | Discovers table relationships using topology analysis, AI verification, and SQL probing | Multi-step reasoning with schema context |

### Tier 3 — Light / Formatting

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `IconSelectionTool` | Tool | Assigns semantically relevant icons and colors to KPI components and table summaries | Short input, single-label output; low token cost |
| `FilterHydrationService` | Service | Loads distinct filter values from database for global dashboard filters | No LLM — deterministic SQL execution |

### Deterministic (No LLM)

| Component | Type | Role |
|-----------|------|------|
| `ParallelSqlExecutionTool` | Tool | Executes batches of SQL queries in parallel with concurrency control |
| `ViewHydrationTool` | Tool | Generates typed ChartComponent models from executed query contexts |
| `VisualizationTool` | Tool | Transforms query results into ECharts JSON (20+ chart types) |
| `DashboardDiversityPass` | Helper | Prevents all-same-chart-type dashboards via deterministic heuristics |
| `FilterHydrationService` | Service | Loads distinct filter values via SQL execution |

---

## 2. Product Chat / Agent Hub

> Flow: `AgentHub` → `AgentOrchestrator` → Intent-based routing

### Tier 1 — Complex Reasoning

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `SqlGenerationTool` | Tool | Generates read-only SQL queries using semantic model and dialect rules | Full schema context; must produce valid, safe SQL across dialects |
| `SqlGenerationAgent` | Agent | Orchestrates SQL generation with full schema context and multi-step reasoning | Heavy context window usage; schema + history + intent |
| `SqlAssistantTool` | Tool | Refactors or generates SQL with conversation history for iterative editing | Multi-turn context; must preserve query semantics while modifying |
| `RootCauseAnalysisTool` | Tool | Generates SQL to investigate anomaly root causes by breaking down metrics by dimensions | Multi-step analytical reasoning with statistical context |
| `GoalDecompositionTool` | Tool | Breaks high-level analytical goals into step-by-step plans of smaller questions | Planning and decomposition reasoning; structured plan output |

### Tier 2 — Moderate Reasoning

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `IntentAgent` | Agent | Classifies user intent (DataAnalysis, SchemaExploration, GeneralChat, DataInvestigation, DrillDown, TechnicalQnA) | Classification with reasoning; single structured output |
| `DrilldownTool` | Tool | Generates SQL to drill down into a specific data segment from prior results | Contextual SQL modification; must respect prior query state |
| `SemanticAnalystTool` | Tool | Explains data definitions and business logic; generates executable SQL or dashboard prompts | Multi-output (explanation + SQL + dashboard prompt); moderate context |
| `SuggestionTool` | Tool | Generates insights and actionable next steps based on query results and semantic context | Structured suggestion output from tabular data |
| `NaturalLanguageSummaryTool` | Tool | Generates rich narrative summaries of query results | Text generation from structured data; moderate reasoning |
| `ChatAgent` → `ChatTool` | Agent/Tool | Handles general conversation with automatic escalation to data analysis | Conversational; may include follow-up suggestions |
| `AmbiguityResolutionTool` | Tool | Formulates clarifying questions when user request is vague, based on schema | Schema-aware question generation; low-to-moderate context |
| `ExplorationAgent` | Agent | Explores database schema with guided discovery and tool-calling pattern | Multi-turn guided exploration; moderate reasoning |
| `PlannerAgent` | Agent | Creates execution plans and decides next steps using ReAct pattern | Planning with tool selection; moderate context |

### Tier 3 — Light / Formatting

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `SummaryTool` | Tool | Generates concise title and descriptive note for conversation threads | Very short input/output; minimal tokens |
| `KpiSuggestionTool` | Tool | Generates KPI suggestions from a business glossary | Short structured output from glossary context |

### Tier 4 — Embeddings Only

| Component | Type | Role | Embedding Model |
|-----------|------|------|-----------------|
| `MetadataGroundingTool` | Tool | Finds relevant tables via vector search (embeddings + Qdrant) | Embedding model required |

### Deterministic (No LLM)

| Component | Type | Role |
|-----------|------|------|
| `SqlExecutionTool` | Tool | Executes read-only SQL against connected database |
| `SqlValidationTool` | Tool | Validates SQL via SqlGlot transpilation for syntax and read-only safety |
| `AnomalyDetectionTool` | Tool | Detects outliers using Z-score and IQR (MathNet) |
| `ComparativeAnalysisTool` | Tool | Compares two query results; calculates delta and % change |
| `DataQualityCheckTool` | Tool | Performs automated quality checks (null %, cardinality) |
| `ExplorationTool` | Tool | Lists tables, describes columns, previews sample data |
| `SemanticGlossaryTool` | Tool | Provides business definitions from metadata |
| `ProfilingTool` | Tool | Generates statistical profiles for tables/columns |
| `OutputSelectorAgent` | Agent | Converts agent results into UI modalities (data transformation) |

---

## 3. Search

> Flow: `SearchHub` → mode-based routing (Web / Enterprise / Source)

### Tier 2 — Moderate Reasoning

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `AiOrchestratorService` (routing) | Service | Routes search queries and classifies search intent | Classification; single structured output |
| `AiOrchestratorService` (summarization) | Service | Summarizes search results (web or enterprise) into an "at a glance" section | Summarization from multiple document snippets |

### Tier 4 — Embeddings Only

| Component | Type | Role | Embedding Model |
|-----------|------|------|-----------------|
| `InternalSearchService` | Service | Executes enterprise vector search against Qdrant | Embedding model for query vectorization |

### Deterministic (No LLM)

| Component | Type | Role |
|-----------|------|------|
| `ExternalSearchService` | Service | Executes web search via external API |
| `SearchResultsHydrator` | Service | Hydrates raw search documents into formatted UI chunks |

### Note on Source Mode

When `SearchMode.Source` is selected, the hub delegates to `AgentOrchestrator.ProcessAsync` — see **Product Chat** section above for the full tool chain invoked.

---

## 4. Data Ingestion / Table Pipeline

> Flow: `TablePipelineService` (Hangfire background jobs)

### Tier 1 — Complex Reasoning

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `KpiGeneratorAgent` | Agent | Generates KPI definitions (title, description, SQL, expression) from table schema with sample data | Full schema + sample data context; multi-output structured generation |
| `DqRuleSuggesterAgent` | Agent | Suggests data quality rules (accuracy, completeness, conformity) based on column profiles and classifications | Multi-rule structured output with column context |

### Tier 2 — Moderate Reasoning

| Component | Type | Role | Prompt Characteristics |
|-----------|------|------|------------------------|
| `ColumnClassifierAgent` | Agent | Classifies columns by semantic type (identifier, temporal, geo, measure, dimension) | Per-column classification with schema context |
| `GlossaryGeneratorAgent` | Agent | Generates business-friendly glossary entries from table schema and sample data | Structured text generation from schema context |
| `SemanticDiscoveryAgent` | Agent | Discovers semantic measures and dimensions from table columns and profiles | Column analysis with structured output |
| `OpenAiConnector` (table summary) | Service | Generates table description and friendly name from unified table model | Structured text generation; moderate context |
| `OpenAiConnector` (column semantics) | Service | Generates semantic profiles for columns in batch | Batch classification; moderate context |
| `SemanticJobService` | Service | Builds semantic views for tables | Orchestrates LLM calls for measure/dimension discovery |

### Tier 4 — Embeddings Only

| Component | Type | Role | Embedding Model |
|-----------|------|------|-----------------|
| `AzureOpenAIEmbeddingService` | Service | Generates dense vectors for tables, columns, and KPIs for Qdrant indexing | Embedding model for all vectorization jobs |

### Deterministic (No LLM)

| Component | Type | Role |
|-----------|------|------|
| `ProfilingQueryGeneratorAgent` | Agent | Generates multi-dialect profiling SQL queries deterministically |
| `QdrantVectorService` | Service | Generates sparse vectors and manages upserts |
| `UnifiedConverter` / `UnifiedTableTextConverter` | Helper | Converts graph DTOs to unified models and text representations |

---

## Summary Statistics

| Category | Tier 1 | Tier 2 | Tier 3 | Tier 4 | Deterministic |
|----------|--------|--------|--------|--------|---------------|
| Dashboard Builder | 3 | 5 | 1 | — | 5 |
| Product Chat | 5 | 9 | 2 | 1 | 9 |
| Search | — | 2 | — | 1 | 2 |
| Data Ingestion | 2 | 6 | — | 1 | 3 |
| **Total** | **10** | **22** | **3** | **3** | **19** |

### Tier Definitions

- **Tier 1 — Complex Reasoning**: Multi-step planning, large context windows, structured multi-output generation, or analytical decomposition. Highest token cost and latency sensitivity.
- **Tier 2 — Moderate Reasoning**: Classification, summarization, single-step generation with moderate context. Mid-range token cost.
- **Tier 3 — Light / Formatting**: Short-input labeling, icon assignment, title generation. Minimal tokens.
- **Tier 4 — Embeddings Only**: No chat completion; only vector embedding generation.
- **Deterministic**: No LLM involved. Algorithmic, statistical, or rule-based execution.
