using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Query
{
    /// <summary>
    /// The top-level response object for a repository query.
    /// Based on Repositories.Query in models_02_01.d.ts.
    /// </summary>
    public class RepositoryQueryResponse
    {
        /// <summary>
        /// Contains the actual result of the query, which can be of various types.
        /// </summary>
        [JsonPropertyName("output")]
        public QueryResultTable Output { get; set; }
    }
}
