using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Security.Policy;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks; 
namespace ValuePulse.Backend.Connectors.Search
{
      
    public class NlpServiceClient
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<NlpServiceClient> _logger;

        // Configure the serializer to handle snake_case from Python
        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        };

        public NlpServiceClient(HttpClient httpClient, ILogger<NlpServiceClient> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        /// <summary>
        /// Triggers a background task to refresh the knowledge base for a given tenant.
        /// This is a fire-and-forget operation that returns immediately.
        /// </summary>
        /// <param name="tenantId">The ID of the tenant to refresh.</param>
        /// <param name="databaseId">Optional database ID if the refresh is for a specific source.</param>
        public async Task TriggerKnowledgeBaseRefreshAsync(string tenantId, string? databaseId = null)
        {
            var requestBody = new RefreshTriggerRequest
            {
                TenantId = tenantId,
                DatabaseId = databaseId
            };

            try
            {
                var response = await _httpClient.PostAsJsonAsync("v1/knowledge-base/refresh-trigger", requestBody, _jsonOptions);

                // Expects a 202 Accepted status. Throws for other error codes.
                response.EnsureSuccessStatusCode();

                _logger.LogInformation("Successfully triggered knowledge base refresh for tenant {TenantId}", tenantId);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Failed to trigger knowledge base refresh for tenant {TenantId}", tenantId);
                throw; // Re-throw to allow caller to handle the exception
            }
        }

        /// <summary>
        /// Parses a natural language query and returns a structured response.
        /// </summary>
        /// <param name="tenantId">The ID of the tenant whose knowledge base should be used.</param>
        /// <param name="query">The natural language query from the user.</param>
        /// <returns>A StructuredNlpResponse object or null if parsing fails.</returns>
        public async Task<StructuredNlpResponse?> ParseQueryAsync(string tenantId, string query)
        {
            var requestBody = new NlpQueryRequest
            {
                TenantId = tenantId,
                Query = query
            };

            try
            {
                var response = await _httpClient.PostAsJsonAsync("v1/query/parse", requestBody, _jsonOptions);

                response.EnsureSuccessStatusCode();

                var parsedResponse = await response.Content.ReadFromJsonAsync<StructuredNlpResponse>(_jsonOptions);
                _logger.LogInformation("Successfully parsed query for tenant {TenantId}", tenantId);
                return parsedResponse;
            }
            catch (HttpRequestException ex)
            {
                // Log specific error details if the API provides them
                _logger.LogError(ex, "HTTP error while parsing query for tenant {TenantId}. Status: {StatusCode}", tenantId, ex.StatusCode);
                return null;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Failed to deserialize the NLP response for tenant {TenantId}", tenantId);
                return null;
            }
        }

        // ... inside the NlpServiceClient class ...

        /// <summary>
        /// Parses a natural language query using a list of candidate tables as context to improve accuracy.
        /// </summary>
        /// <param name="request">The augmented request containing the query and candidate entities.</param>
        /// <returns>A StructuredNlpResponse object or null if parsing fails.</returns>
        public async Task<StructuredNlpResponse?> ParseAugmentedQueryAsync(NlpAugmentedQueryRequest request)
        {
            try
            {
                // IMPORTANT: This points to a NEW endpoint you will need to create in your Python API.
                //var response = await _httpClient.PostAsJsonAsync("v1/query/parse-with-context", request, _jsonOptions);

                var response = await _httpClient.PostAsJsonAsync("v1/query/parse-with-context", request, _jsonOptions);
                var content = await response.Content.ReadAsStringAsync();
                _logger.LogInformation("API Response: {Content}", content);


                response.EnsureSuccessStatusCode();

                var parsedResponse = await response.Content.ReadFromJsonAsync<StructuredNlpResponse>(_jsonOptions);
                _logger.LogInformation("Successfully parsed augmented query for tenant {TenantId}", request.TenantId);
                return parsedResponse;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "HTTP error while parsing augmented query for tenant {TenantId}. Status: {StatusCode}", request.TenantId, ex.StatusCode);
                return null;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Failed to deserialize the augmented NLP response for tenant {TenantId}", request.TenantId);
                return null;
            }
        }
    }
}
