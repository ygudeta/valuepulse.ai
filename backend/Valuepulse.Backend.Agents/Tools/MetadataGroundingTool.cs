using System;
using System.Linq;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;

namespace Valuepulse.Backend.Agents.Tools
{
    public class MetadataGroundingTool : ITool
    {
        public string Name => "metadata_grounding_tool";
        public string Description => "Analyzes the user's query to find the most relevant tables from the database schema, refining the context for other tools.";
        public string GetParametersSchema() => "{ \"user_request\": \"The user's original message.\" }";

        private readonly AzureOpenAIEmbeddingService _embeddingService;
        private readonly QdrantVectorService _qdrantService;
        private readonly ulong _topK;
        private const int MaxGroundedTables = 6;

        public MetadataGroundingTool(AzureOpenAIEmbeddingService embeddingService, QdrantVectorService qdrantService, ulong topK = 10)
        {
            _embeddingService = embeddingService;
            _qdrantService = qdrantService;
            _topK = topK;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters["user_request"].ToString();

            // Reset first: an earlier request's matches must never leak into this one.
            context.GroundedMetadata = new();

            // Recent user turns only. The whole history (assistant replies included) drifts the search away from
            // what is being asked now.
            var recent = (context.ConversationHistory ?? new())
                .Where(h => string.Equals(h.Role, "user", StringComparison.OrdinalIgnoreCase) && h.Content != userRequest)
                .TakeLast(2)
                .Select(h => h.Content);
            var searchCorpus = $"{string.Join(" ", recent)} {userRequest}".Trim();
            var embedding = await _embeddingService.GetEmbeddingAsync(searchCorpus);

            // The index holds one document per table (full_name) and per column (parent_full_name). Search only
            // this request's tables, then rank tables by their best hit. (The old reader expected one document per
            // table with table_name fields, matched nothing, and every dashboard silently used the full schema.)
            var available = (context.ScopedMetadata ?? new())
                .Where(t => !string.IsNullOrEmpty(t.TableVertex?.FullName))
                .GroupBy(t => t.TableVertex.FullName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            if (available.Count == 0 || context.TenantId <= 0)
                return "We could not narrow down a specific data source, so we will continue with the full available context.";

            var scoredMatches = await _qdrantService.QueryTenantTablesAsync(
                context.VectorCollectionName, embedding.ToArray(), context.TenantId, available.Keys, Math.Max(_topK, 40));

            string TableOf(ScoredPoint p)
            {
                var payload = QdrantVectorService.ConvertMapFieldToDictionary(p.Payload);
                var name = payload.GetValueOrDefault("full_name")?.ToString();
                if (string.IsNullOrEmpty(name)) name = payload.GetValueOrDefault("parent_full_name")?.ToString();
                return name;
            }

            var ranked = scoredMatches
                .Select(p => (Table: TableOf(p), p.Score))
                .Where(x => !string.IsNullOrEmpty(x.Table) && available.ContainsKey(x.Table))
                .GroupBy(x => x.Table, StringComparer.OrdinalIgnoreCase)
                // Best hit, nudged by how many of the table's columns also matched.
                .Select(g => (Table: g.Key, Score: g.Max(x => x.Score) + 0.01f * Math.Min(g.Count(), 5)))
                .OrderByDescending(x => x.Score)
                .ToList();
            if (ranked.Count == 0)
                return "We could not narrow down a specific data source, so we will continue with the full available context.";

            // Keep tables close to the best match; join neighbours are added later by the dashboard scope.
            var best = ranked[0].Score;
            var relevantTables = ranked
                .Where(x => x.Score >= best - 0.08f)
                .Take(MaxGroundedTables)
                .Select(x => available[x.Table])
                .ToList();

            context.GroundedMetadata = relevantTables;

            // Other agents use this tool as a plan step and read the narrowed ScopedMetadata (the dashboard
            // orchestrator restores the full list itself and narrows on a per-request copy).
            context.ScopedMetadata = relevantTables;

            // The output signals success and provides a summary for the reasoning step.
            return $"Found {relevantTables.Count} relevant data sources for this request.";
        }
    }
}