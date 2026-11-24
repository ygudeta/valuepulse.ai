using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Semantic
{
    public class GraphTraverseResponseDto
    {
        [JsonPropertyName("nodes")]
        public List<DataNodeDto> Nodes { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<DataEdgeDto> Edges { get; set; } = new();

        [JsonPropertyName("pagination")]
        public GraphPaginationDto Pagination { get; set; }

        [JsonPropertyName("sourceConceptId")]
        public string SourceConceptId { get; set; }
    }

    public class DataNodeDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("conceptKey")]
        public string ConceptKey { get; set; }

        [JsonPropertyName("conceptType")]
        public string ConceptType { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("primaryKey")]
        public PrimaryKeyDto PrimaryKey { get; set; }

        [JsonPropertyName("attributes")]
        public Dictionary<string, object> Attributes { get; set; } = new();
    }

    public class PrimaryKeyDto
    {
        [JsonPropertyName("column")]
        public string Column { get; set; }

        [JsonPropertyName("value")]
        public object Value { get; set; }
    }

    public class DataEdgeDto
    {
        [JsonPropertyName("source")]
        public string Source { get; set; }

        [JsonPropertyName("target")]
        public string Target { get; set; }

        [JsonPropertyName("verb")]
        public string Verb { get; set; }

        [JsonPropertyName("fkColumn")]
        public string FkColumn { get; set; }

        [JsonPropertyName("fkValue")]
        public object FkValue { get; set; }
    }

    public class GraphPaginationDto
    {
        [JsonPropertyName("total")]
        public long Total { get; set; }

        [JsonPropertyName("returned")]
        public int Returned { get; set; }

        [JsonPropertyName("hasMore")]
        public bool HasMore { get; set; }

        [JsonPropertyName("limit")]
        public int Limit { get; set; }
    }
}
