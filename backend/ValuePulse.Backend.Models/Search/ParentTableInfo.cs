namespace ValuePulse.Backend.Models.Search
{
    namespace ValuePulse.Backend.Connectors.Search.Models
    {
        /// <summary>
        /// A nested object containing key information about the parent table of a column.
        /// </summary>
        public class ParentTableInfo
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string FullName { get; set; }
            public string SchemaName { get; set; }
            public string DataBaseName { get; set; }
        }
    }
    
}
