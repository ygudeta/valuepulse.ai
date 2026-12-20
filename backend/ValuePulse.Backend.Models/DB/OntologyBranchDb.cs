namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A named working copy of a product's certified ontology (one level only). The live ontology document is never touched
/// while a branch is open: questions, MCP and automations read the certified version. Open → in_review → merged
/// (or closed). Stored next to the ontology, never inside it.
/// </summary>
public class OntologyBranchDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProductId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>open | in_review | merged | closed</summary>
    public string Status { get; set; } = "open";
    /// <summary>The certified version the branch started from.</summary>
    public int BaseVersion { get; set; }
    /// <summary>The ontology content (JSON) as it was when the branch started: the common ancestor for conflicts.</summary>
    public string BaseJson { get; set; } = "{}";
    /// <summary>The branch's own content (JSON), edited here.</summary>
    public string ContentJson { get; set; } = "{}";
    /// <summary>Counts saves on the branch, to refuse saves made on a stale copy (as the live version does).</summary>
    public int WorkVersion { get; set; } = 1;
    public long CreatedById { get; set; }
    public string CreatedByName { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public long? ProposedById { get; set; }
    public string? ProposedByName { get; set; }
    public DateTime? ProposedAt { get; set; }
    public string? ProposalNote { get; set; }
    /// <summary>Review comments, approvals and change requests (JSON list).</summary>
    public string ReviewJson { get; set; } = "[]";
    public long? ApprovedById { get; set; }
    public string? ApprovedByName { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public long? MergedById { get; set; }
    public string? MergedByName { get; set; }
    public DateTime? MergedAt { get; set; }
    public string? MergeNote { get; set; }
    public int? MergedVersion { get; set; }
}

/// <summary>A certified version of the ontology kept so it can be compared and restored. Never changed after it is written.</summary>
public class OntologyVersionDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProductId { get; set; }
    public int Version { get; set; }
    /// <summary>base | certify | merge | restore</summary>
    public string Kind { get; set; } = "base";
    public string ContentJson { get; set; } = "{}";
    public long? ById { get; set; }
    public string? ByName { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string? Note { get; set; }
    public int? RestoredFrom { get; set; }
    public long? BranchId { get; set; }
}
