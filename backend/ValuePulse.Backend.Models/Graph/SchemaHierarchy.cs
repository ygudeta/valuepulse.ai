namespace ValuePulse.Backend.Models.Graph
{
    public class SchemaHierarchy
    {
        public SchemaVertex Schema { get; set; }
        public List<TableHierarchy> Tables { get; set; } = new();
    }

}
