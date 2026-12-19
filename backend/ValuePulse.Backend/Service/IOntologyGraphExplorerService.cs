using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Semantic;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologyGraphExplorerService
    {
        /// <summary>Composable engine that reads the data instead of the source (null = compute pushdown on the source). Set per request.</summary>
        string EngineKey { get; set; }
        Task<OntologyGraphExplorerService.ActionTarget> ActionTargetAsync(string productId, string entityId, string keyColumn);
        Task<Dictionary<string, object>> ReadActionRowAsync(OntologyGraphExplorerService.ActionTarget t, string keyValue, IEnumerable<string> columns);
        Task<OntologyGraphExplorerService.AutomationTarget> AutomationTargetAsync(string productId, string entityId);
        Task<OntologyGraphExplorerService.AutomationEvaluation> EvaluateAutomationAsync(OntologyGraphExplorerService.AutomationTarget t,
            List<(ValuePulse.Backend.API.Services.DecisionIq.RowFilter F, ValuePulse.Backend.Models.Graph.ColumnVertex Col)> filters,
            string measure, string column, IReadOnlyList<string> sampleColumns, int sampleSize);
        Task<(string Sql, string Via)> ApplyActionAsync(OntologyGraphExplorerService.ActionTarget t, string keyValue, IReadOnlyDictionary<string, string> values, CancellationToken ct);
        Task<List<OntologyGraphExplorerService.JoinSuggestion>> SuggestJoinsAsync(string productId, string sourceKey, string targetKey, CancellationToken ct = default);

        Task<OntologyGraphResponseDto> GetFullGraphAsync(string productId);
        Task<GraphTraverseResponseDto> TraverseAsync(string productId, GraphTraverseRequest request);
        Task<GraphQueryResponseDto> QueryAsync(string productId, string query, int limit = 50);
        Task<ConceptDetailDto> GetConceptDetailAsync(string productId, string conceptKey);
        /// <summary>
        /// One already-checked read-only statement on the product's data (agent tool run_query): rows are offered to the
        /// budget as they are read and reading stops once it is spent; <paramref name="ct"/> cancels the query at the source.
        /// </summary>
        Task RunReadOnlyAsync(string productId, string sql, ValuePulse.Backend.API.Services.Mcp.AgentQueryBudget budget, CancellationToken ct);
        /// <summary>The platform of the product's data connection (postgres, snowflake, ...), or null when it has none.</summary>
        Task<string> GetProductPlatformAsync(string productId);
        Task<InvestigationResult> InvestigateAsync(string productId, InvestigationRequest request, CancellationToken ct = default);

        /// <summary>Ontology-grounded SQL answer: entities the question needs, several candidate queries, the result most agree on.</summary>
        Task<SqlEngineAnswer> AnswerWithSqlAsync(string productId, string question, string previous = null, CancellationToken ct = default, bool summarize = true, bool showMeasure = false, string previousSql = null);
        /// <summary>What a data product holds (entities, relationships, row counts, starter questions), for "tell me about the data".</summary>
        Task<ProductOverview> DescribeProductAsync(string productId, string question, CancellationToken ct = default);
        /// <summary>The one- or two-sentence answer for a result <see cref="AnswerWithSqlAsync"/> returned with summarize: false.</summary>
        Task<string> SummarizeSqlAnswerAsync(SqlEngineAnswer answer, CancellationToken ct = default);
        Task<ConceptDataResult> GetInvestigationStepRowsAsync(string productId, string investigationId, int step, int skip = 0, int limit = 50);
        Task<ConceptDataResult> GetConceptDataAsync(string productId, string key, string linkedConcept = null, string item = null, int skip = 0, int limit = 50);
        Task<OntologyItemsGraph> GetConceptGraphAsync(string productId, string key, string query = null, int limitRoot = 10, int limitBranch = 10, bool includeScope = true);
    }
}
