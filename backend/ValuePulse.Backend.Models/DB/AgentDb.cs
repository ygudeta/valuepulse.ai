using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>An integration switched to "AI agent": which events wake it, and its pause and rate limit.</summary>
public class AgentProfileDb
{
    /// <summary>The service account's UserDB id.</summary>
    [Key, System.ComponentModel.DataAnnotations.Schema.DatabaseGenerated(System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedOption.None)]
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Paused { get; set; }
    public int RatePerHour { get; set; } = 30;
    public bool MentionOn { get; set; }
    public bool EmailOn { get; set; }
    public bool InviteOn { get; set; }
    public bool AssignOn { get; set; }
    public bool ScheduleOn { get; set; }
    public bool WebhookOn { get; set; }
    [MaxLength(100)] public string? Cron { get; set; }
    [MaxLength(64)] public string? TimeZone { get; set; }
    public DateTime? NextRunAt { get; set; }
    /// <summary>Public, random part of the webhook URL.</summary>
    [MaxLength(64)] public string? WebhookKey { get; set; }
    /// <summary>Signing secret, encrypted with Data Protection; shown once.</summary>
    public string? WebhookSecret { get; set; }
}

/// <summary>One wake-up of an agent.</summary>
public class AgentEventDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long AgentId { get; set; }
    /// <summary>email, mention, message, invite, assignment, schedule, webhook</summary>
    [MaxLength(16)] public string Source { get; set; } = "";
    public long? RequesterId { get; set; }
    [MaxLength(300)] public string RequesterName { get; set; } = "";
    [MaxLength(500)] public string Summary { get; set; } = "";
    public string? Payload { get; set; }
    [MaxLength(1000)] public string? Link { get; set; }
    /// <summary>Where the request was made: chat (message id), comment (thread id), meeting (id), mail (message id).</summary>
    [MaxLength(16)] public string? RefKind { get; set; }
    [MaxLength(400)] public string? RefId { get; set; }
    [MaxLength(400)] public string? RefParent { get; set; }
    /// <summary>pending, in_progress, done, failed, dismissed</summary>
    [MaxLength(16)] public string State { get; set; } = "pending";
    /// <summary>How many claims were left to expire.</summary>
    public int Expiries { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime? FirstClaimedAt { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public Guid ChainId { get; set; }
    public int Step { get; set; }
    public long? ParentEventId { get; set; }
    public string? Reply { get; set; }
    [MaxLength(1000)] public string? ReplyLink { get; set; }
    [MaxLength(500)] public string? Error { get; set; }
    [MaxLength(200)] public string? DeliveryId { get; set; }
    /// <summary>SHA-256 of a signed webhook body, kept so a captured request cannot be sent again.</summary>
    [MaxLength(64)] public string? BodyHash { get; set; }
    /// <summary>The comment the text was copied from, when that is not <see cref="RefId"/> (a reply in a thread).</summary>
    [MaxLength(64)] public string? SourceId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [ConcurrencyCheck] public int Version { get; set; }
}
