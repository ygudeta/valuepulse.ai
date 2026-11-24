using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Semantic
{
    public class ConceptDetailDto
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

        [JsonPropertyName("color")]
        public string Color { get; set; }

        [JsonPropertyName("symbol")]
        public string Symbol { get; set; }

        [JsonPropertyName("subClassOf")]
        public List<string> SubClassOf { get; set; } = new();

        [JsonPropertyName("mappedTables")]
        public List<TableSummaryDto> MappedTables { get; set; } = new();

        [JsonPropertyName("datatypeProperties")]
        public List<DatatypePropertyDetailDto> DatatypeProperties { get; set; } = new();

        [JsonPropertyName("outgoingRelationships")]
        public List<RelationshipDetailDto> OutgoingRelationships { get; set; } = new();

        [JsonPropertyName("incomingRelationships")]
        public List<RelationshipDetailDto> IncomingRelationships { get; set; } = new();

        [JsonPropertyName("constraints")]
        public List<ConstraintDetailDto> Constraints { get; set; } = new();

        [JsonPropertyName("sampleData")]
        public List<Dictionary<string, object>> SampleData { get; set; } = new();
    }

    public class TableSummaryDto
    {
        [JsonPropertyName("tableId")]
        public string TableId { get; set; }

        [JsonPropertyName("tableName")]
        public string TableName { get; set; }

        [JsonPropertyName("schema")]
        public string Schema { get; set; }

        [JsonPropertyName("database")]
        public string Database { get; set; }

        [JsonPropertyName("columnCount")]
        public int ColumnCount { get; set; }

        [JsonPropertyName("estimatedRows")]
        public long? EstimatedRows { get; set; }
    }

    public class DatatypePropertyDetailDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("iri")]
        public string Iri { get; set; }

        [JsonPropertyName("dataType")]
        public string DataType { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }
    }

    public class RelationshipDetailDto
    {
        [JsonPropertyName("verb")]
        public string Verb { get; set; }

        [JsonPropertyName("targetConcept")]
        public string TargetConcept { get; set; }

        [JsonPropertyName("targetConceptId")]
        public string TargetConceptId { get; set; }

        [JsonPropertyName("cardinality")]
        public string Cardinality { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }
    }

    public class ConstraintDetailDto
    {
        [JsonPropertyName("property")]
        public string Property { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("value")]
        public string Value { get; set; }

        [JsonPropertyName("severity")]
        public string Severity { get; set; }
    }
}
