
using System.Text.Json.Serialization;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// A standardized result object that includes a primary data payload,
    /// a natural language summary, and a list of suggested next actions.
    /// </summary>
    public class RichAgentResult
    {
        /// <summary>
        /// The main data output from the agent (e.g., a query result, an exploration summary).
        /// </summary>
        public object MainOutput { get; set; }

        /// <summary>
        /// A business-friendly, natural language summary of the MainOutput.
        /// </summary>
        public string Summary { get; set; }

        /// <summary>
        /// A list of suggested, clickable follow-up questions for the user.
        /// </summary>
        public List<string> Suggestions { get; set; } = new List<string>();

        public List<FormatCompoundBaseDto> ComplexSuggestions { get; set; } = new List<FormatCompoundBaseDto>();

        public bool IsDashboard { get; set; }


        public PendingAction FollowUpAction { get; set; }

        public Dictionary<string, object> CustomData { get; set; }
    }

}

 
