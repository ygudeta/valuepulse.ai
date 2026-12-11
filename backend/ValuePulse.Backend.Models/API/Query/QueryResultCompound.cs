using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Query
{
    /// <summary>
    /// An abstract base class for different types of query results (e.g., table, file, etc.).
    /// This allows for polymorphism to handle the QueryResultCompound union from types_02.d.ts.
    /// </summary>
    public abstract class QueryResultCompound
    {
        /// <summary>
        /// A discriminator property to help clients identify the type of result.
        /// </summary>
        [JsonPropertyName("type")]
        public string Type { get; protected set; }
        
    }
}
