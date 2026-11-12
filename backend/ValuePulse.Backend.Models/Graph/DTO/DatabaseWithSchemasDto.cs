namespace ValuePulse.Backend.Models.Graph.DTO
{
    public class DatabaseWithSchemasDto
    {
        public DatabaseVertex Database { get; set; }
        public List<SchemaWithTablesDto> Schemas { get; set; } = new();
    }


}
