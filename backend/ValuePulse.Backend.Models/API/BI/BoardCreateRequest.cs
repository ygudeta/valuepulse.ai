using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.BI
{


    /// <summary>
    /// Payload for creating a new board.
    /// Route: POST /bi
    /// </summary>
    public class BoardCreateRequest
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("status")]
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public FlagsEntityStatus Status { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        /// <summary>
        /// ID of thread, if available.
        /// </summary>
        [JsonPropertyName("thread")]
        public string? Thread { get; set; }

        [JsonPropertyName("schedule")]
        public Schedule? Schedule { get; set; }

        [JsonPropertyName("sources")]
        public List<SourceInputDto> Sources { get; set; } = new();

        [JsonPropertyName("widgets")]
        public List<WidgetInputDto> Widgets { get; set; } = new();
    }
    public class SourceInputDto
    {
        [JsonPropertyName("from")]
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public SourceFrom From { get; set; }

        /// <summary>
        /// ID of corresponding source entity.
        /// </summary>
        [JsonPropertyName("entity")]
        public string Entity { get; set; }
    }

    public class WidgetInputDto
    {
        [JsonPropertyName("id")]
        public object Id { get; set; } // TypeApp.Scalar

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("type")]
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public FlagsDashboards Type { get; set; }

        [JsonPropertyName("grid")]
        public GridPosition Grid { get; set; }

        [JsonPropertyName("metrics")]
        public MetricsInputDto? Metrics { get; set; }

        [JsonPropertyName("series")]
        public List<SeriesInputDto>? Series { get; set; }
    }

    public class MetricsInputDto
    {
        [JsonPropertyName("x")]
        public List<SemanticRefDto>? X { get; set; }

        [JsonPropertyName("y")]
        public List<SemanticRefDto>? Y { get; set; }

        [JsonPropertyName("single")]
        public List<SemanticRefDto>? Single { get; set; }
    }

    public class SemanticRefDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("flag")]
        public string Flag { get; set; }
    }

    public class SeriesInputDto
    {
        [JsonPropertyName("id")]
        public object Id { get; set; }  

        [JsonPropertyName("color")]
        public string? Color { get; set; }
    }
}