namespace ValuePulse.Backend.Models.Graph
{
    public class DatabaseHierarchy
    {
        public DatabaseVertex Database { get; set; }
        public List<SchemaHierarchy> Schemas { get; set; } = new();
    }

}
