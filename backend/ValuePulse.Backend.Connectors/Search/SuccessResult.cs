namespace ValuePulse.Backend.Connectors.Search
{




    /// <summary>
    /// Represents a successful search, containing the final structured query plan.
    /// </summary>
    public class SuccessResult : IOrchestrationResult
    {
        public SearchResultType Type => SearchResultType.Success;
        public StructuredNlpResponse NlpResponse { get; }
        public SemanticSearchResult TopMatch { get; }

        public SuccessResult(StructuredNlpResponse nlpResponse, SemanticSearchResult topMatch)
        {
            NlpResponse = nlpResponse;
            TopMatch = topMatch;
        }
    }

}
