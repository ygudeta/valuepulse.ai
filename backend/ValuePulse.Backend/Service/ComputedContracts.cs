using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>One condition as a reader sees it: the definition when they can see every input, otherwise only that it is hidden.</summary>
    public sealed record ComputedConditionView(ComputedCondition? Condition, bool Hidden, string Text);

    public sealed record ComputedView(string Id, string Name, string? Description, string? Sentence, string Combine, List<ComputedConditionView> Conditions,
        string? Sql, string? UpdatedBy, DateTime? UpdatedAt, bool PartlyHidden);

    public sealed record ComputedList(string EntityId, string EntityName, List<ComputedView> Rules);

    public sealed record ComputedExample(string Id, string Name);

    public sealed record ComputedPreview(long Total, long Matching, List<ComputedExample> Examples, string Sql, bool PartlyHidden, string? Notice);

    public sealed record ComputedCheck(long Preview, long Direct, bool Agree, string Method, string? Notice);

    public sealed record ComputedDraft(ComputedProperty Rule, List<string> Notes, List<string> Problems);

    public sealed record ComputedExplainItem(string Text, bool Hidden, string? Value, string? Expected, bool? Met, string? Path);

    public sealed record ComputedExplanation(string Rule, string EntityName, string ObjectId, string ObjectName, bool? Result, string Headline,
        string Combine, List<ComputedExplainItem> Items, string? Notice);

    /// <summary>Computed properties: draft, check, preview, save, and the reason for one object. Every read applies the viewer's visibility.</summary>
    public interface IComputedQueries
    {
        Task<ComputedList> ComputedListAsync(string productId, string entityKey, bool canEdit);
        Task<ComputedDraft> ComputedDraftAsync(string productId, string entityKey, string sentence, CancellationToken ct);
        /// <summary>Checks a rule (cycles, types, missing inputs) and returns it ready to save; throws a plain message otherwise.</summary>
        Task<(ComputedProperty Rule, string Sql, string EntityId)> ComputedValidateAsync(string productId, string entityKey, ComputedProperty rule);
        Task<ComputedPreview> ComputedPreviewAsync(string productId, string entityKey, ComputedProperty rule);
        Task<ComputedCheck> ComputedCheckAsync(string productId, string entityKey, ComputedProperty rule);
        Task<ComputedExplanation> ComputedExplainAsync(string productId, string entityKey, string ruleKey, string objectId);
        Task<(string EntityId, ComputedProperty Rule)> ComputedForRemovalAsync(string productId, string entityKey, string ruleId);
        /// <summary>Answers "how many customers are at risk" / "why is Acme at risk" from a saved rule; null when the question is about none.</summary>
        Task<SqlEngineAnswer?> TryAnswerComputedAsync(string productId, string question, CancellationToken ct);
    }
}
