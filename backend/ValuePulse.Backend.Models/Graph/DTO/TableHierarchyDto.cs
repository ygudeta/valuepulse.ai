using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.Graph.DTO
{
    public class TableHierarchyDto
    {
        [JsonPropertyName("Database")]
        public DatabaseVertex Database { get; set; }

        [JsonPropertyName("Schema")]
        public SchemaVertex Schema { get; set; }

        [JsonPropertyName("Table")]
        public TableVertex Table { get; set; }
    }

}
