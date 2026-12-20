namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A shared business object: entities of two or three data products that are the same thing, matched on a key column on
/// each side. It grants no access: every question across it is run on each product as the person asking.
/// </summary>
public class SharedObjectLinkDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The sides (JSON list of product, entity, table, key column, columns as they were when saved), two or three.</summary>
    public string SidesJson { get; set; } = "[]";
    /// <summary>The numbers of the preview this link was saved from (JSON), shown on the link.</summary>
    public string PreviewJson { get; set; } = "{}";
    public double? LastMatchRate { get; set; }
    public DateTime? LastPreviewAt { get; set; }
    public long OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
