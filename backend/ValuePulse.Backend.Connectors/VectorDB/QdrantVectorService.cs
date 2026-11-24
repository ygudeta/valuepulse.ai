using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Connectors.VectorDB
{
    public class QdrantOptions
    {
        public string Host { get; set; }
        public int Port { get; set; } = 6333;
        public string CollectionName { get; set; }
        public string ApiKey { get; set; }
        public bool Https { get; set; } = false;
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
    }

    // --- LOCAL REPLACEMENTS FOR SDK TYPES (To maintain signature compatibility) ---

    // -----------------------------------------------------------------------------

    public class QdrantVectorService
    {
        private readonly ILogger<QdrantVectorService> _logger;
        private readonly HttpClient _httpClient;
        private readonly string _collectionName;
        private readonly JsonSerializerOptions _jsonOptions;

        public QdrantVectorService(IOptions<QdrantOptions> options, IHttpClientFactory httpClientFactory, ILoggerFactory? loggerFactory = null)
        {
            var config = options.Value;
            _collectionName = config.CollectionName;

            _logger = loggerFactory != null
                ? loggerFactory.CreateLogger<QdrantVectorService>()
                : NullLogger<QdrantVectorService>.Instance;

            // Configure HttpClient
            var schema = config.Https ? "https" : "http";
            var baseUrl = $"{schema}://{config.Host}:{config.Port}";

            _httpClient = httpClientFactory.CreateClient("QdrantClient");
            _httpClient.BaseAddress = new Uri(baseUrl);
            _httpClient.Timeout = config.Timeout;

            if (!string.IsNullOrEmpty(config.ApiKey))
            {
                _httpClient.DefaultRequestHeaders.Add("api-key", config.ApiKey);
            }

            // Configure JSON to match Qdrant REST expectations (camelCase, ignore nulls)
            _jsonOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Converters = { new JsonStringEnumConverter() } // For Distance enum
            };
        }

        // --- COLLECTION MANAGEMENT ---

        public async Task CreateHybridCollectionIfNotExistsAsync(string collectionName, ulong denseSize, Distance distance = Distance.Cosine)
        {
            // 1. Check if collection exists
            var checkResponse = await _httpClient.GetAsync($"/collections/{collectionName}");
            if (checkResponse.IsSuccessStatusCode)
            {
                return; // Exists
            }

            // 2. Create Collection with Hybrid Config
            var payload = new
            {
                vectors = new
                {
                    size = denseSize,
                    distance = distance
                },
                sparse_vectors = new Dictionary<string, object>
                {
                    {
                        "sparse", new
                        {
                            index = new { on_disk = true }
                        }
                    }
                }
            };

            var response = await _httpClient.PutAsJsonAsync($"/collections/{collectionName}", payload, _jsonOptions);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync();
                _logger.LogError($"Failed to create collection: {error}");
                throw new Exception($"Qdrant Create Collection failed: {error}");
            }

            _logger.LogInformation($"Created Hybrid Collection '{collectionName}' (Dense + Sparse).");
        }

        public async Task<List<ScoredPoint>> QueryByNumericTenantIdAsync(string collectionName, float[] queryVector, long tenantId, ulong limit = 3)
        {
            var filter = new Filter
            {
                Must = { new Condition { Field = new FieldCondition { Key = "tenantId", Match = new Match { Integer = tenantId } } } }
            };

            return await SearchUniversalAsync(collectionName, queryVector, filter, limit);
        }

        /// <summary>
        /// Searches table and column documents of one tenant, limited to the given tables (matched on the table's
        /// <c>full_name</c> or a column's <c>parent_full_name</c>), so every hit belongs to a table the caller can use.
        /// </summary>
        public async Task<List<ScoredPoint>> QueryTenantTablesAsync(
            string collectionName, float[] queryVector, long tenantId, IEnumerable<string> tableFullNames, ulong limit = 40)
        {
            var names = tableFullNames?.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>();
            var scope = new Filter();
            foreach (var n in names)
            {
                scope.Should.Add(new Condition { Field = new FieldCondition { Key = "full_name", Match = new Match { Keyword = n } } });
                scope.Should.Add(new Condition { Field = new FieldCondition { Key = "parent_full_name", Match = new Match { Keyword = n } } });
            }
            var filter = new Filter
            {
                Must = { new Condition { Field = new FieldCondition { Key = "tenantId", Match = new Match { Integer = tenantId } } } }
            };
            if (names.Count > 0) filter.Must.Add(new Condition { Filter = scope });
            return await SearchUniversalAsync(collectionName, queryVector, filter, limit);
        }

        public async Task UpsertMetadataEmbeddingAsync(string collectionName, List<(string Id, float[] Vector, Dictionary<string, object> Payload)> dataPoints)
        {
            if (dataPoints == null || !dataPoints.Any()) return;

            var points = dataPoints.Select(dp => new RestPoint
            {
                Id = GenerateDeterministicUuid(dp.Id),
                Vector = dp.Vector, // Implicit cast or object handling in RestPoint
                Payload = dp.Payload
            }).ToList();

            await UpsertPointsInternalAsync(collectionName, points);
        }

        /// <summary>
        /// Upserts a batch of Universal Documents (The Frontier Method).
        /// </summary>
        public async Task UpsertUniversalDocumentsAsync(string collectionName, List<UniversalSearchDocument> documents)
        {
            if (documents == null || documents.Count == 0) return;

            var points = new List<RestPoint>();

            foreach (var doc in documents)
            {
                var validUuid = GenerateDeterministicUuid(doc.Id);

                // 1. Prepare Named Vectors
                var vectorsMap = new Dictionary<string, object>();

                // Dense Vector (Default name is empty string in Qdrant, but via REST usually explicit or "default". 
                // The provided code used "" (empty string) for named vectors. 
                vectorsMap[""] = doc.DenseVector;

                // Sparse Vector
                if (doc.SparseVector != null)
                {
                    vectorsMap["sparse"] = new
                    {
                        indices = doc.SparseVector.Indices,
                        values = doc.SparseVector.Values
                    };
                }

                // 2. Prepare Payload
                var payload = new Dictionary<string, object>
                {
                    { "id_original", doc.Id },
                    { "type", doc.Type },
                    { "subtype", doc.SubType },
                    { "name", doc.Name },
                    { "description", doc.Description },
                    { "route", doc.Route },
                    { "owner", doc.Owner },
                    { "tenantId", doc.TenantId },
                    { "popularity", doc.PopularityScore },
                    { "certification", doc.CertificationLevel ?? "None" }
                };

                if (doc.AdditionalPayload != null)
                {
                    foreach (var kvp in doc.AdditionalPayload)
                    {
                        if (!payload.ContainsKey(kvp.Key))
                        {
                            payload[kvp.Key] = kvp.Value;
                        }
                    }
                }

                points.Add(new RestPoint
                {
                    Id = validUuid,
                    Vector = vectorsMap, // Pass the dictionary for named vectors
                    Payload = payload
                });
            }

            await UpsertPointsInternalAsync(collectionName, points);
        }

        private async Task UpsertPointsInternalAsync(string collectionName, List<RestPoint> points)
        {
            var wrapper = new { points = points };
            // wait=true ensures strong consistency for immediate read after write
            var response = await _httpClient.PutAsJsonAsync($"/collections/{collectionName}/points?wait=true", wrapper, _jsonOptions);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync();
                _logger.LogError($"Upsert failed: {error}");
                throw new Exception($"Qdrant Upsert failed: {error}");
            }
        }

        /// <summary>Deletes every point whose payload field equals the value (e.g. all chunks of one file).</summary>
        public async Task DeleteByPayloadAsync(string collectionName, string key, string value)
        {
            var body = new { filter = new { must = new object[] { new { key, match = new { value } } } } };
            var response = await _httpClient.PostAsJsonAsync($"/collections/{collectionName}/points/delete?wait=true", body, _jsonOptions);
            if (!response.IsSuccessStatusCode)
                _logger.LogWarning($"Qdrant delete by {key} failed: {await response.Content.ReadAsStringAsync()}");
        }

        // --- SEARCH METHODS ---

        public async Task<List<ScoredPoint>> SearchByTenantAsync(string collectionName, float[] queryVector, long tenantId, ulong limit = 5)
        {
            var filter = new Filter
            {
                Must = { new Condition { Field = new FieldCondition { Key = "tenantId", Match = new Match { Integer = tenantId } } } }
            };

            return await SearchUniversalAsync(collectionName, queryVector, filter, limit);
        }

        public async Task<List<ScoredPoint>> SearchUniversalAsync(string collectionName, float[] denseVector, Filter filter, ulong limit = 5)
        {
            var restFilter = MapToRestFilter(filter);

            // FIX: Set vector_name to null for default (unnamed) vectors.
            // Sending "" (empty string) causes "Format Error" in Qdrant for default collections.
            string? targetVectorName = "";

            // If you explicitly use named vectors (like "dense"), set it here. 
            // But for the default single-vector setup, it must be null.

            var request = new
            {
                vector = denseVector,
                vector_name = targetVectorName, // Null value will be ignored by JsonSerializer
                filter = restFilter,
                limit = limit,
                with_payload = true
            };

            var response = await _httpClient.PostAsJsonAsync($"/collections/{collectionName}/points/search", request, _jsonOptions);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync();
                _logger.LogError($"Search failed: {error}");
                return new List<ScoredPoint>();
            }

            var resultWrapper = await response.Content.ReadFromJsonAsync<RestSearchResponse>(_jsonOptions);

            return resultWrapper?.Result?.Select(r => new ScoredPoint
            {
                Id = r.Id?.ToString(),
                Score = r.Score,
                Payload = r.Payload
            }).ToList() ?? new List<ScoredPoint>();
        }
        // --- HELPERS ---

        // --- UPDATED HELPER IN QdrantVectorService.cs ---

        private Dictionary<string, object> MapToRestFilter(Filter filter)
        {
            if (filter == null) return null;

            // Check if empty
            if (!filter.Must.Any() && !filter.Should.Any() && !filter.MustNot.Any()) return null;

            var dict = new Dictionary<string, object>();

            if (filter.Must.Any())
            {
                var mapped = filter.Must.Select(MapCondition).Where(x => x != null).ToList();
                if (mapped.Any()) dict["must"] = mapped;
            }

            if (filter.Should.Any())
            {
                var mapped = filter.Should.Select(MapCondition).Where(x => x != null).ToList();
                if (mapped.Any()) dict["should"] = mapped;
            }

            if (filter.MustNot.Any())
            {
                var mapped = filter.MustNot.Select(MapCondition).Where(x => x != null).ToList();
                if (mapped.Any()) dict["must_not"] = mapped;
            }

            // If everything was filtered out (all nulls), return null to avoid sending empty filter object
            return dict.Count > 0 ? dict : null;
        }

        private object MapCondition(Condition cond)
        {
            // 1. Handle Nested Filter (Recursion)
            if (cond.Filter != null)
            {
                // FIX 1: Return the dictionary directly. 
                // DO NOT wrap it in "filter".
                // Correct JSON: { "should": [ ... ] }
                // Your Old JSON: { "filter": { "should": [ ... ] } }  <-- INVALID
                return MapToRestFilter(cond.Filter);
            }

            // 2. Handle Field Match
            if (cond.Field != null && cond.Field.Match != null)
            {
                var matchDict = new Dictionary<string, object>();

                // FIX 2: Use "value" for string/keyword matches.
                // Qdrant Docs: "match": { "value": "red" }
                if (!string.IsNullOrEmpty(cond.Field.Match.Keyword))
                    matchDict["value"] = cond.Field.Match.Keyword;
                else if (cond.Field.Match.Integer.HasValue)
                    matchDict["value"] = cond.Field.Match.Integer.Value;
                else if (cond.Field.Match.Boolean.HasValue)
                    matchDict["value"] = cond.Field.Match.Boolean.Value;
                else if (!string.IsNullOrEmpty(cond.Field.Match.Text))
                    matchDict["text"] = cond.Field.Match.Text;

                if (matchDict.Count == 0) return null;

                return new
                {
                    key = cond.Field.Key,
                    match = matchDict
                };
            }

            return null;
        }

        private string GenerateDeterministicUuid(string name)
        {
            Guid namespaceId = new Guid("f8b8f2c8-3e4b-4b0d-8b0d-8b0d8b0d8b0d");
            if (string.IsNullOrEmpty(name)) return Guid.Empty.ToString();

            byte[] namespaceBytes = namespaceId.ToByteArray();
            Array.Reverse(namespaceBytes, 0, 4);
            Array.Reverse(namespaceBytes, 4, 2);
            Array.Reverse(namespaceBytes, 6, 2);

            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            byte[] combinedBytes = new byte[namespaceBytes.Length + nameBytes.Length];
            Buffer.BlockCopy(namespaceBytes, 0, combinedBytes, 0, namespaceBytes.Length);
            Buffer.BlockCopy(nameBytes, 0, combinedBytes, namespaceBytes.Length, nameBytes.Length);

            using (var sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(combinedBytes);
                byte[] newGuidBytes = new byte[16];
                Array.Copy(hash, 0, newGuidBytes, 0, 16);

                newGuidBytes[7] = (byte)((newGuidBytes[7] & 0x0F) | (5 << 4));
                newGuidBytes[8] = (byte)((newGuidBytes[8] & 0x3F) | 0x80);

                Array.Reverse(newGuidBytes, 0, 4);
                Array.Reverse(newGuidBytes, 4, 2);
                Array.Reverse(newGuidBytes, 6, 2);

                return new Guid(newGuidBytes).ToString();
            }
        }

        public UniversalSparseVector GenerateSparseVector(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            var tokens = text.ToLowerInvariant()
                .Split(new[] { ' ', '.', '_', '-', '/', '@' }, StringSplitOptions.RemoveEmptyEntries);

            var vectorMap = new Dictionary<uint, float>();

            foreach (var token in tokens)
            {
                uint hash = CalculateMurmurHash3(token);

                if (vectorMap.ContainsKey(hash))
                    vectorMap[hash] += 1.0f;
                else
                    vectorMap[hash] = 1.0f;
            }

            return new UniversalSparseVector
            {
                Indices = vectorMap.Keys.ToArray(),
                Values = vectorMap.Values.ToArray()
            };
        }

        private uint CalculateMurmurHash3(string str)
        {
            uint hash = 0;
            byte[] bytes = Encoding.UTF8.GetBytes(str);
            foreach (byte b in bytes)
            {
                hash += b;
                hash += (hash << 10);
                hash ^= (hash >> 6);
            }
            hash += (hash << 3);
            hash ^= (hash >> 11);
            hash += (hash << 15);
            return hash;
        }

        // --- LEGACY/STATIC HELPERS ---
        // These are kept as pass-throughs or simplified versions to satisfy interfaces 
        // that might call static methods, though static usage is discouraged with DI.

        public static (string Id, float[] Vector, Dictionary<string, object> Payload) ConvertToQdrantPayload(
                       TableEmbeddingDto dto, string id, float[] embeddingVector, long tenantId)
        {
            // Logic copied from original for static compatibility
            var payload = new Dictionary<string, object>();
            payload["tenantId"] = tenantId;
            payload["table_name"] = dto.TableVertex.Name;
            payload["table_type"] = dto.TableVertex.Type;
            payload["database_name"] = dto.TableVertex.DataBaseName;
            if (!string.IsNullOrWhiteSpace(dto.TableVertex.SchemaName))
                payload["schema_name"] = dto.TableVertex.SchemaName;
            if (!string.IsNullOrWhiteSpace(dto.TableVertex.FullName))
                payload["full_name"] = dto.TableVertex.FullName;
            if (!string.IsNullOrWhiteSpace(dto.TableVertex.Icon))
                payload["icon"] = dto.TableVertex.Icon;
            if (!string.IsNullOrWhiteSpace(dto.TableVertex.Color))
                payload["color"] = dto.TableVertex.Color;

            // Simplified stats mapping
            if (dto.TableStatsVertex != null)
            {
                payload["estimated_rows"] = dto.TableStatsVertex.EstimatedRowCount ?? 0;
                payload["table_size_bytes"] = dto.TableStatsVertex.TableSizeInBytes ?? 0;
            }

            return (id, embeddingVector, payload);
        }


        public static TableEmbeddingDto ConvertPayloadToDto(Dictionary<string, object> rawPayload)
        {
            // 1. Sanitize to ensure we have native types (Long/String) instead of JsonElements
            var payload = ConvertMapFieldToDictionary(rawPayload);

            var tableVertex = new TableVertex
            {
                Name = payload.GetValueOrDefault("table_name")?.ToString(),
                Type = payload.GetValueOrDefault("table_type")?.ToString(),
                DataBaseName = payload.GetValueOrDefault("database_name")?.ToString(),
                SchemaName = payload.GetValueOrDefault("schema_name")?.ToString(),
                FullName = payload.GetValueOrDefault("full_name")?.ToString(),
                Icon = payload.GetValueOrDefault("icon")?.ToString(),
                Color = payload.GetValueOrDefault("color")?.ToString()
            };

            var tableStats = new TableStatsVertex();

            // Safe parsing helper
            long ParseLong(string key)
            {
                if (payload.TryGetValue(key, out var val) && val != null)
                {
                    try { return Convert.ToInt64(val); } catch { return 0; }
                }
                return 0;
            }

            tableStats.EstimatedRowCount = ParseLong("estimated_rows");
            tableStats.TableSizeInBytes = ParseLong("table_size_bytes");
            tableStats.LiveRowCount = ParseLong("live_rows");
            tableStats.DeadRowCount = ParseLong("dead_rows");

            if (payload.TryGetValue("last_activity_ts", out var lastActivityTsStr)
                && DateTime.TryParse(lastActivityTsStr?.ToString(), out var lastTs))
            {
                tableStats.LastActivityTimestamp = lastTs;
            }

            if (payload.TryGetValue("last_activity_desc", out var desc))
                tableStats.LastActivityDescription = desc?.ToString();

            var columnVertices = new List<ColumnVertex>();

            // Reconstruct column list from string
            if (payload.TryGetValue("columns", out var columnsStr) && columnsStr != null)
            {
                var colString = columnsStr.ToString();
                if (!string.IsNullOrWhiteSpace(colString))
                {
                    var columnNames = colString.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    foreach (var col in columnNames)
                    {
                        columnVertices.Add(new ColumnVertex { Name = col });
                    }
                }
            }

            // Restore PK flags
            long pkCount = ParseLong("primary_key_count");
            for (int i = 0; i < pkCount && i < columnVertices.Count; i++)
            {
                columnVertices[i].IsPrimaryKey = true;
            }

            // Restore FK flags
            long fkCount = ParseLong("foreign_key_count");
            for (int i = 0; i < fkCount && i < columnVertices.Count; i++)
            {
                columnVertices[i].IsForeignKey = true;
            }

            return new TableEmbeddingDto
            {
                TableVertex = tableVertex,
                TableStatsVertex = tableStats,
                ColumnVertices = columnVertices
            };
        }

        /// <summary>
        /// Converts the raw JSON payload (containing JsonElements) into native C# types 
        /// (string, long, double, bool, list) to match the behavior of the old gRPC MapField.
        /// </summary>
        public static Dictionary<string, object> ConvertMapFieldToDictionary(Dictionary<string, object> payload)
        {
            var result = new Dictionary<string, object>();
            if (payload == null) return result;

            foreach (var kvp in payload)
            {
                result[kvp.Key] = ConvertJsonElement(kvp.Value);
            }
            return result;
        }

        private static object ConvertJsonElement(object value)
        {
            // If it's already a native type, return it
            if (value == null) return null;
            if (value is not JsonElement element) return value;

            // Unwrap JsonElement based on its kind
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    return element.GetString();

                case JsonValueKind.Number:
                    // Try to parse as Long first (common in Qdrant), otherwise Double
                    if (element.TryGetInt64(out long l)) return l;
                    return element.GetDouble();

                case JsonValueKind.True:
                    return true;

                case JsonValueKind.False:
                    return false;

                case JsonValueKind.Null:
                    return null;

                case JsonValueKind.Array:
                    return element.EnumerateArray()
                                  .Select(x => ConvertJsonElement(x))
                                  .ToList();

                case JsonValueKind.Object:
                    return element.EnumerateObject()
                                  .ToDictionary(k => k.Name, v => ConvertJsonElement(v.Value));

                default:
                    return element.ToString();
            }
        }
    }

    // --- INTERNAL REST DTOs ---

    internal class RestPoint
    {
        public string Id { get; set; }
        // Vector can be float[] (dense) or Dictionary (named)
        public object Vector { get; set; }
        public Dictionary<string, object> Payload { get; set; }
    }

    internal class RestSearchResponse
    {
        public List<RestScoredPoint> Result { get; set; }
    }

    internal class RestScoredPoint
    {
        public object Id { get; set; } // Can be string(UUID) or int
        public float Score { get; set; }
        public Dictionary<string, object> Payload { get; set; }
    }

    // --- PUBLIC DTOs (Preserved from file) ---

    public class UniversalSearchDocument
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public string SubType { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Route { get; set; }
        public float[] DenseVector { get; set; }
        public UniversalSparseVector? SparseVector { get; set; }
        public long TenantId { get; set; }
        public string Owner { get; set; }
        public double PopularityScore { get; set; } = 1.0;
        public string CertificationLevel { get; set; }
        public Dictionary<string, object> AdditionalPayload { get; set; } = new();
    }

    public class UniversalSparseVector
    {
        public uint[] Indices { get; set; }
        public float[] Values { get; set; }
    }
}