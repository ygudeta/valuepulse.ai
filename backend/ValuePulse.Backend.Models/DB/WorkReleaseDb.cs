namespace ValuePulse.Backend.Models.DB;

/// <summary>A release of a project that plans sprints. State: Unreleased, Released (Deleted once removed; only an empty release can be).</summary>
public class WorkReleaseDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public DateTime? TargetDate { get; set; }
    public string State { get; set; } = "Unreleased";
    public DateTime? ReleasedOn { get; set; }
    /// <summary>The items still open when it was marked Released, kept as its record.</summary>
    public string? OpenAtRelease { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>The release an item is in. An item is in at most one release.</summary>
public class WorkReleaseItemDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ReleaseId { get; set; }
    public long ItemId { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A release-notes draft made from a release: the wiki page, who asked, and which items it used.</summary>
public class WorkReleaseNotesDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ReleaseId { get; set; }
    public long PageId { get; set; }
    public long AuthorId { get; set; }
    public int ItemsUsed { get; set; }
    public int ItemsNotIncluded { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
