using System.Text.Json.Serialization; // Required for JSON Property Mapping

namespace ValuePulse.Backend.API.Service
{
    public class RouterDecision
    {
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public SearchIntent Intent { get; set; }

        // The core subject (e.g. "columns", "revenue kpi", "sales dashboard")
        public string SearchQuery { get; set; }

        // The specific entity types to retrieve (e.g. ["Column"], ["Product"])
        public List<string> FocusEntities { get; set; } = new List<string>();

        // STRICT Categorical filters (e.g. Owner, Status).  
        [JsonPropertyName("filters")]
        public Dictionary<string, string> StrictFilters { get; set; } = new Dictionary<string, string>();

        // Fuzzy Context Hints (e.g. "airlines" when asking for columns in airlines)
        public string ContextEntityName { get; set; }

        public string Reasoning { get; set; }
    }

    /// <summary>
    /// Configuration options read from appsettings.json for the AI Orchestrator.
    /// </summary>
    public class AiOrchestratorOptions
    {
        public string Endpoint { get; set; }
        public string Key { get; set; }
        public string ModelId { get; set; }
    }


    public enum SearchIntent
    {
        DirectSearch,       // "Show me sales"
        ContextualSearch, // "Columns in sales", "Products having sales"
        WebSearch,
        Hybrid,
        ChitChat
    }

    

   

}