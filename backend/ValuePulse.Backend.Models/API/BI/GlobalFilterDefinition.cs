using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    public class GlobalFilterDefinition
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("semanticTarget")]
        public SemanticTarget SemanticTarget { get; set; }

        /// <summary>
        /// Page (tab) the filter belongs to: only that page's widgets are filtered by it. Null = every page.
        /// The planner gives a page name; on the board it is the page id.
        /// </summary>
        [JsonPropertyName("page")]
        public string? Page { get; set; }
    }

    public class SemanticTarget
    {
        [JsonPropertyName("tableId")]
        public string TableId { get; set; }

        [JsonPropertyName("tableName")]
        public string TableName { get; set; }

        [JsonPropertyName("columnName")]
        public string ColumnName { get; set; }

        [JsonPropertyName("dataType")]
        public string DataType { get; set; } // "string", "number", "date"
    }
}