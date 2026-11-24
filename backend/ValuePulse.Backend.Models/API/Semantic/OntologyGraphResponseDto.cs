using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Semantic
{
    public class OntologyGraphResponseDto
    {
        [JsonPropertyName("domain")]
        public string Domain { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        [JsonPropertyName("concepts")]
        public List<OntologyGraphConceptDto> Concepts { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<OntologyGraphEdgeDto> Edges { get; set; } = new();
    }

    public class OntologyGraphConceptDto
    {
        [JsonPropertyName("key")]
        public string Key { get; set; }

        [JsonPropertyName("iri")]
        public string Iri { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("symbol")]
        public string Symbol { get; set; }

        [JsonPropertyName("color")]
        public string Color { get; set; }

        [JsonPropertyName("mappedTables")]
        public List<string> MappedTables { get; set; } = new();

        [JsonPropertyName("datatypeProperties")]
        public List<DatatypePropertyDto> DatatypeProperties { get; set; } = new();

        [JsonPropertyName("subClassOf")]
        public List<string> SubClassOf { get; set; } = new();

        [JsonPropertyName("attributeCount")]
        public int AttributeCount { get; set; }

        [JsonPropertyName("instanceCount")]
        public long? InstanceCount { get; set; }
    }

    public class DatatypePropertyDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("dataType")]
        public string DataType { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }
    }

    public class OntologyGraphEdgeDto
    {
        [JsonPropertyName("source")]
        public string Source { get; set; }

        [JsonPropertyName("target")]
        public string Target { get; set; }

        [JsonPropertyName("sourceName")]
        public string SourceName { get; set; }

        [JsonPropertyName("targetName")]
        public string TargetName { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("inverse")]
        public string Inverse { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        [JsonPropertyName("cardinality")]
        public string Cardinality { get; set; }
    }
}
