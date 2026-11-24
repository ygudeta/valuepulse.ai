namespace ValuePulse.Backend.Connectors.Search
{



    /// <summary>
    /// Represents a scenario where the search was ambiguous and the user needs to clarify.
    /// </summary>
    public class DisambiguationResult : IOrchestrationResult
    {
        public SearchResultType Type => SearchResultType.Disambiguation;
        public List<SemanticSearchResult> Options { get; }

        public DisambiguationResult(List<SemanticSearchResult> options)
        {
            Options = options;
        }
    }

}
