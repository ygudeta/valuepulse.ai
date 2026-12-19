using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{ 
    public class TableVertex : ArangoVertex
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string TableType { get; set; }
        public string DataBaseName { get; set; }
        public string? SchemaName { get; set; } 
        public string? FullName { get; set; }
        public string? Comment { get; set; }
        public long RowCount { get; set; }
        public bool HasSemantic { get; set; } = false;


        public string PipelineId { get; set; }
        public string PipelineState { get; set; }
        public DateTime? LastCommitTimestamp { get; set; }
        public long? LastCommitVersion { get; set; }

        public string SchemaHash { get; set; }

        /// <summary>Set when the nightly refresh no longer finds the table in the source; cleared if it comes back.</summary>
        public DateTime? RemovedAt { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; }

        [JsonPropertyName("friendlyName")]
        public string? FriendlyName { get; set; }

        /// <summary>
        /// What the warehouse catalog says about the table, as one line marked "From source" (description and tags; never
        /// owners or grants). Written by the catalog-details sync; PulseIQ reads it and cites it as from the source.
        /// </summary>
        [JsonPropertyName("sourceNote")]
        public string? SourceNote { get; set; }
    } 
}
