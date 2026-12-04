using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.API.Governance;

namespace ValuePulse.Backend.Models.API.BI
{
    public class BoardFull : BoardLight
    {
        [JsonPropertyName("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();

        [JsonPropertyName("thread")]
        public string? Thread { get; set; }

        [JsonPropertyName("schedule")]
        public Schedule? Schedule { get; set; }

        /// <summary>Every refresh schedule (each with its own paused flag); the single schedule is the older shape</summary>
        [JsonPropertyName("schedules")]
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }

        // Use the base class to allow for any type of widget.
        [JsonPropertyName("widgets")]
        public List<WidgetCommon>? Widgets { get; set; }

        /// <summary>What the dashboard analyst found in the data: headline, warnings (e.g. a feed change), findings.</summary>
        [JsonPropertyName("analysis")]
        public object? Analysis { get; set; }

        /// <summary>
        /// Pages (tabs) of the dashboard, in order. Empty = a single page. A widget belongs to the page in its
        /// <c>page</c> field; a widget without one belongs to the first page.
        /// </summary>
        [JsonPropertyName("pages")]
        public List<BoardPage>? Pages { get; set; }

        /// <summary>Chart palette id ("classic", "colorblind"); null = the default PulseBI palette.</summary>
        [JsonPropertyName("palette")]
        public string? Palette { get; set; }

        [JsonPropertyName("sources")]
        public List<SourceRecord>? Sources { get; set; }
        //public List<SourceRequest>? Sources { get; set; }

        [JsonPropertyName("semantics")]
        public List<DatasetReference>? Semantics { get; set; }

        [JsonPropertyName("filters")]
        public List<object>? Filters { get; set; }

        /// <summary>What-if parameters (sliders) the board's widgets use in the browser: {id, name, value, min, max, step, format}.</summary>
        [JsonPropertyName("parameters")]
        public List<System.Text.Json.JsonElement>? Parameters { get; set; }

        /// <summary>Calculated fields written on the board: {id: "calc:…", name, formula, sql, kind (measure|dimension), semantic, format}.</summary>
        [JsonPropertyName("calculations")]
        public List<System.Text.Json.JsonElement>? Calculations { get; set; }

        /// <summary>Colours set for values (Edit colours): the value as shown -> hex. Every chart of the board follows them.</summary>
        [JsonPropertyName("valueColors")]
        public Dictionary<string, string>? ValueColors { get; set; }

        /// <summary>live: widgets query the source when the board opens | extract: the board opens with the data saved at its
        /// last scheduled refresh (Tableau's live connection vs extract).</summary>
        [JsonPropertyName("dataMode")]
        public string? DataMode { get; set; }

        [JsonPropertyName("globalFilterCandidates")]
        public List<GlobalFilterDefinition>? GlobalFilterCandidates { get; set; }

        [JsonPropertyName("images")]
        public BoardImagesDto? Images { get; set; }



    }

    public class BoardPage
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }
    }

    public class DatasetReference
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }
        [JsonPropertyName("name")]// e.g., "Table/123" or "cte_source_1"
        public string Name { get; set; }
        [JsonPropertyName("type")]// e.g., "Global Sales" or "My Custom Query"
        public string Type { get; set; }    // "physical" or "virtual"
        [JsonPropertyName("dimensions")]
        public List<Dimension> Dimensions { get; set; }
        [JsonPropertyName("columns")]
        public List<Dimension> Columns { get; set; }
        [JsonPropertyName("measures")]
        public List<Measure> Measures { get; set; }
        [JsonPropertyName("source")]
        public SourceRecord Source { get; set; }
        /// <summary>The table has no rows: the editor greys it out and never picks it by default.</summary>
        [JsonPropertyName("empty")]
        public bool? Empty { get; set; }
    }
}
