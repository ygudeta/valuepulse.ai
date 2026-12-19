using System;
using ValuePulse.Backend.Connectors.AI;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Intent;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using static Valuepulse.Backend.Agents.Agents.Intent.IntentAgent;

namespace Valuepulse.Backend.Agents.Pipeline
{
    public class ChatMessage
    {
        public string Role { get; set; }
        public string Content { get; set; }
    }

    public class DrilldownContext
    {
        public string OriginalSql { get; set; }
        public string DrilldownField { get; set; }
        public string DrilldownValue { get; set; }
        public string ChartTitle { get; set; }
    }

    public class TurnSummary
    {
        public string Intent { get; set; }
        public string UserMessage { get; set; }
        public string ExecutedSql { get; set; }
        public List<string> PrimaryColumns { get; set; } = new();
        public long RowCount { get; set; }
        public string ChartType { get; set; }
        public string VisualizationTitle { get; set; }

        public string ToCompactBrief()
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Intent)) parts.Add($"intent={Intent}");
            if (!string.IsNullOrWhiteSpace(UserMessage))
            {
                var msg = UserMessage.Length > 120 ? UserMessage.Substring(0, 120) + "..." : UserMessage;
                parts.Add($"ask=\"{msg}\"");
            }
            if (!string.IsNullOrWhiteSpace(ChartType)) parts.Add($"view={ChartType}");
            if (!string.IsNullOrWhiteSpace(VisualizationTitle)) parts.Add($"title=\"{VisualizationTitle}\"");
            if (RowCount > 0) parts.Add($"rows={RowCount}");
            if (PrimaryColumns != null && PrimaryColumns.Count > 0)
            {
                var cols = PrimaryColumns.Count > 5 ? PrimaryColumns.Take(5).ToList() : PrimaryColumns;
                parts.Add($"cols=[{string.Join(", ", cols)}]");
            }
            return parts.Count > 0 ? $"- {string.Join(" | ", parts)}" : null;
        }
    }

    public enum ExplorationState
    {
        Start,
        TablesListed,
        SchemaViewed
    }

    // --- NEW --- Defines the structure for each step in a plan
    public class PlanStep
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("tool_name")]
        public string ToolName { get; set; }

        [JsonPropertyName("parameters")]
        public Dictionary<string, object> Parameters { get; set; } = new Dictionary<string, object>();

        [JsonPropertyName("justification")]
        public string Justification { get; set; }

        [JsonPropertyName("depends_on")]
        public List<string> DependsOn { get; set; } = new List<string>();
    }

    // You can place this in a Models/AI or Models/BI folder
    public class WidgetAnalysisState
    {
        public List<ChatMessage> ConversationHistory { get; set; } = new List<ChatMessage>();
        public string LastExecutedSql { get; set; }
    }

    public class OrchestrationContext
    {
        /// <summary>
        /// Request context for one named AI component (as listed on the AI Models page): the model is picked by the
        /// company's override / default and platform routing, and usage is logged against the component.
        /// </summary>
        public AiModelRequestContext AiFor(string componentId, string componentName, string tierKey) => new()
        {
            CompanyId = TenantId,
            UserId = UserId,
            SessionId = SessionId,
            ThreadId = ThreadId,
            ComponentId = componentId,
            ComponentName = componentName,
            TierKey = tierKey
        };

        public string Message { get; set; }
        public string SessionId { get; set; }
        public string ConnectionId { get; set; }
        public long TenantId { get; set; }
        public long? UserId { get; set; }
        public IntentAgentResponse? IntentInfo { get; set; }  

        public List<ChatMessage> ConversationHistory { get; set; } = new List<ChatMessage>();
        public List<TurnSummary> TurnSummaries { get; set; } = new List<TurnSummary>();
        public string FormattedHistoryForPrompt { get; set; }
        public string ThreadId { get; set; }

        public DrilldownContext DrilldownInfo { get; set; }

        public PendingAction? PendingActionContext { get; set; }

        public string VectorCollectionName { get; set; }
        public List<TableEmbeddingDto> ScopedMetadata { get; set; } = new(); 
        public string ScopedYaml { get; set; }

        /// <summary>
        /// Business context for dashboard prompts: glossary rules and KPIs, saved KPI formulas and the ontology,
        /// already limited to the tables in scope. Built by the dashboard orchestrator per request.
        /// </summary>
        public string BusinessContext { get; set; }

        /// <summary>Short form of <see cref="BusinessContext"/> (metric names and ids, rules) for understanding the request.</summary>
        public string BusinessVocabulary { get; set; }

        /// <summary>Glossary business rules per table id (null meanings, units, grain), used by SQL generation.</summary>
        public Dictionary<string, string> BusinessRulesByTable { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Page (tab) name the planner put each widget on, by widget title. Empty = one page.</summary>
        public Dictionary<string, string> WidgetPages { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Page id the user is looking at when asking for changes (new widgets go there by default).</summary>
        public string ActivePage { get; set; }
        /// <summary>Dashboards attached to rebuild (Power BI, Tableau, a picture), numbered r1p1v1…; empty for a normal build.</summary>
        public List<global::Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReference> References { get; set; } = new();
        /// <summary>Widget title -> the reference visual it rebuilds (for its place on the page and the migration report).</summary>
        public Dictionary<string, global::Valuepulse.Backend.Agents.Agents.Dashboard.ReferenceVisual> ReferenceSlots { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<TableEmbeddingDto> GroundedMetadata { get; set; } = new();
        public List<SemanticViewVertex> SemanticViews { get; set; } = new();
        public List<OntologyConceptVertex> OntologyConcepts { get; set; } = new();
        public List<string> PrimaryConceptTableIds { get; set; } = new();
        /// <summary>Business concepts matched in the current question (ontology labels); shown in the answer's context.</summary>
        public List<string> ResolvedConceptLabels { get; set; } = new();
        /// <summary>What the current answer measures and assumes (set by SQL generation, coverage filled after it runs).</summary>
        public AnswerBasis? AnswerBasis { get; set; }
        /// <summary>The number of a one-row, one-cell numeric answer (a KPI such as COUNT(*)), read from the result itself; null otherwise. Kept apart from AnswerBasis, which is absent when the SQL step gave no basis.</summary>
        public double? ResultSingleValue { get; set; }
        /// <summary>Rows of the answer's result as it was read (null when no result was read).</summary>
        public int? ResultRows { get; set; }
        /// <summary>The result's numeric measure columns (not ids, years or codes) and their first values, read from the result itself for the number popover.</summary>
        public List<string> ResultMeasureColumns { get; set; } = new();
        public List<double> ResultMeasureValues { get; set; } = new();
        private IList<string>? _resultColumns;
        private IReadOnlyList<IReadOnlyList<object?>>? _resultData;

        /// <summary>Every measure cell of the result with its column and row, without the columns the reader may not see.</summary>
        public List<global::ValuePulse.Backend.API.Hubs.Mapper.ProvenanceColumnDto> VisibleCells(IEnumerable<string> hidden) =>
            AnswerProvenanceBuilder.CellsOf(_resultColumns, _resultData, hidden);

        /// <summary>Keeps what the number popover needs from a result just read (both SQL engines call this).</summary>
        public void NoteResult(IList<string>? columns, IReadOnlyList<IReadOnlyList<object?>>? rows)
        {
            ResultRows = rows?.Count;
            ResultSingleValue = rows is { Count: 1 } && rows[0] is { Count: 1 } only
                && double.TryParse(only[0]?.ToString()?.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var one)
                ? one : null;
            (ResultMeasureColumns, ResultMeasureValues) = AnswerProvenanceBuilder.MeasuresOf(columns, rows);
            (_resultColumns, _resultData) = (columns, rows);
        }

        /// <summary>Answer mode for the current question: null (one query) or "research" (deep research).</summary>
        public string? Mode { get; set; }
        /// <summary>"Certified sources only" applies to the current question (company setting and chat toggle, resolved by the hub).</summary>
        public bool CertifiedOnly { get; set; }
        /// <summary>"Certified sources only": this answer's SQL, tables and metrics passed the certified check after the query ran.</summary>
        public bool CertifiedChecked { get; set; }
        /// <summary>True for a benchmark run: the answer is not saved as a thread.</summary>
        public bool SkipPersist { get; set; }
        public bool AreRelationshipsInfered { get; set; } = false;
        public List<SourceRequest> Sources { get; set; }

        
        // Helps the UI know that "cte_source_1" is actually named "Q3 Analysis"
        public List<DatasetReference> Datasets { get; set; } = new();

        /// <summary>Fact tables with the fields of the tables they look up (null until MetricViewService ran).</summary>
        public List<global::Valuepulse.Backend.Agents.Tools.Helpers.MetricView>? MetricViews { get; set; }

        /// <summary>True once every lookup of the metric views was checked against the data (not only the cache).</summary>
        public bool MetricViewsChecked { get; set; }
        /// <summary>Every view of the sources, before the request narrows them (lookups may reach outside the scope).</summary>
        public List<SemanticViewVertex>? AllSemanticViews { get; set; }
        /// <summary>Tables in scope with no rows (full names and table ids).</summary>
        public HashSet<string>? EmptyTables { get; set; }

        /// <summary>Distinct values per "catalog.schema.table.column" (lower case) for text dimensions, probed once per session.</summary>
        public Dictionary<string, long>? DistinctCounts { get; set; } 

        // Key: The sourceTableId used in Semantics (e.g. "cte_source_1")
        // Value: The raw SQL string from the Explorer entity (the "Input")
        public Dictionary<string, string> VirtualQueryDefinitions { get; set; } = new();

        // Key: Virtual table ID (e.g. "cte_source_1")
        // Value: The physical table's repository key that backs the virtual query
        public Dictionary<string, string> VirtualToPhysicalTableMap { get; set; } = new();

        public ConnectionDB Connection { get; set; }
        public SqlContext SqlState { get; set; } = new();
        public List<AgentStepResult> Steps { get; set; } = new();

        public List<DashboardSuggestion> DashboardSuggestions { get; set; } = new();
        public bool IsImplicitDrilldown { get; set; } = false;
        public bool IsDashboardGeneration { get; set; }
        public bool Is360Product { get; set; }

        public bool IsBranch { get; set; } = false;
        public string BranchSourceMessageId { get; set; }
        public List<ChatMessage> MainTimelineHistory { get; set; } = new List<ChatMessage>();

        public ExplorationState CurrentExplorationState { get; set; } = ExplorationState.Start;
        public string ExplorationFocusEntity { get; set; }

        public List<FailedQueryContext> FailedQueryContexts { get; set; } = new List<FailedQueryContext>();

        public List<PlanStep> CurrentPlan { get; set; } = new List<PlanStep>();
        public int CurrentStepIndex { get; set; } = 0;
        public Dictionary<string, object> StepResults { get; set; } = new Dictionary<string, object>();
        public bool HasActivePlan => CurrentPlan != null && CurrentPlan.Any() && CurrentStepIndex < CurrentPlan.Count;
 
        public List<GlobalFilterDefinition> GlobalFilterDefinitions { get; set; } = new List<GlobalFilterDefinition>();

        public BoardFull Board { get; set; }

        public Dictionary<string, WidgetAnalysisState> ActiveWidgetAnalyses { get; set; } = new Dictionary<string, WidgetAnalysisState>();

        [JsonIgnore]
        public Func<string, string, object?, Task> ReportProgressAsync { get; set; } = (step, status, data) => Task.CompletedTask;

        /// <summary>
        /// Stops the SQL this context runs (SqlExecutionTool) when cancelled, e.g. a Deep research step past its time limit.
        /// Not copied by <see cref="DeepCopy"/>; none by default.
        /// </summary>
        [JsonIgnore]
        public CancellationToken Cancellation { get; set; }
         


        public OrchestrationContext DeepCopy(bool shareStaticReferences = true)
        {
            var options = new JsonSerializerOptions
            {
                ReferenceHandler = ReferenceHandler.IgnoreCycles
            };

            // This will now work because ReportProgressAsync is ignored
            var json = JsonSerializer.Serialize(this, options);
            var newContext = JsonSerializer.Deserialize<OrchestrationContext>(json, options);

            
            newContext.ReportProgressAsync = this.ReportProgressAsync;

            if (shareStaticReferences)
            {
                newContext.ScopedMetadata = this.ScopedMetadata;
                newContext.Connection = this.Connection;
            }

            return newContext;
        }
    }

   

    public class SqlContext
    {
        public string? GeneratedSql { get; set; }
        public string? LastGeneratedForMessage { get; set; }
        public bool? IsValid { get; set; }
        public QueryModel? Result { get; set; }
        public string? Dialect { get; set; }
        public string? LastExecutedSql { get; set; }
        /// <summary>The user question that produced <see cref="LastExecutedSql"/> via the SQL engine path; lets a follow-up
        /// check the SQL came from the immediately preceding user turn before carrying its filters.</summary>
        public string? LastExecutedSqlQuestion { get; set; }
    }

    public class PendingAction
    {
        public string ActionType { get; set; }
        public string Question { get; set; }
        public Dictionary<string, object> ContextData { get; set; } = new();
    }


    public class KpiCardData
    {
        public string Title { get; set; }
        public string Value { get; set; }
        public string Description { get; set; }
    }

    public class SqlDetailsData
    {
        public string Sql { get; set; }
        public double ExecutionTimeMs { get; set; }
    }

    public class FailedQueryContext
    {
        public string SuggestionTitle { get; set; }
        public string FailedSql { get; set; }
        public string ErrorMessage { get; set; }
    }
}