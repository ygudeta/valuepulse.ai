namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// An app built on a data product's ontology: a layout of blocks on one object type. It stores the layout only (block types,
/// property and action ids, filters), never row values, so what a viewer sees is always decided at read time.
/// DraftJson is the copy the builder edits; the published copy is an AppVersionDb row, so editing never changes it.
/// </summary>
public class AppDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProductId { get; set; }
    /// <summary>The ontology entity (object type) id.</summary>
    public string EntityId { get; set; } = "";
    public string Name { get; set; } = "";
    public string DraftJson { get; set; } = "{}";
    /// <summary>The version people open (null until the first publish).</summary>
    public long? PublishedVersionId { get; set; }
    public long CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One published copy of an app's layout (the last 10 are kept, so an earlier one can be restored).</summary>
public class AppVersionDb
{
    public long Id { get; set; }
    public long AppId { get; set; }
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public string LayoutJson { get; set; } = "{}";
    public long PublishedById { get; set; }
    public DateTime PublishedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>An app shared with one person who can read the product.</summary>
public class AppShareDb
{
    public long Id { get; set; }
    public long AppId { get; set; }
    public long UserId { get; set; }
    public long SharedById { get; set; }
    public DateTime SharedAt { get; set; } = DateTime.UtcNow;
}
