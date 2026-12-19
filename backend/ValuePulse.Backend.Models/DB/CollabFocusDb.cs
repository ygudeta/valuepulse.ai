using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A person's chat status, Do not disturb and chat settings. One row per person; kept on the account so it follows them.</summary>
public class CollabFocusDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [MaxLength(16)] public string? Emoji { get; set; }
    [MaxLength(100)] public string? StatusText { get; set; }
    /// <summary>When the status clears by itself (UTC); null = stays until changed.</summary>
    public DateTime? StatusUntil { get; set; }
    public bool Dnd { get; set; }
    /// <summary>When Do not disturb ends (UTC); null with Dnd on = until switched off.</summary>
    public DateTime? DndUntil { get; set; }
    /// <summary>Show "In a meeting" while a calendar event is running (never its title). On by default.</summary>
    public bool CalendarStatus { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>How loud one conversation is for one person: all, mentions, muted. No row = all.</summary>
public class CollabChannelLevelDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public Guid ChannelId { get; set; }
    [Required, MaxLength(16)] public string Level { get; set; } = "all";
}

/// <summary>A conversation a person starred. Row present = starred.</summary>
public class CollabStarDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public Guid ChannelId { get; set; }
}

/// <summary>A person's own sidebar section.</summary>
public class CollabSectionDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(60)] public string Name { get; set; } = "";
    public bool Collapsed { get; set; }
    public int Position { get; set; }
}

/// <summary>A conversation placed in one of the person's sections (at most one section per conversation).</summary>
public class CollabSectionItemDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public long SectionId { get; set; }
    public Guid ChannelId { get; set; }
}
