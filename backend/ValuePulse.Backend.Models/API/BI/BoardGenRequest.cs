using System.Text.Json.Serialization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using ValuePulse.Backend.Models.API.BI;

namespace ValuePulse.Backend.Models.API.BI.Input
{
    /// <summary>
    /// Master DTO for creating/updating Boards from AI JSON.
    /// </summary>
    [ValidateNever]
    public class BoardGenRequest
    {

        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; } = "Active";

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("thread")]
        public string? Thread { get; set; }

        [JsonPropertyName("schedule")]
        public ScheduleInput? Schedule { get; set; }

        [JsonPropertyName("schedules")]
        public System.Collections.Generic.List<ScheduleInput>? Schedules { get; set; }

        [JsonPropertyName("widgets")]
        public List<WidgetGenDto> Widgets { get; set; } = new();

        [JsonPropertyName("sources")]
        public List<SourceGenDto> Sources { get; set; } = new();

        [JsonPropertyName("images")]
        public BoardImagesDto? Images { get; set; }

        [JsonPropertyName("filters")]
        public List<object>? Filters { get; set; }

        [JsonPropertyName("analysis")]
        public object? Analysis { get; set; }

        [JsonPropertyName("pages")]
        public List<BoardPage>? Pages { get; set; }

        [JsonPropertyName("palette")]
        public string? Palette { get; set; }

        /// <summary>What-if parameters (sliders) used by widgets in the browser.</summary>
        [JsonPropertyName("parameters")]
        public List<System.Text.Json.JsonElement>? Parameters { get; set; }

        /// <summary>Calculated fields written on the board: {id: "calc:…", name, formula, sql, kind (measure|dimension), semantic, format}.</summary>
        [JsonPropertyName("calculations")]
        public List<System.Text.Json.JsonElement>? Calculations { get; set; }

        /// <summary>Colours set for values (Edit colours): the value as shown -> hex. Every chart of the board follows them.</summary>
        [JsonPropertyName("valueColors")]
        public Dictionary<string, string>? ValueColors { get; set; }

        [JsonPropertyName("dataMode")]
        public string? DataMode { get; set; }

        [JsonPropertyName("globalFilterCandidates")]
        public List<GlobalFilterDefinition>? GlobalFilterCandidates { get; set; }

        [JsonPropertyName("semantics")]
        public List<DatasetReference>? Semantics { get; set; }
    }

    public class BoardImagesDto
    {
        [JsonPropertyName("light")]
        public string? Light { get; set; }

        [JsonPropertyName("dark")]
        public string? Dark { get; set; }
    }

    /// <summary>
    /// A Universal Widget Input.
    /// Matches JSON for KPI, Charts, Maps, and Tables.
    /// </summary>
    [ValidateNever]
    public class WidgetGenDto
    {
        [JsonPropertyName("id")]
        public object? Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        
        [JsonPropertyName("semantic")]
        public string? Semantic { get; set; } 

        [JsonPropertyName("grid")]
        public GridGenDto? Grid { get; set; }

        [JsonPropertyName("metrics")]
        [JsonConverter(typeof(MetricsInputJsonConverter))]
        public Metrics? Metrics { get; set; }

        [JsonPropertyName("series")]
        public List<SeriesGenDto>? Series { get; set; }

        [JsonPropertyName("layoutRole")]
        public string? LayoutRole { get; set; }

        [JsonPropertyName("insight")]
        public string? Insight { get; set; }

        [JsonPropertyName("dimensions")]
        public List<Dimension>? Dimensions { get; set; }

        [JsonPropertyName("measures")]
        public List<Measure>? Measures { get; set; }

        [JsonPropertyName("sources")]
        public List<SourceRecord>? Sources { get; set; }

        [JsonPropertyName("query")]
        public string Query { get; set; }

        [JsonPropertyName("queryTemplate")]
        public string QueryTemplate { get; set; }

        [JsonPropertyName("option")]
        public object? Option { get; set; }

        [JsonPropertyName("view")]
        public object View { get; set; }

        [JsonPropertyName("config")]
        public WidgetConfig? Config { get; set; }

        [JsonPropertyName("display")]
        public WidgetDisplay? Display { get; set; }

        /// <summary>Page (tab) id the widget is on.</summary>
        [JsonPropertyName("page")]
        public string? Page { get; set; }

        /// <summary>Plain-language change asked for this one widget ("make it monthly", "top 10 only").</summary>
        [JsonPropertyName("instruction")]
        public string? Instruction { get; set; }

        [JsonPropertyName("update")]
        public Update? Update { get; set; }
    }

    public class Update
    {
        [JsonPropertyName("query")]
        public bool Query { get; set; }
    }

    public class SeriesGenDto
    {
        [JsonPropertyName("id")]
        public object Id { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; }

        /// <summary>Picked by the owner (kept when the palette changes).</summary>
        [JsonPropertyName("custom")]
        public bool? Custom { get; set; }
    }

    public class GridGenDto
    {
        [JsonPropertyName("w")]
        public int W { get; set; }
        [JsonPropertyName("h")]
        public int H { get; set; }
        [JsonPropertyName("x")]
        public int X { get; set; }
        [JsonPropertyName("y")]
        public int Y { get; set; }
    }

    public class ScheduleInput
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }
        [JsonPropertyName("cron")]
        public string? Cron { get; set; }
        [JsonPropertyName("timezone")]
        public string? Timezone { get; set; }
        [JsonPropertyName("mode")]
        public string? Mode { get; set; }
        /// <summary>paused: keeps the schedule but nothing refreshes on its own</summary>
        [JsonPropertyName("paused")]
        public bool? Paused { get; set; }
    }

    public class SourceGenDto
    {
        [JsonPropertyName("from")]
        public string From { get; set; }

        [JsonPropertyName("entity")]
        [JsonConverter(typeof(StringOrNumberConverter))]
        public string Entity { get; set; }
    }

    public class StringOrNumberConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString(),
                JsonTokenType.Number => reader.GetInt64().ToString(),
                JsonTokenType.Null => null,
                _ => throw new JsonException($"Unexpected token type {reader.TokenType}")
            };
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value);
        }
    }
}