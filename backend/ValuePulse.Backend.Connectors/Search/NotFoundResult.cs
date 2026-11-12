namespace ValuePulse.Backend.Connectors.Search
{
     
    /// <summary>
    /// Represents a scenario where no relevant documents were found.
    /// </summary>
    public class NotFoundResult : IOrchestrationResult
    {
        public SearchResultType Type => SearchResultType.NotFound;
        public string Message { get; }

        public NotFoundResult(string message = "No relevant tables were found for your query.")
        {
            Message = message;
        }
    }

}
