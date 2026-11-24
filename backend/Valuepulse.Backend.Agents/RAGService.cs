using System.Linq;
using System.Threading.Tasks;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents
{
    public class RagService
    {
        private readonly OpenAIService _openAiService;
        private readonly QdrantClient _qdrantClient;
        private readonly AzureOpenAIEmbeddingService _embeddingService;

        public RagService(OpenAIService openAiService, QdrantClient qdrantClient, AzureOpenAIEmbeddingService embeddingService)
        {
            _openAiService = openAiService;
            _qdrantClient = qdrantClient;
            _embeddingService = embeddingService;
        }

        public async Task<string> AskWithRagAsync(string userQuery, int tenantId)
        {
            var queryEmbedding = await EmbedUserQueryAsync(userQuery);

            var searchResults = await _qdrantClient.SearchAsync(
                collectionName: "table_metadata",
                vector: queryEmbedding,
                filter: new Filter
                {
                    Must =
                    {
                        new Condition
                        {

                            Field = new FieldCondition
                            {
                                Key = "tenantId",
                                Match = new Match
                                {
                                    Integer = tenantId
                                }
                            }
                        }
                    }
                },
                limit: 5);

            var context = string.Join("\n\n", searchResults.Select(r =>
                $"Table: {r.Payload["Name"].StringValue}\nSchema: {r.Payload["SchemaName"].StringValue}\nType: {r.Payload["Type"].StringValue}\nSummary: {r.Payload["Summary"].StringValue}"));

            var prompt = $"""You are a data catalog assistant. Here is some metadata about tables:{context} User question: {userQuery} Provide an answer or suggestions based on the metadata.""";

            var answer = await _openAiService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "rag-service", ComponentName = "RAG Service", TierKey = "tier2" });

            return answer;
        }

        private async Task<float[]> EmbedUserQueryAsync(string userQuery)
        {
            var result = await _embeddingService.GetEmbeddingAsync(userQuery);

            return result.ToArray();
        }
    }
}