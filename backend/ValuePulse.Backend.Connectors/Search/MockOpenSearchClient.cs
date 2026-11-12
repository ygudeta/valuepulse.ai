using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Search
{
    /// <summary>
    /// Represents the structured data returned from a search query.
    /// </summary>
    public class SearchDataResult
    {
        public List<string> Columns { get; set; } = new();
        public List<List<object>> Rows { get; set; } = new();
        public long TotalHits { get; set; }
    }

    /// <summary>
    /// Defines the contract for a client that executes DSL queries against a search index.
    /// </summary>
    public interface ISearchClient
    {
        /// <summary>
        /// Executes a raw DSL query string against the search index.
        /// </summary>
        /// <param name="dslQuery">The JSON formatted DSL query (e.g., for OpenSearch).</param>
        /// <returns>The structured data result from the search engine.</returns>
        Task<SearchDataResult> SearchAsync(string dslQuery);
    }

    /// <summary>
    /// A mock implementation of ISearchClient for demonstration purposes.
    /// It logs the query it receives and returns fake data.
    /// </summary>
    public class MockOpenSearchClient : ISearchClient
    {
        private readonly ILogger<MockOpenSearchClient> _logger;

        public MockOpenSearchClient(ILogger<MockOpenSearchClient> logger)
        {
            _logger = logger;
        }

        public Task<SearchDataResult> SearchAsync(string dslQuery)
        {
            _logger.LogInformation("--- MOCK SEARCH CLIENT ---");
            _logger.LogInformation("Successfully received and would execute the following DSL query:");
            _logger.LogInformation("{dsl}", dslQuery);
            _logger.LogInformation("--------------------------");

            // Return some fake data that matches the expected structure.
            var result = new SearchDataResult
            {
                TotalHits = 2,
                Columns = new List<string> { "customer_id", "full_name", "total_revenue" },
                Rows = new List<List<object>>
                {
                    new List<object> { 101, "John Doe", 1500.75 },
                    new List<object> { 102, "Jane Smith", 2250.50 }
                }
            };

            return Task.FromResult(result);
        }
    }
}
