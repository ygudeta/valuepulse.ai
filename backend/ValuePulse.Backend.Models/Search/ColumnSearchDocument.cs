namespace ValuePulse.Backend.Models.Search
{
    namespace ValuePulse.Backend.Connectors.Search.Models
    {
        /// <summary>
        /// Represents a column asset in the OpenSearch index.
        /// </summary>
        public class ColumnSearchDocument : BaseSearchDocument
        {
            public ColumnSearchDocument() { AssetType = "column"; }

            public string Name { get; set; }
            public string DataType { get; set; }
            public string Description { get; set; }
            public string BusinessMeaning { get; set; }

            public string BusinessRole { get; set; }  
            public string Sensitivity { get; set; }   

            /// <summary>
            /// Contains parent table info. This will be mapped as a 'nested' object
            /// in OpenSearch to allow for complex queries.
            /// </summary>
            public ParentTableInfo Table { get; set; }
        }
    }
}
