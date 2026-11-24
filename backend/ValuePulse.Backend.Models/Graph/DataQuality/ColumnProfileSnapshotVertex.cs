using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// An immutable, detailed statistical profile of a single column at a point in time.
    /// This is the core vertex for tracking data distribution, completeness, and quality trends.
    /// </summary>
    public class ColumnProfileSnapshotVertex : ArangoVertex
    {
        public DateTime ProfiledAt { get; set; }

        public string ColumnName { get; set; }

        public long TotalCount { get; set; }

        // Completeness & Cardinality
        public long? NullCount { get; set; }
        public double? NullPercentage { get; set; }
        public long? DistinctCount { get; set; }
        public double? Cardinality { get; set; } // DistinctCount / TotalRowCount

        // Numeric Stats
        public string? MinValue { get; set; }
        public string? MaxValue { get; set; }
        public double? AverageValue { get; set; }
        public double? StdDev { get; set; }
        public string? P25_Value { get; set; } // 25th percentile
        public string? P50_Value { get; set; } // Median
        public string? P75_Value { get; set; } // 75th percentile

        // Text Stats
        public double? AvgLength { get; set; }
        public int? MinLength { get; set; }
        public int? MaxLength { get; set; }

        // Stores a JSON representation of the top N most frequent values and their counts.
        public string? FrequentValuesJson { get; set; }

        public Dictionary<string, long> RuleMetrics { get; set; } = new Dictionary<string, long>();

        /// <summary>Optional correlation id shared with <see cref="QualityProfileRunVertex"/> for the same job execution.</summary>
        public string? ExecutionBatchId { get; set; }
    }


}
