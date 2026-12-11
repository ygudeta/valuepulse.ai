using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// An actionable incident created ONLY when a DQExecution fails.
    /// This represents an "open ticket" that needs to be tracked, assigned, and resolved.
    /// </summary>
    public class DQViolationVertex : ArangoVertex
    {
        public string Title { get; set; } // e.g., "Uniqueness constraint violated on `users.email`"
        public string ViolationType { get; set; } // e.g., "Freshness", "Uniqueness", "SchemaDrift"
        public DateTime DetectedAt { get; set; }
        public DateTime? LastSeenAt { get; set; }
        public string Severity { get; set; } // e.g., "Critical", "Warning", "Info"
        public string Status { get; set; } // e.g., "Open", "Acknowledged", "Resolved"
        public string? ResolvedBy { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public string? ResolutionNotes { get; set; }

        /// <summary>Where it is: the table, column and rule (to list a person's issues without a graph walk).</summary>
        public string? TableId { get; set; }
        public string? Column { get; set; }
        public string? RuleKey { get; set; }

        /// <summary>Who looks after it (the profile owner by default; anyone can reassign).</summary>
        public long? OwnerId { get; set; }
        public string? OwnerName { get; set; }

        /// <summary>"Accepted": a known, expected failure; it stops counting against the table until this date.</summary>
        public DateTime? AcceptedUntil { get; set; }
        public string? AcceptReason { get; set; }
        public string? AcceptedBy { get; set; }
    }


}
