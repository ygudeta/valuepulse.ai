using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.API.Hubs.Model
{
    /// <summary>
    /// Represents the root payload for the reasoning/thought stream sent to the UI.
    /// </summary>
    public class ReasoningEvent
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "thought";

        // Note: Preserving the exact spelling 'referenece' from your JSON payload 
        // while keeping the C# property named correctly.
        [JsonPropertyName("referenece")]
        public string Reference { get; set; }

        [JsonPropertyName("steps")]
        public List<ReasoningStep> Steps { get; set; } = new List<ReasoningStep>();
    }

    /// <summary>
    /// Represents a primary step in the agent's reasoning process.
    /// </summary>
    public class ReasoningStep
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("flag")]
        public string Flag { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; } // e.g., "success", "working", "info"

        [JsonPropertyName("style")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Style { get; set; } // e.g., "disc", "decimal"

        [JsonPropertyName("created")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTime? Created { get; set; }

        [JsonPropertyName("html")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Html { get; set; }

        [JsonPropertyName("items")]
        public List<ReasoningItem> Items { get; set; } = new List<ReasoningItem>();

        /// <summary>The ontology path PulseIQ planned for the answer (drawn as a small graph under the step).</summary>
        [JsonPropertyName("graph")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ValuePulse.Backend.Models.API.Semantic.OntologyTracePreview Graph { get; set; }
    }

    /// <summary>
    /// Represents a sub-task or detail item within a reasoning step.
    /// </summary>
    public class ReasoningItem
    {
        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("flag")]
        public string Flag { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; } // e.g., "info", "success", "working"

        [JsonPropertyName("html")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Html { get; set; }
    }
}
