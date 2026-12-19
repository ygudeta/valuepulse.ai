namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// One item of the notification centre, for one person. It points at its source (an approval, chat message, work item,
/// agent run or job) and stores only a short title and detail: never a stack trace, secret or data row.
/// </summary>
public class NotificationDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    /// <summary>approval, mention, assigned, agent_finished, agent_failed, job_failed</summary>
    public string Type { get; set; } = "";
    /// <summary>approval, message, work_item, agent_event, job</summary>
    public string SourceKind { get; set; } = "";
    public string SourceId { get; set; } = "";
    /// <summary>Makes one item per person per source event.</summary>
    public string EventKey { get; set; } = "";
    /// <summary>The person or agent who caused it; null when nobody did (a failed job).</summary>
    public long? ActorId { get; set; }
    public string Title { get; set; } = "";
    public string? Detail { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
}

/// <summary>One person's switch for one type. No row means on.</summary>
public class NotificationPreferenceDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public string Type { get; set; } = "";
    public bool Enabled { get; set; } = true;
}
