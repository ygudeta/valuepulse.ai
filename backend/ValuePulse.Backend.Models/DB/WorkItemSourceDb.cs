namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// Where a work item came from: one action item of a recording, or one chat message. The row is also the claim that
/// stops a second item being made from the same source (unique on kind + source + text hash). ItemId stays empty
/// for the moments between the claim and the item being written.
/// </summary>
public class WorkItemSourceDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? ItemId { get; set; }
    /// <summary>recording or message</summary>
    public string Kind { get; set; } = "";
    /// <summary>The recording's id, or the message's id.</summary>
    public string SourceId { get; set; } = "";
    /// <summary>Hash of the normalised action-item text; empty for a message.</summary>
    public string TextHash { get; set; } = "";
    /// <summary>The second in the recording the action item was said.</summary>
    public int? Second { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
