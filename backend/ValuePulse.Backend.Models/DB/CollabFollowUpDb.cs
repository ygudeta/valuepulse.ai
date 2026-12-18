using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A chat message a person saved for later or asked to be reminded about. Private to its owner. A reminder is
/// "pending" until its due time, then "fired" (claimed once) and stays in Later until the person presses Done.
/// </summary>
public class CollabFollowUpDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public long MessageId { get; set; }
    public Guid ChannelId { get; set; }
    /// <summary>saved, reminder</summary>
    [Required, MaxLength(16)] public string Kind { get; set; } = "saved";
    /// <summary>saved: open, done. reminder: pending, fired, done.</summary>
    [Required, MaxLength(16)] public string Status { get; set; } = "open";
    public DateTime? DueAt { get; set; }
    /// <summary>The person's IANA time zone when the reminder was made.</summary>
    [MaxLength(64)] public string? TimeZone { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FiredAt { get; set; }
    public DateTime? DoneAt { get; set; }
}

/// <summary>A message written now and posted later, as the person, in their time zone. Private to its owner.</summary>
public class CollabScheduledMessageDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public Guid ChannelId { get; set; }
    [Required] public string Body { get; set; } = "";
    public DateTime SendAt { get; set; }
    [MaxLength(64)] public string? TimeZone { get; set; }
    /// <summary>pending, sending (claimed), sent, cancelled, draft (refused at send time, kept as a draft)</summary>
    [Required, MaxLength(16)] public string Status { get; set; } = "pending";
    /// <summary>Why a refused message was not posted.</summary>
    [MaxLength(400)] public string? Reason { get; set; }
    public long? SentMessageId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
}

/// <summary>The unsent text of a person's composer in a conversation, kept on the server so it follows them.</summary>
public class CollabDraftDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public Guid ChannelId { get; set; }
    [Required] public string Body { get; set; } = "";
    /// <summary>Set when this draft is a scheduled message that could not be sent.</summary>
    [MaxLength(400)] public string? Reason { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
