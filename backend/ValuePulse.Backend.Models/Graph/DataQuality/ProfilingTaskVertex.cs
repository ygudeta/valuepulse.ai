using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents a task to generate a detailed profile for a data asset.
    /// This vertex is created during ingestion and processed asynchronously by a background worker.
    /// It decouples the potentially long-running profiling query from the main metadata sync.
    /// </summary>
    public class ProfilingTaskVertex : ArangoVertex
    {
        // --- Task Definition ---
        public string TargetTableId { get; set; } // The _id of the TableVertex to profile
        public string TargetTableFullName { get; set; }
        public string SqlDialect { get; set; }
        public string ProfilingSql { get; set; } // The generated SQL to execute

        [JsonPropertyName("triggeredByProfileId")] // Link back to the profile config
        public string TriggeredByProfileId { get; set; }

        // --- Execution & Status Tracking ---
        public string Status { get; set; } // "Pending", "Running", "Completed", "Failed"
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? LastAttemptedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string? ErrorMessage { get; set; }
        public int AttemptCount { get; set; } = 0;
 
 
    }
}
