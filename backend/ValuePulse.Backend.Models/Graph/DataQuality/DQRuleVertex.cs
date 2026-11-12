// ValuePulse.Backend.Models.Graph.DataQuality.DQRuleVertex.cs

using ValuePulse.Backend.Models.Graph.Base; // Assuming ArangoVertex is here
using System.Collections.Generic; // For Dictionary

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents a specific, configured data quality rule applied to a target (table or column).
    /// </summary>
    public class DQRuleVertex : ArangoVertex
    {
        /// <summary>
        /// The ID of the rule definition from repository.definition.rules.json (e.g., "completeness", "conformity").
        /// </summary>
        public string RuleDefinitionId { get; set; }

        /// <summary>
        /// The type of asset the rule is applied to ("Column" or "Table").
        /// </summary>
        public string TargetType { get; set; }

        /// <summary>
        /// The name of the target asset (e.g., column name like "email", or table name).
        /// </summary>
        public string TargetName { get; set; }

        /// <summary>
        /// A human-readable description for this specific rule instance.
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// Stores the user-configured or AI-suggested conditions for this rule instance.
        /// Example: "{ ""nullCheck"": ""enabled"", ""maxMissing"": 5 }" for completeness.
        /// </summary>
        public string ConfiguredConditionsJson { get; set; }

        /// <summary>
        /// Indicates if this rule instance is currently active.
        /// </summary>
        public bool IsEnabled { get; set; }

        public string Color { get; set; }

        /// <summary>"blocking" (the data should not be used while it fails) or "warning" (default).</summary>
        public string? Severity { get; set; }

        /// <summary>The key of this rule's open issue (DQViolation), if it is failing; cleared when it passes again.</summary>
        public string? OpenViolationKey { get; set; }

        /// <summary>Key of a rule's failing-row count in a snapshot's RuleMetrics (computed in the profiling query).</summary>
        public string MetricKey(string kind) => $"r{Key}_{kind}";
    }
}