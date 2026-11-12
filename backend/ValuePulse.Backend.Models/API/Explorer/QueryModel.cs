using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Explorer
{
    public class QueryModel
    {

        [JsonPropertyName("executedSql")]
        public string ExecutedSql { get; set; }

        [JsonPropertyName("input")]
        public string Input { get; set; }

        [JsonPropertyName("output")]
        public OutputModel Output { get; set; }

        [JsonPropertyName("statementId")]
        public string StatementId { get; set; }

        [JsonPropertyName("executionTimeMs")]
        public double ExecutionTimeMs { get; set; }

        [JsonPropertyName("startTimeUtc")]
        public DateTime StartTimeUtc { get; set; }

        [JsonPropertyName("endTimeUtc")]
        public DateTime EndTimeUtc { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("recommendedChartType")]
        public string RecommendedChartType { get; set; }

        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
       
    }

    public class OutputModel
    {
        [JsonPropertyName("columns")]
        public ColumnDataModel Columns { get; set; }

        [JsonPropertyName("rows")]
        public RowDataModel Rows { get; set; }
    }

    public class ColumnDataModel
    {
        [JsonPropertyName("total")]
        public int Total { get; set; }

        [JsonPropertyName("data")]
        public List<ColumnInfo> Data { get; set; }
    }

    public class ColumnInfo
    {
        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("kind")]
        public string Kind { get; set; } // "Metric", "Dimension", "Time"

        [JsonPropertyName("format")]
        public string Format { get; set; } // "Currency", "Percent", "Number", "Date"

        [JsonPropertyName("classification")]
        public string Classification { get; set; }
    }

    public class RowDataModel
    {
        [JsonPropertyName("total")]
        public string Total { get; set; }

        [JsonPropertyName("data")]
        public List<List<object>> Data { get; set; }
    }

}
