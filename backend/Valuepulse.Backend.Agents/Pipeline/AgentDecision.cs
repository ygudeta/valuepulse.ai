
using System.Text.Json.Serialization;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// Represents the output of the PlannerAgent in a ReAct cycle.
    /// Contains the reasoning (thought) and the single next step (action).
    /// </summary>
    public class AgentDecision
    {
        [JsonPropertyName("thought")]
        public string Thought { get; set; }

        [JsonPropertyName("action")]
        public ActionStep Action { get; set; }
    }

    public class ActionStep
    {
        [JsonPropertyName("tool_name")]
        public string ToolName { get; set; }

        [JsonPropertyName("parameters")]
        public Dictionary<string, object> Parameters { get; set; } = new Dictionary<string, object>();
    }
}
