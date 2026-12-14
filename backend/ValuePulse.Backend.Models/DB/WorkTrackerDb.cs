namespace ValuePulse.Backend.Models.DB;

/// <summary>A project of the work tracker. Items are numbered per project (AIF-12).</summary>
public class WorkProjectDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
    public string? Description { get; set; }
    public bool Archived { get; set; }
    /// <summary>The last item number handed out (a concurrency token, so two creates can't share a number).</summary>
    public int LastNumber { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A work item, assigned to a person or an AI agent (both are users of the company). Deleting is soft.</summary>
public class WorkItemDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProjectId { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Type { get; set; } = "Task";
    public string Status { get; set; } = "Backlog";
    public string Priority { get; set; } = "Medium";
    public long? AssigneeId { get; set; }
    public List<string> Labels { get; set; } = new();
    public DateTime? DueDate { get; set; }
    public double Rank { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DeletedAt { get; set; }
}

/// <summary>A pull request, commit or evidence video (https URL), or a CollabIQ thread / WorkIQ document (internal id).</summary>
public class WorkItemLinkDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Url { get; set; }
    public Guid? TargetId { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class WorkItemCommentDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }
    public long AuthorId { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Why an item is blocked, and who can unblock it. One row per blocked item; removed when unblocked (history keeps it).</summary>
public class WorkItemBlockDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }
    public string Reason { get; set; } = "";
    public long? UnblockerId { get; set; }
    public long BlockedBy { get; set; }
    public DateTime BlockedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>The epic an item belongs to (an item of type Epic in the same project). One per item.</summary>
public class WorkItemEpicDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }
    public long EpicId { get; set; }
}

/// <summary>Append-only history: who (person or agent), with which credential, changed what. Never edited or deleted.</summary>
public class WorkItemEventDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? ItemId { get; set; }
    public long? ProjectId { get; set; }
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
    public long ActorId { get; set; }
    public string ActorKind { get; set; } = "person";
    public string AuthMethod { get; set; } = "session";
    public string Type { get; set; } = "";
    public string? Field { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}
