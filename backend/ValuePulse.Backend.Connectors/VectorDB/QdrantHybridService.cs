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
            int limit = 10)
        {
            var tenantFilter = BuildHybridTenantFilter(companyId);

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
            var resultWrapper = await response.Content.ReadFromJsonAsync<QueryResponse>(_jsonOptions);

            if (resultWrapper?.Result == null)
                return new List<ScoredPoint>();

            return resultWrapper.Result.Select(r => new ScoredPoint
            {
                Id = r.Id?.ToString(),
                Score = r.Score,
                Payload = r.Payload
            }).ToList();
        }

        /// <summary>
        /// Company 6: legacy Qdrant tenant 1 OR 6. Other companies: exact <paramref name="companyId"/>.
        /// </summary>
        private static object BuildHybridTenantFilter(long companyId)
        {
            if (companyId == VectorTenantFilter.LegacyDualSearchCompanyId)
            {
                return new
                {
                    must = new object[]
                    {
                        new
                        {
                            should = new[]
                            {
                                new { key = "tenantId", match = new { value = VectorTenantFilter.LegacyIndexedTenantId } },
                                new { key = "tenantId", match = new { value = VectorTenantFilter.LegacyDualSearchCompanyId } }
                            }
                        }
                    }
                };
            }

            return new
            {
                must = new object[]
                {
                    new { key = "tenantId", match = new { value = companyId } }
                }
            };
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