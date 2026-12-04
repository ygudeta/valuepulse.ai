using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// Represents the full, detailed data quality profile for a data asset,
    /// corresponding to 'TypeData.QualityProfile' in TypeScript.
    /// </summary>
    public class QualityProfile : DataCommon
    {
        [JsonPropertyName("created")]
        public DateTime? Created { get; set; }

        [JsonPropertyName("owner")]
        public UserLight? Owner { get; set; } // Placeholder for user info

        [JsonPropertyName("repository")]
        public RepositoryInfo? Repository { get; set; }

        [JsonPropertyName("aggregated")]
        public AggregatedResult? Aggregated { get; set; }

        [JsonPropertyName("checks")]
        public List<QualityCheck>? Checks { get; set; } = new();

        [JsonPropertyName("schedule")]
        public Schedule? Schedule { get; set; }

        [JsonPropertyName("schedules")]
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }
    }

    public class ArangoQualityProfileRunDto
    {
        public QualityProfileRunVertex ProfileRun { get; set; } = null!;
        public List<ArangoRuleDto> Rules { get; set; } = new();
        public ArangoTableDto? Table { get; set; }
    }

    public class ArangoRuleDto
    {
        public string Key { get; set; } = null!;
        public string Id { get; set; } = null!;
        public string Name { get; set; } = null!;
        public string Description { get; set; } = null!;
        public List<ArangoColumnDto> Columns { get; set; } = new();
    }

    public class ArangoColumnDto
    {
        public string Id { get; set; } = null!;
        public string Name { get; set; } = null!;
        public string DataType { get; set; } = null!;
        public ColumnProfileSnapshotVertex? Snapshot { get; set; }
    }

    public class ArangoTableDto
    {
        public string Id { get; set; } = null!;
        public string Name { get; set; } = null!;
        public string FullName { get; set; } = null!;
        public long RowCount { get; set; }
    }



}
