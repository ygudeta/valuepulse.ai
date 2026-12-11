using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ValuePulse.Backend.Connectors.VectorDB
{
    public class QdrantHybridService
    {
        private readonly ILogger<QdrantHybridService> _logger;
        private readonly HttpClient _httpClient;
        private readonly string _collectionName;
        private readonly JsonSerializerOptions _jsonOptions;

        public QdrantHybridService(IOptions<QdrantOptions> options, IHttpClientFactory httpClientFactory, ILoggerFactory? loggerFactory = null)
        {
            var config = options.Value;
            _collectionName = config.CollectionName;

            _logger = loggerFactory != null
                ? loggerFactory.CreateLogger<QdrantHybridService>()
                : NullLogger<QdrantHybridService>.Instance;

            var schema = config.Https ? "https" : "http";
            var baseUrl = $"{schema}://{config.Host}:{config.Port}";

            _httpClient = httpClientFactory.CreateClient("QdrantHybridClient");
            _httpClient.BaseAddress = new Uri(baseUrl);
            _httpClient.Timeout = config.Timeout;

            if (!string.IsNullOrEmpty(config.ApiKey))
            {
                _httpClient.DefaultRequestHeaders.Add("api-key", config.ApiKey);
            }

            _jsonOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            };
        }

        /// <summary>
        /// Executes a "Google-Style" Hybrid Search using Reciprocal Rank Fusion (RRF).
        /// Combines Semantic Search (Dense) and Keyword Search (Sparse).
        /// </summary>
       public async Task<List<ScoredPoint>> ExecuteHybridSearchAsync(
            float[] denseVector,
            UniversalSparseVector sparseVector,
            long companyId,
            int limit = 10,
            IReadOnlyCollection<string>? types = null)
        {
            var tenantFilter = BuildHybridTenantFilter(companyId, types);

            // 2. Build Query API Request (CORRECT SYNTAX)
            // Note: Query API uses "query" for the vector data and "using" for the vector name.
            var requestBody = new
            {
                prefetch = new object[]
                {
                    // Clause A: Dense Vector
                    new
                    {
                        @using = "", // Target default dense vector
                        query = denseVector, // The vector itself is the query
                        filter = tenantFilter,
                        limit = limit * 2
                    },
                    // Clause B: Sparse Vector
                    new
                    {
                        @using = "sparse", // Target named vector "sparse"
                        query = new
                        {
                            indices = sparseVector?.Indices ?? Array.Empty<uint>(),
                            values = sparseVector?.Values ?? Array.Empty<float>()
                        },
                        filter = tenantFilter,
                        limit = limit * 2
                    }
                },
                
                // RRF Fusion
                query = new
                {
                    fusion = "rrf"
                },

                limit = limit,
                with_payload = true
            };

            // 3. Execute
            var response = await _httpClient.PostAsJsonAsync($"/collections/{_collectionName}/points/query", requestBody, _jsonOptions);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                _logger.LogError($"Hybrid Search Failed: {response.StatusCode} - {errorBody}");
                return new List<ScoredPoint>();
            }

            // 4. Parse (Use Public DTOs)
            // the Query API answers {"result": {"points": [...]}}; older search endpoints {"result": [...]}
            using var json = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            if (!json.RootElement.TryGetProperty("result", out var result)) return new List<ScoredPoint>();
            var points = result.ValueKind == System.Text.Json.JsonValueKind.Object && result.TryGetProperty("points", out var p) ? p : result;
            if (points.ValueKind != System.Text.Json.JsonValueKind.Array) return new List<ScoredPoint>();
            var list = points.Deserialize<List<QueryPoint>>(_jsonOptions) ?? new List<QueryPoint>();

            return list.Select(r => new ScoredPoint
            {
                Id = r.Id?.ToString(),
                Score = r.Score,
                Payload = r.Payload
            }).ToList();
        }

        /// <summary>Exactly this company's points (and, when given, only these document types).</summary>
        private static object BuildHybridTenantFilter(long companyId, IReadOnlyCollection<string>? types = null)
        {
            var must = new List<object> { new { key = "tenantId", match = new { value = companyId } } };
            if (types is { Count: > 0 })
                must.Add(new { should = types.Select(t => (object)new { key = "type", match = new { value = t } }).ToArray() });
            return new { must = must.ToArray() };
        }
    }

    // FIX: Changed from internal to public to ensure System.Text.Json can deserialize correctly
    public class QueryResponse
    {
        public List<QueryPoint> Result { get; set; }
    }

    public class QueryPoint
    {
        public object Id { get; set; }
        public float Score { get; set; }
        public Dictionary<string, object> Payload { get; set; }
    }
}