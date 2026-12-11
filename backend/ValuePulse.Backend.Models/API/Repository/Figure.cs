using System.Text.Json.Serialization;
using Scalar = System.Object;

namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// Represents the 'figure' object within RepositoryBase
    /// </summary>
    public class Figure
    {
        [JsonPropertyName("label")]
        public FigureType Label { get; set; }

        [JsonPropertyName("value")]
        public Scalar Value { get; set; } = 0;
    }

}
