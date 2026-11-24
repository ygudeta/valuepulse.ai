namespace ValuePulse.Backend.Repository.DataQuality;

/// <summary>
/// Persists AI-suggested DQ rules for a table (ingestion pipelines and API).
/// Implemented in the API host; repository assemblies reference only this abstraction.
/// </summary>
public interface IDqRuleSuggestionOrchestrator
{
    /// <summary>
    /// Suggests rules from column metadata and saves new <c>DQRule</c> vertices (skips duplicates).
    /// </summary>
    Task SuggestAndSaveInitialRulesAsync(string tableId, string tableFullName, CancellationToken cancellationToken = default);
}
