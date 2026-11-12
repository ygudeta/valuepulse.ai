using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSearch.Client;
using OpenSearch.Net; 
using System.Text.Json;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Search.ValuePulse.Backend.Connectors.Search.Models;

namespace ValuePulse.Backend.Connectors.Search
{

    public class OpenSearchService : IOpenSearchService
    {
        private readonly IOpenSearchClient _client;
        private readonly ILogger<OpenSearchService> _logger;

        public OpenSearchService(IConfiguration configuration, ILogger<OpenSearchService> logger)
        {
             
            _logger = logger;
            var url = configuration["OpenSearch:Url"] ?? "http://localhost:9200";
            var username = configuration["OpenSearch:Username"];
            var password = configuration["OpenSearch:Password"];

            var settings = new ConnectionSettings(new Uri(url))
                .DefaultIndex("metadata_assets");

            if (!string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password))
            {
                settings.BasicAuthentication(username, password);
            }

            settings.ServerCertificateValidationCallback(CertificateValidations.AllowAll);

            _client = new OpenSearchClient(settings);
        }

        /// <summary>
        /// Public method to handle the business logic of indexing a table's metadata.
        /// </summary>
        public async Task IndexTableMetadataAsync(TableEmbeddingDto dto, long companyId, string connectionId, string tableKey, Dictionary<string, string> columnKeys)
        {
            // 1. Prepare the list of documents to be indexed
            var documentsToIndex = new List<(string Id, object Document)>();
            string tableId = tableKey.Split('/')[1];

            // 2. Create the Table document
            var tableVertex = dto.TableVertex;
            var tableDoc = new TableSearchDocument
            {
               
                Name = tableVertex.Name,
                FullName = tableVertex.FullName,
                Summary = tableVertex.Summary,
                Icon = tableVertex.Icon,
                Color = tableVertex.Color,
                SchemaName = tableVertex.SchemaName,
                DataBaseName = tableVertex.DataBaseName,
                RowCount = tableVertex.RowCount,
                CompanyId = companyId,
                ConnectionId = connectionId
            };
            documentsToIndex.Add((tableId, tableDoc));

            // 3. Prepare the parent table info for column documents
            var parentTableInfo = new ParentTableInfo
            {
                Id = tableId,
                Name = tableVertex.Name,
                FullName = tableVertex.FullName,
                SchemaName = tableVertex.SchemaName,
                DataBaseName = tableVertex.DataBaseName
            };

            // 4. Create a document for each Column
            foreach (var columnVertex in dto.ColumnVertices)
            {
                string columnFullName = $"{tableVertex.FullName}.{columnVertex.Name}";
                if (columnKeys.TryGetValue(columnFullName, out var columnKey))
                {
                    string columnId = columnKey.Split('/')[1];
                    var columnDoc = new ColumnSearchDocument
                    {
                        Name = columnVertex.Name,
                        DataType = columnVertex.DataType,
                        Description = columnVertex.Description,
                        BusinessMeaning = columnVertex.BusinessMeaning, 
                        BusinessRole = columnVertex.BusinessRole,    
                        Sensitivity = columnVertex.Sensitivity,
                        Table = parentTableInfo,
                        CompanyId = companyId,
                        ConnectionId = connectionId
                    };
                    documentsToIndex.Add((columnId, columnDoc));
                }
                else
                {
                    _logger.LogWarning("Could not find key for column '{ColumnFullName}' during OpenSearch indexing.", columnFullName);
                }
            }

            // 5. Perform a single, efficient bulk index operation
            if (documentsToIndex.Any())
            {
                await BulkIndexDocumentsAsync("metadata_assets", documentsToIndex);
            }
        }

        /// <summary>
        /// Private helper method to perform the actual bulk request to OpenSearch.
        /// </summary>
        private async Task BulkIndexDocumentsAsync(string indexName, IEnumerable<(string Id, object Document)> documents)
        {
            _logger.LogInformation("Attempting to bulk index {Count} documents into index '{IndexName}'...", documents.Count(), indexName);

            var bulkRequest = new BulkRequest(indexName);
            bulkRequest.Operations = new List<IBulkOperation>();
            foreach (var (id, doc) in documents)
            {
                bulkRequest.Operations.Add(new BulkIndexOperation<object>(doc) { Id = id });
            }

            try
            {
                var response = await _client.BulkAsync(bulkRequest);

                if (!response.IsValid || response.Errors)
                {
                    _logger.LogError("Bulk indexing operation to '{IndexName}' failed or had errors.", indexName);
                    foreach (var itemWithError in response.ItemsWithErrors)
                    {
                        _logger.LogError("Failed to index document {DocumentId}: {ErrorReason}", itemWithError.Id, itemWithError.Error.Reason);
                    }
                    throw new InvalidOperationException($"Bulk indexing failed. See logs for details.");
                }

                _logger.LogInformation("Successfully bulk indexed {Count} documents into '{IndexName}'.", documents.Count(), indexName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An unexpected error occurred during bulk indexing to '{IndexName}'.", indexName);
                throw;
            }
        }

        /// <summary>
        /// Executes a search and transforms the raw OpenSearch response into the desired format.
        /// </summary>
        public async Task<SearchDataResult> SearchAsync(string indexName, string dslQuery)
        {
            if (string.IsNullOrWhiteSpace(dslQuery))
            {
                throw new ArgumentNullException(nameof(dslQuery), "DSL query cannot be empty.");
            }

            _logger.LogInformation("Executing DSL query on index '{IndexName}': {Query}", indexName, dslQuery);

            var response = await _client.LowLevel.SearchAsync<StringResponse>(indexName, dslQuery);

            if (!response.Success)
            {
                _logger.LogError("OpenSearch query failed. DebugInfo: {DebugInfo}", response.DebugInformation);
                throw new InvalidOperationException($"Failed to execute search query. Reason: {response.DebugInformation}");
            }

            // --- TRANSFORMATION LOGIC STARTS HERE ---
            return ParseOpenSearchResponse(response.Body);
        }

        private SearchDataResult ParseOpenSearchResponse(string jsonResponse)
        {
            var result = new SearchDataResult();
            var columnSet = new HashSet<string> { "_id", "_score" };

            using var doc = JsonDocument.Parse(jsonResponse);
            var root = doc.RootElement;

            if (!root.TryGetProperty("hits", out var hitsElement) || !hitsElement.TryGetProperty("hits", out var hitsArray))
            {
                return result;
            }

            if (hitsElement.TryGetProperty("total", out var totalElement) && totalElement.TryGetProperty("value", out var totalValue))
            {
                result.TotalHits = totalValue.GetInt64();
            }

            var hits = hitsArray.EnumerateArray().ToList();

            if (!hits.Any())
            {
                return result;
            }

            foreach (var hit in hits)
            {
                if (hit.TryGetProperty("_source", out var source))
                {
                    foreach (var prop in source.EnumerateObject())
                    {
                        columnSet.Add(prop.Name);
                    }
                }
            }
            result.Columns = columnSet.ToList();

            // Populate rows based on the discovered columns            
            foreach (var hit in hits)
            {
                var row = new List<object>();
                hit.TryGetProperty("_source", out var source);

                foreach (var column in result.Columns)
                {
                    object cellValue = null;
                    switch (column)
                    {
                        case "_id":
                            if (hit.TryGetProperty(column, out var id)) cellValue = id.GetString();
                            break;
                        case "_score":
                            if (hit.TryGetProperty(column, out var score)) cellValue = score.GetDouble();
                            break;
                        default:
                            if (source.ValueKind == JsonValueKind.Object && source.TryGetProperty(column, out var prop))
                            {
                                cellValue = GetValueFromJsonElement(prop);
                            }
                            break;
                    }
                    row.Add(cellValue);
                }
                result.Rows.Add(row);
            }

            return result;
        }

        private object GetValueFromJsonElement(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    return element.GetString();
                case JsonValueKind.Number:
                    return element.GetDouble(); // Or GetDecimal() if precision is critical
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                case JsonValueKind.Object:
                    // For nested objects, we can return them as a JSON string
                    // This is a simple way to represent complex nested data
                    return element.GetRawText();
                case JsonValueKind.Null:
                    return null;
                default:
                    return element.ToString();
            }
        }


    }


}
