using System.Text.Json.Serialization;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>A refusal the explorer reports with an HTTP status (400 for a field the viewer may not use, 404 for a type they may not see).</summary>
    public sealed class ExploreException(int status, string message) : Exception(message)
    {
        public int Status { get; } = status;
    }

    /// <summary>One condition on a property of the object type: eq, neq, contains, starts, gt, gte, lt, lte, empty, notempty.</summary>
    public sealed class ExploreFilter
    {
        [JsonPropertyName("property")] public string Property { get; set; } = "";
        [JsonPropertyName("op")] public string Op { get; set; } = "eq";
        [JsonPropertyName("value")] public string? Value { get; set; }
    }

    /// <summary>A condition on linked objects: has any, has none, or a count compared with a number, optionally only counting linked objects that match a condition.</summary>
    public sealed class ExploreLinkFilter
    {
        /// <summary>The linked object type's id.</summary>
        [JsonPropertyName("link")] public string Link { get; set; } = "";
        /// <summary>any | none | count</summary>
        [JsonPropertyName("rule")] public string Rule { get; set; } = "any";
        /// <summary>For "count": &gt;, &gt;=, =, &lt;, &lt;=</summary>
        [JsonPropertyName("cmp")] public string Cmp { get; set; } = ">";
        [JsonPropertyName("count")] public int Count { get; set; }
        [JsonPropertyName("where")] public ExploreFilter? Where { get; set; }
    }

    /// <summary>Only objects where a computed property (by name) is true or false.</summary>
    public sealed class ExploreComputedFilter
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("value")] public bool Value { get; set; } = true;
    }

    public sealed class ExploreQuery
    {
        [JsonPropertyName("computed")] public List<ExploreComputedFilter> Computed { get; set; } = new();
        [JsonPropertyName("search")] public string? Search { get; set; }
        [JsonPropertyName("filters")] public List<ExploreFilter> Filters { get; set; } = new();
        [JsonPropertyName("links")] public List<ExploreLinkFilter> Links { get; set; } = new();
        /// <summary>Snapshot sets: only these object keys.</summary>
        [JsonPropertyName("keys")] public List<string>? Keys { get; set; }
        [JsonPropertyName("sort")] public string? Sort { get; set; }
        [JsonPropertyName("desc")] public bool Desc { get; set; }
        [JsonPropertyName("skip")] public int Skip { get; set; }
        [JsonPropertyName("limit")] public int Limit { get; set; } = 50;
        /// <summary>Saved sets reopened by someone who can't see a field: drop that condition (with a notice) instead of refusing.</summary>
        [JsonPropertyName("lenient")] public bool Lenient { get; set; }
    }

    public sealed record ExploreType(string Id, string ShortId, string Name, string? Description);
    public sealed record ExploreProperty(string Name, string Kind);
    public sealed record ExploreLinkInfo(string Id, string Name, string Verb, List<ExploreProperty> Properties);
    public sealed record ExploreComputedInfo(string Id, string Name, string? Description, bool PartlyHidden);
    public sealed record ExploreMeta(string Id, string Name, List<ExploreProperty> Properties, List<ExploreLinkInfo> Links, string IdentityLabel, List<ExploreComputedInfo>? Computed = null);
    public sealed record ExploreRow(string Id, string Name, List<object?> Values);
    public sealed record ExploreResult(long Total, int Skip, int Limit, List<string> Columns, List<ExploreRow> Rows, int Dropped, string? Notice);
    public sealed record ExploreBucket(string Label, long Count, string? Value, string? From, string? To);
    public sealed record ExploreFacet(string Property, string Kind, long Total, long Blank, long Other, List<ExploreBucket> Buckets);
    public sealed record ExploreObjectLink(string Id, string Name, string Verb, long Count, List<ExploreLinkedItem> Items);
    public sealed record ExploreLinkedItem(string Id, string Name);
    public sealed record ExploreObjectAction(string Id, string Name, bool RequiresApproval);
    public sealed record ExploreHistory(string Run, string Action, string Status, string? RequestedBy, DateTime RequestedAt, string? DecidedBy, DateTime? DecidedAt, string? Via, string? App = null);
    public sealed record ExploreObjectProperty(string Name, object? Value);
    public sealed record ExploreObject(string Id, string Name, string EntityId, string EntityName, List<ExploreObjectProperty> Properties,
        List<ExploreObjectLink> Links, List<ExploreObjectAction> Actions, List<ExploreHistory> History);

    /// <summary>The explorer's reads. Every one resolves the viewer first and works only from what that viewer may see.</summary>
    public interface IObjectExplorerQueries
    {
        Task<List<ExploreType>> ExploreTypesAsync(string productId);
        Task<ExploreMeta> ExploreMetaAsync(string productId, string entityKey);
        Task<ExploreResult> ExploreAsync(string productId, string entityKey, ExploreQuery q);
        Task<ExploreFacet> FacetAsync(string productId, string entityKey, string property, ExploreQuery q);
        Task<ExploreObject> ObjectAsync(string productId, string entityKey, string id);
        /// <summary>How many objects match and up to <paramref name="max"/> of their keys.</summary>
        Task<(long Total, List<string> Keys)> SelectKeysAsync(string productId, string entityKey, ExploreQuery q, int max);
        /// <summary>The value of the action's key column for each object key (the keys themselves when they are the same column).</summary>
        Task<List<string>> ActionKeysAsync(string productId, string entityKey, string? actionKeyColumn, IReadOnlyList<string> ids);
        Task<string> EntityIdAsync(string productId, string entityKey);
        /// <summary>False when the action's key column or one of its fields is a column this viewer may not see.</summary>
        Task<bool> ActionVisibleAsync(string productId, string entityKey, string? actionKeyColumn, IReadOnlyList<string> fieldColumns) => Task.FromResult(true);
        /// <summary>App builder "View as": reads from now on show no more than the caller AND this person may see (the intersection). Never shows more than the caller's own view.</summary>
        void ViewAs(long? userId) { }
    }
}
