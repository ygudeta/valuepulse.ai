namespace ValuePulse.Backend.Connectors.Search
{
    public class DisambiguationApiResponse
    {
        public string Status => "DisambiguationRequired";
        public string Message => "I found a few tables that might be relevant. Please clarify which one you meant.";
        public List<SemanticSearchResult> Options { get; set; }
    }
}
