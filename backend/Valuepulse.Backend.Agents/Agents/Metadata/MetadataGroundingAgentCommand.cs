using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Profile;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Agents.Suggestion;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Threads;

namespace Valuepulse.Backend.Agents.Agents.Metadata
{



    public class MetadataGroundingAgentCommand : IAgentCommand
    {
        private readonly AzureOpenAIEmbeddingService _embeddingService;
        private readonly QdrantVectorService _qdrantService;
        private readonly ulong _topK;

        public MetadataGroundingAgentCommand(
            AzureOpenAIEmbeddingService embeddingService,
            QdrantVectorService qdrantService,
            ulong topK = 10)
        {
            _embeddingService = embeddingService;
            _qdrantService = qdrantService;
            _topK = topK;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            if (string.IsNullOrEmpty(context.Message))
            {
                return new OrchestrationResult { Output = "User message is empty.", ShouldTerminate = true };
            }

            try
            {
                // 1. Embed the user's message to create a search vector.
                // We combine the message with conversation history for better context.
                var searchCorpus = $"{string.Join(" ", context.ConversationHistory.Select(h => h.Content))} {context.Message}";
                var embedding = await _embeddingService.GetEmbeddingAsync(searchCorpus);

                // 2. Query the vector database to find the most relevant metadata.
                var scoredMatches = await _qdrantService.QueryByNumericTenantIdAsync(
                    context.VectorCollectionName,
                    embedding.ToArray(),
                    context.TenantId,
                    _topK);

                // 3. Convert the raw vector search results into structured DTOs.
                var matchedDtos = scoredMatches
                    .Select(match => QdrantVectorService.ConvertPayloadToDto(QdrantVectorService.ConvertMapFieldToDictionary(match.Payload)))
                    .Where(dto => dto != null)
                    .ToList();

                //if (!matchedDtos.Any())
                //{
                //    // If no specific metadata is found, we don't alter the context and proceed.
                //    return new OrchestrationResult { Output = "No specific metadata found, proceeding with existing context." };
                //}

                if (!matchedDtos.Any())
                {
                    return new OrchestrationResult
                    {
                        Output = new MetadataGroundingResultNew
                        {
                            RelevantTables = context.ScopedMetadata,
                            RelevantColumns = context.ScopedMetadata.SelectMany(t => t.ColumnVertices).ToList(),
                            SummaryContext = "No specific metadata matched, proceeding with existing metadata."
                        }
                    };
                }

                // 4. Filter the full metadata available in the context down to only the tables
                // that were found in the vector search.
                var matchedTableNames = matchedDtos
                    .Select(t => t.TableVertex.FullName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToHashSet();

                var relevantTables = context.ScopedMetadata
                    .Where(t => matchedTableNames.Contains(t.TableVertex.FullName))
                    .ToList();

                // 5. **Crucially, update the orchestration context.** The original, broad
                // ScopedMetadata is replaced by this new, focused list of relevant tables.
                if (relevantTables.Any())
                {
                    context.ScopedMetadata = relevantTables;
                }



                return new OrchestrationResult
                {
                    Output = new MetadataGroundingResultNew
                    {
                        RelevantTables = context.ScopedMetadata,
                        RelevantColumns = context.ScopedMetadata.SelectMany(t => t.ColumnVertices).ToList(),
                        SummaryContext = $"Grounding successful. Found {relevantTables.Count} relevant tables."
                    }
                };

                // 6. Signal completion to the orchestrator. This agent's job is done, and it
                // does not need to decide the next step.
                //return new OrchestrationResult
                //{
                //    Output = $"Grounding successful. Found {relevantTables.Count} relevant tables."
                //};
            }
            catch (Exception ex)
            {
                // In case of failure, terminate the flow to prevent downstream errors.
                return new OrchestrationResult
                {
                    Output = $"Metadata grounding failed: {ex.Message}",
                    ShouldTerminate = true
                };
            }
        }
    }




    //public class MetadataGroundingAgentCommand : IAgentCommand
    //{
    //    private readonly AzureOpenAIEmbeddingService _embeddingService;
    //    private readonly QdrantVectorService _qdrantService;
    //    private readonly OpenAIService _openAIService;
    //    private readonly ulong _topK;

    //    public MetadataGroundingAgentCommand(AzureOpenAIEmbeddingService embeddingService, QdrantVectorService qdrantService,
    //                                         OpenAIService openAIService, ulong topK = 10)
    //    {
    //        _embeddingService = embeddingService ?? throw new ArgumentNullException(nameof(embeddingService));
    //        _qdrantService = qdrantService ?? throw new ArgumentNullException(nameof(qdrantService));
    //        _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
    //        _topK = topK;
    //    }

    //    public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
    //    {
    //        if (context == null) throw new ArgumentNullException(nameof(context));
    //        if (string.IsNullOrEmpty(context.Message))
    //        {
    //            return new OrchestrationResult
    //            {
    //                Output = new List<Modality>
    //                {
    //                    new Modality
    //                    {
    //                        Type = "html",
    //                        Data = "Empty user message."
    //                    }
    //                },
    //                Steps = context.Steps
    //            };
    //        }



    //        try
    //        {
    //            // Embed user message
    //            var embedding = await _embeddingService.GetEmbeddingAsync(context.Message + "with table name " + context.ScopedMetadata.FirstOrDefault().TableVertex.FullName);

    //            // Query vector DB  
    //            var scoredMatches = await _qdrantService.QueryByNumericTenantIdAsync(
    //                                                    context.VectorCollectionName,
    //                                                    embedding.ToArray(),
    //                                                    context.TenantId,
    //                                                    _topK);

    //            var convertedResults = new List<TableEmbeddingDto>();
    //            foreach (var match in scoredMatches)
    //            {
    //                var dict = QdrantVectorService.ConvertMapFieldToDictionary(match.Payload);
    //                var dto = QdrantVectorService.ConvertPayloadToDto(dict);
    //                if (dto != null)
    //                    convertedResults.Add(dto);
    //            }

    //            //   Find matching full table names for filtering scoped metadata
    //            var matchedTableNames = convertedResults
    //                                                    .Select(t => t.TableVertex.FullName)
    //                                                    .Where(fn => !string.IsNullOrEmpty(fn))
    //                                                    .Distinct(StringComparer.OrdinalIgnoreCase)
    //                                                    .ToHashSet();

    //            var relevantTables = context.ScopedMetadata
    //                                                    .Where(t => matchedTableNames.Contains(t.TableVertex.FullName))
    //                                                    .ToList();

    //            var relevantColumns = relevantTables.SelectMany(t => t.ColumnVertices).ToList();

    //            //  Build summary prompt for LLM
    //            //var summaryPrompt = BuildSummaryPrompt(relevantTables);

    //            //   Get summary & example SQL from LLM
    //            //var summary = await _openAIService.GetChatCompletionAsync(summaryPrompt);

    //            //  Prepare result object
    //            var result = new MetadataGroundingResultNew
    //            {
    //                RelevantTables = relevantTables,
    //                RelevantColumns = relevantColumns,
    //                //SummaryContext = summary
    //            };

    //            // Set the next agent based on detected intent

    //            result.NextAgent = context.IntentType switch
    //            {
    //                "generate_sql" => nameof(SqlAgent2),
    //                "profile_table" => nameof(ProfilingAgent),
    //                "explore_data" => nameof(ExplorationAgentCommand),
    //                _ => null
    //            };

    //            // Return output wrapped as OrchestrationResult
    //            return new OrchestrationResult
    //            {
    //                Output = result,
    //                Steps = context.Steps
    //            };



    //        }
    //        catch (Exception ex)
    //        {
    //            return new OrchestrationResult
    //            {
    //                Output = new List<Modality>
    //                {
    //                    new Modality
    //                    {
    //                        Type = "html",
    //                        Data = $"Metadata grounding failed: {ex.Message}"
    //                    }
    //                },
    //                Steps = context.Steps
    //            };

    //        }
    //    }

    //    private string BuildSummaryPrompt(List<TableEmbeddingDto> tables)
    //    {
    //        if (tables == null || tables.Count == 0)
    //            return "No relevant tables found.";

    //        var tablesDescription = string.Join("\n", tables.Select(t =>
    //            $"- Table: {t.TableVertex.FullName}\n" +
    //            $"  Columns: {string.Join(", ", t.ColumnVertices.Select(c => c.Name))}"));

    //        return $"""
    //                    You are given the following database schema information:

    //                    Tables and their columns:
    //                    {tablesDescription}

    //                    Please provide a concise summary of the overall purpose of these tables and columns.
    //                    Then, generate an example SQL query that demonstrates how these tables might be joined or queried together based on common usage scenarios.
    //                    The SQL should be valid and use the table and column names as given.
    //                    """;
    //    }
    //}


}
