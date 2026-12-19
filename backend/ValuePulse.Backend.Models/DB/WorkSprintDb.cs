namespace ValuePulse.Backend.Models.DB;

/// <summary>A project that chose to plan sprints. Projects without a row look exactly as before.</summary>
public class WorkProjectSprintsDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProjectId { get; set; }
    public long EnabledBy { get; set; }
    public DateTime EnabledAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A time-boxed plan of a project. State: Planned, Active, Completed (Deleted while a deletion can be undone).</summary>
public class WorkSprintDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string? Goal { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string State { get; set; } = "Planned";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    /// <summary>The record kept when the sprint was completed.</summary>
    public int? RecordItems { get; set; }
    public int? RecordPoints { get; set; }
    public int? RecordDonePoints { get; set; }
}

/// <summary>The sprint an item is in. An item is in at most one sprint.</summary>
public class WorkSprintItemDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SprintId { get; set; }
    public long ItemId { get; set; }
}

/// <summary>The place of an item in its project's backlog. Items without a row come after the ranked ones, in order of creation.</summary>
public class WorkBacklogRankDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProjectId { get; set; }
    public long ItemId { get; set; }
    public double Rank { get; set; }
}

/// <summary>Story points of an item (0, 1, 2, 3, 5, 8, 13 or 21). No row means not estimated, which is not the same as 0.</summary>
public class WorkItemPointsDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }
    public int Points { get; set; }
}
