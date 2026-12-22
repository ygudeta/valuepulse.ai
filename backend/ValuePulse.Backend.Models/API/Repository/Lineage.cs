using System;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// Represents the C# equivalent of TypeData.Lineage.
    /// It holds the base repository item and its upstream sources and downstream targets.
    /// </summary>
    public class Lineage
    {
        [JsonPropertyName("base")]
        public RepositoryBase Base { get; set; }

        [JsonPropertyName("sources")]
        public List<RepositoryBase> Sources { get; set; } = new();

        [JsonPropertyName("targets")]
        public List<RepositoryBase> Targets { get; set; } = new();

        /// <summary>Column-level lineage of the base table, as reported by the source system.</summary>
        [JsonPropertyName("columns")]
        public List<ColumnFlow> Columns { get; set; } = new();

        /// <summary>When the lineage was last checked against the source system.</summary>
        [JsonPropertyName("refreshedAt")]
        public DateTime? RefreshedAt { get; set; }

        /// <summary>True when the source system could not be read for lineage; empty lists then do not mean "no lineage".</summary>
        [JsonPropertyName("unavailable")]
        public bool? Unavailable { get; set; }
    }

    /// <summary>One column feeding another: upstream when it feeds the base table, downstream when the base feeds it.</summary>
    public class ColumnFlow
    {
        [JsonPropertyName("direction")] public string Direction { get; set; } = "";
        [JsonPropertyName("sourceTable")] public string SourceTable { get; set; } = "";
        [JsonPropertyName("sourceColumn")] public string SourceColumn { get; set; } = "";
        [JsonPropertyName("targetTable")] public string TargetTable { get; set; } = "";
        [JsonPropertyName("targetColumn")] public string TargetColumn { get; set; } = "";
        [JsonPropertyName("entityType")] public string? EntityType { get; set; }
        [JsonPropertyName("lastSeen")] public string? LastSeen { get; set; }
    }

   

}
