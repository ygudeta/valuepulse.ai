using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Query
{
    /// <summary>
    /// Represents a single column's metadata in a query result table.
    /// </summary>
    public class QueryResultColumn
    {
        /// <summary>
        /// The data type of the column.
        /// </summary>
        /// <example>"varchar"</example>
        [JsonPropertyName("type")]
        public string Type { get; set; }

        /// <summary>
        /// The name of the column.
        /// </summary>
        /// <example>"campaign_name"</example>
        [JsonPropertyName("name")]
        public string Name { get; set; }
    }
}
