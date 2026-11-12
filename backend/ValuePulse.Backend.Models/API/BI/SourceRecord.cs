using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    // Represents a record with a specified source.
    public class SourceRecord : Record
    {
        [JsonPropertyName("from")]
        public string From { get; set; }
    }
}
