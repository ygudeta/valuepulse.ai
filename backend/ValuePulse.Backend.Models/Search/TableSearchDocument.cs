namespace ValuePulse.Backend.Models.Search
{
    namespace ValuePulse.Backend.Connectors.Search.Models
    {
        /// <summary>
        /// Represents a table asset in the OpenSearch index.
        /// </summary>
        public class TableSearchDocument : BaseSearchDocument
        {
            public TableSearchDocument() { AssetType = "table"; }

            public string Name { get; set; }
            public string FullName { get; set; }
            public string Summary { get; set; }
            public string Icon { get; set; }
            public string Color { get; set; }
            public string SchemaName { get; set; }
            public string DataBaseName { get; set; }
            public long RowCount { get; set; }
        }
    }
}
