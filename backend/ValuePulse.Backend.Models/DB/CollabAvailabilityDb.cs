using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A person's working hours for "Find a time": the days of the week, the start and end (minutes after midnight) and
/// the time zone they are read in. A person without a row works 9:00-17:00 Monday to Friday.
/// </summary>
public class CollabWorkingHoursDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [MaxLength(64)] public string TimeZone { get; set; } = "UTC";
    /// <summary>Bit per day, Sunday = bit 0 … Saturday = bit 6 (Monday to Friday = 62).</summary>
    public int Days { get; set; } = 62;
    public int StartMinute { get; set; } = 9 * 60;
    public int EndMinute { get; set; } = 17 * 60;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>One person on a poll: a member of the company.</summary>
public class CollabPollPerson
{
    public long UserId { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>
/// An availability poll: the organizer's candidate slots, sent to company members only (there is no public link).
/// Picking a slot creates the meeting and closes the poll.
/// </summary>
public class CollabPollDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long OrganizerUserId { get; set; }
    [Required, MaxLength(300)] public string Title { get; set; } = "";
    public int Minutes { get; set; } = 30;
    /// <summary>The organizer's zone: the meeting is created in it.</summary>
    [MaxLength(64)] public string? TimeZone { get; set; }
    /// <summary>open, closed</summary>
    [MaxLength(16)] public string Status { get; set; } = "open";
    /// <summary>The people asked (the organizer is not listed).</summary>
    public List<CollabPollPerson> People { get; set; } = new();
    public Guid? ChosenSlotId { get; set; }
    public Guid? MeetingId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedDate { get; set; }
}

public class CollabPollSlotDb
{
    public Guid Id { get; set; }
    public Guid PollId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
}

/// <summary>One person's answer to one slot: yes, maybe or no.</summary>
public class CollabPollVoteDb
{
    public long Id { get; set; }
    public Guid PollId { get; set; }
    public Guid SlotId { get; set; }
    public long UserId { get; set; }
    /// <summary>yes, maybe, no</summary>
    [Required, MaxLength(8)] public string Answer { get; set; } = "no";
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
