using System.Text.Json.Serialization;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// The basis of an answer in business words: the metric ("Booking revenue"), how it is computed, what each row is,
    /// the assumptions a reader should know, and coverage (how many of the entity appear out of how many exist).
    /// </summary>
    /// <summary>The main measure's key figures over the full answer.</summary>
    public class AnswerFigures
    {
        public string Measure { get; set; } = "";
        /// <summary>number | currency | percent (a 0..1 share) | percent100</summary>
        public string Format { get; set; } = "number";
        public long Rows { get; set; }
        public double? Total { get; set; }
        public double? Average { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public string? MinLabel { get; set; }
        public string? MaxLabel { get; set; }
        /// <summary>Share of the total held by the 5 largest rows (0..1).</summary>
        public double? Top5Share { get; set; }
    }

    public class AnswerBasis
    {
        [JsonPropertyName("metric")] public string? Metric { get; set; }
        [JsonPropertyName("measure")] public string? Measure { get; set; }
        [JsonPropertyName("entity")] public string? Entity { get; set; }
        [JsonPropertyName("assumptions")] public List<string> Assumptions { get; set; } = new();
        [JsonPropertyName("coverage_sql")] public string? CoverageSql { get; set; }
        /// <summary>What an entity needs to appear in the answer, e.g. "airports with departing flights that have bookings".</summary>
        [JsonPropertyName("appears_when")] public string? AppearsWhen { get; set; }
        /// <summary>Rows in the answer.</summary>
        [JsonPropertyName("shown")] public int? Shown { get; set; }
        /// <summary>How many of the entity exist (from the coverage query).</summary>
        [JsonPropertyName("total")] public long? Total { get; set; }
        /// <summary>Key figures of the main measure over the FULL result, computed in the warehouse (tiles above the answer).</summary>
        [JsonIgnore] public AnswerFigures? Figures { get; set; }
        /// <summary>Totals / ranges of the numeric columns over ALL result rows (for the summary of a long result).</summary>
        [JsonIgnore] public string? ResultStats { get; set; }
        /// <summary>True when the row limit cut the result.</summary>
        [JsonPropertyName("truncated")] public bool Truncated { get; set; }

        /// <summary>One plain paragraph for prompts that write about the result.</summary>
        /// <param name="shownBesideChart">True when the UI shows the basis next to the chart (the summary must not repeat it).</param>
        public string Describe(bool shownBesideChart = false)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Metric)) parts.Add($"Metric: {Metric}" + (string.IsNullOrWhiteSpace(Measure) ? "" : $" ({Measure})"));
            if (!string.IsNullOrWhiteSpace(Entity)) parts.Add($"One row per {Entity}");
            if (Shown != null)
                parts.Add(Truncated
                    ? $"The result was cut at {Shown} rows (row limit)"
                    : $"The result is complete: {Shown} rows" + (Total != null ? $" of {Total} {Entity ?? "items"} that exist" : "")
                      + (!string.IsNullOrWhiteSpace(AppearsWhen) && Total != null && Shown < Total ? $" (only {AppearsWhen} appear)" : ""));
            if (shownBesideChart)
            {
                parts.Add("The data JSON lists only the first (and last) rows of the result; the reader sees all of them. Talk about the leaders, the laggards and the full count (e.g. 'of 305 routes'); never about 'the top 40' or 'the rows shown'");
                parts.Add("The reader already sees the metric definition, coverage and assumptions next to the chart: do not repeat them");
            }
            if (Assumptions.Count > 0) parts.Add("Assumptions: " + string.Join("; ", Assumptions));
            if (!string.IsNullOrWhiteSpace(ResultStats)) parts.Add(ResultStats);
            return string.Join(". ", parts);
        }
    }
}
