namespace ValuePulse.Backend.Connectors.Search
{ 

    /// <summary>
    /// Base interface for all possible outcomes from the orchestrator.
    /// </summary>
    public interface IOrchestrationResult
    {
        SearchResultType Type { get; }
    }

}
