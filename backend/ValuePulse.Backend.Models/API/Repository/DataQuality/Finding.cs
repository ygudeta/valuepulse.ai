using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// A simple key-value pair for additional findings during profiling.
    /// </summary>
    public class Finding
    {
        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("value")]
        public object Value { get; set; }
    }


}
