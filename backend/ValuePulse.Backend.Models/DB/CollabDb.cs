using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A CollabIQ attendee: an email address, a display name and the latest reply.</summary>
public class CollabAttendee
{
    public string Email { get; set; } = "";
    public string? Name { get; set; }
    /// <summary>needs-action, accepted, declined, tentative</summary>
    public string Status { get; set; } = "needs-action";
    /// <summary>An AI agent (a service account named "... (AI agent)"): it accepts by itself and joins at the start.
    /// Kept in the meeting's jsonb guest list, so no migration is needed.</summary>
    public bool Agent { get; set; }
    /// <summary>The agent's account, fixed when it is invited: a later rename or a changed address can't swap in another.</summary>
    public long? AgentUserId { get; set; }
    /// <summary>When the agent joined the room and posted its status.</summary>
    public DateTime? JoinedAt { get; set; }
}

/// <summary>
/// A CollabIQ meeting: scheduled by a ValuePulse user, sent as a calendar invite (iCalendar over email, and filed in
/// CalDAV calendars), joined in a video room. The record lives in ValuePulse; recordings and notes link to it later.
/// </summary>
public class CollabMeetingDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    [ForeignKey(nameof(CompanyId))] public CompanyDB? Company { get; set; }
    public long OrganizerUserId { get; set; }

    [Required, MaxLength(300)] public string Title { get; set; } = "";
    public string? Agenda { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    [MaxLength(64)] public string? TimeZone { get; set; }

    /// <summary>Video room name (Jitsi), unguessable.</summary>
    [Required, MaxLength(120)] public string Room { get; set; } = "";
    /// <summary>iCalendar UID, stable across updates and cancellation.</summary>
    [Required, MaxLength(200)] public string Uid { get; set; } = "";
    public int Sequence { get; set; }

    [Column(TypeName = "jsonb")] public List<CollabAttendee> Attendees { get; set; } = new();

    /// <summary>scheduled, cancelled</summary>
    [MaxLength(16)] public string Status { get; set; } = "scheduled";
    /// <summary>What happened when the invites went out (sent, partly sent, failed), for the organizer.</summary>
    public string? InviteLog { get; set; }

    /// <summary>A repeating meeting: every occurrence shares the series id; the first one carries the rule
    /// (RRULE, e.g. "FREQ=WEEKLY;COUNT=8") and its Uid is the series' iCalendar UID.</summary>
    public Guid? SeriesId { get; set; }
    [MaxLength(200)] public string? SeriesRule { get; set; }
    /// <summary>An occurrence's place in the series (RECURRENCE-ID), kept when it's moved.</summary>
    public DateTime? OriginalStart { get; set; }
    /// <summary>On the first occurrence: occurrences cancelled or moved (EXDATE), as "yyyyMMddTHHmmssZ,…".</summary>
    [MaxLength(4000)] public string? SeriesExDates { get; set; }
    /// <summary>PulseIQ takes notes automatically when this meeting starts (set for a series' future instances too)</summary>
    public bool AutoNotes { get; set; }
    [MaxLength(16)] public string? NotesTo { get; set; }
    [MaxLength(16)] public string? NotesLanguage { get; set; }
    /// <summary>For one iCalendar message only (not stored): the series UID and RECURRENCE-ID of an occurrence.</summary>
    [NotMapped] public string? IcsUid { get; set; }
    [NotMapped] public DateTime? IcsRecurrenceId { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>A CollabIQ mailbox on the company's collaboration domain, assigned to a ValuePulse user.</summary>
public class CollabMailboxDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(254)] public string Address { get; set; } = "";
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>A chat conversation: a named channel, a direct message between people, or a meeting's thread.</summary>
public class CollabChannelDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>channel, dm, meeting</summary>
    [Required, MaxLength(16)] public string Kind { get; set; } = "channel";
    [MaxLength(80)] public string? Name { get; set; }
    [MaxLength(500)] public string? Topic { get; set; }
    /// <summary>Private channels are visible to members only; public channels to the whole company.</summary>
    public bool Private { get; set; }
    public Guid? MeetingId { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;
}

public class CollabChannelMemberDb
{
    public long Id { get; set; }
    public Guid ChannelId { get; set; }
    public long UserId { get; set; }
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastReadAt { get; set; } = DateTime.UtcNow;
}

public class CollabMessageDb
{
    public long Id { get; set; }
    public Guid ChannelId { get; set; }
    /// <summary>The sender; 0 = CollabIQ itself (meeting notes, recordings).</summary>
    public long UserId { get; set; }
    [Required] public string Body { get; set; } = "";
    /// <summary>A reply in a thread: the message it answers.</summary>
    public long? ParentId { get; set; }
    /// <summary>Links shown under the message, e.g. a recording or a notes document: [{kind,id,title}]</summary>
    [Column(TypeName = "jsonb")] public string? Links { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EditedAt { get; set; }
    public bool Deleted { get; set; }
    /// <summary>Thread: replies to this message and when the last one came.</summary>
    public int ReplyCount { get; set; }
    public DateTime? LastReplyAt { get; set; }
    /// <summary>People @mentioned, as ",2,7," (for "mentions me" queries); MentionsAll = @channel / @here.</summary>
    [MaxLength(2000)] public string? MentionIds { get; set; }
    public bool MentionsAll { get; set; }
    /// <summary>Pinned to the conversation (Pins tab).</summary>
    public DateTime? PinnedAt { get; set; }
    public long? PinnedBy { get; set; }
}

/// <summary>An emoji reaction to a chat message.</summary>
public class CollabReactionDb
{
    public long Id { get; set; }
    public long MessageId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(32)] public string Emoji { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A meeting recording: video (and an audio track for transcription) stored as WorkIQ files on the company's
/// storage; transcript and Claude notes kept here and as a WorkIQ document.</summary>
public class CollabRecordingDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public Guid? MeetingId { get; set; }
    [Required, MaxLength(300)] public string Title { get; set; } = "";
    /// <summary>companion (browser extension), browser (CollabIQ page), upload</summary>
    [MaxLength(16)] public string Source { get; set; } = "companion";
    [MaxLength(1000)] public string? SourceUrl { get; set; }
    public DateTime StartedAt { get; set; }
    public int DurationSeconds { get; set; }
    public Guid? VideoFileId { get; set; }
    public Guid? AudioFileId { get; set; }
    public Guid? NotesFileId { get; set; }
    /// <summary>[{start,end,speaker?,text}] in seconds</summary>
    [Column(TypeName = "jsonb")] public string? Transcript { get; set; }
    public string? Summary { get; set; }
    /// <summary>uploaded, transcribing, summarizing, ready, failed</summary>
    [MaxLength(16)] public string Status { get; set; } = "uploaded";
    public string? Error { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    /// <summary>A still frame for the library (a WorkIQ file next to the audio).</summary>
    public Guid? ThumbFileId { get; set; }
    /// <summary>The presenter's camera, recorded separately and shown as a bubble over the video when played.</summary>
    public Guid? CameraFileId { get; set; }
    /// <summary>Claude's notes as JSON: title, summary, chapters [{start,title}], decisions, actionItems, questions.</summary>
    [Column(TypeName = "jsonb")] public string? NotesJson { get; set; }
    /// <summary>private (me + the meeting's people) or company (anyone in the company with the link)</summary>
    [MaxLength(16)] public string Visibility { get; set; } = "private";
    public int ViewCount { get; set; }
    /// <summary>Who gets the notes by email: me (default), host (the organizer), everyone (organizer and guests)</summary>
    [MaxLength(16)] public string? NotesTo { get; set; }
    /// <summary>Meeting language for the transcript and notes (ISO 639-1, e.g. "en"); empty = detect</summary>
    [MaxLength(16)] public string? Language { get; set; }
}

/// <summary>A comment or emoji reaction at a moment of a recording.</summary>
public class CollabRecordingCommentDb
{
    public long Id { get; set; }
    public Guid RecordingId { get; set; }
    public long UserId { get; set; }
    public double AtSeconds { get; set; }
    [MaxLength(4000)] public string? Body { get; set; }
    [MaxLength(32)] public string? Emoji { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Who watched a recording, and how far.</summary>
public class CollabRecordingViewDb
{
    public long Id { get; set; }
    public Guid RecordingId { get; set; }
    public long UserId { get; set; }
    public DateTime FirstViewedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastViewedAt { get; set; } = DateTime.UtcNow;
    public double WatchedSeconds { get; set; }
}

/// <summary>A range of a recording the player skips (non-destructive trim). Undo sets UndoneAt; nothing is deleted.</summary>
public class CollabRecordingTrimDb
{
    public long Id { get; set; }
    public Guid RecordingId { get; set; }
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UndoneAt { get; set; }
}

/// <summary>A shared range of a recording. Only ids and the range are kept; title, text and media are read at view time
/// through the recording's own visibility check, so a clip never widens access.</summary>
public class CollabRecordingClipDb
{
    public Guid Id { get; set; }
    public Guid RecordingId { get; set; }
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public Guid? ChannelId { get; set; }
    public long? MessageId { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>The summary and notes of a recording written from its trimmed transcript (the original stays untouched).</summary>
public class CollabRecordingTrimSummaryDb
{
    public Guid RecordingId { get; set; }
    /// <summary>The active ranges this summary was written for, e.g. "10-20;40-50".</summary>
    [MaxLength(2000)] public string TrimKey { get; set; } = "";
    public string? Summary { get; set; }
    [Column(TypeName = "jsonb")] public string? NotesJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A Companion key (browser extension): stored hashed; shown to the user once.</summary>
public class CollabCompanionKeyDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(128)] public string KeyHash { get; set; } = "";
    [MaxLength(16)] public string Prefix { get; set; } = "";
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>A snoozed email: it waits in "Snoozed" and comes back to the inbox (unread) at Until.</summary>
public class CollabSnoozeDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(254)] public string Address { get; set; } = "";
    [Required, MaxLength(998)] public string MessageId { get; set; } = "";
    [MaxLength(300)] public string? Subject { get; set; }
    public DateTime Until { get; set; }
    public DateTime? DoneAt { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>A person's time in a huddle. Present = not left and seen recently.</summary>
public class CollabHuddlePerson
{
    public long UserId { get; set; }
    public DateTime JoinedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime? LeftAt { get; set; }
}

/// <summary>A huddle: a quick call in one conversation (channel or direct message). Only one row per conversation
/// has no EndedAt (a unique filtered index). The room name is random and handed only to members, by the join call.</summary>
public class CollabHuddleDb
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long CompanyId { get; set; }
    public Guid ChannelId { get; set; }
    [Required, MaxLength(64)] public string Room { get; set; } = "";
    public long StartedBy { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
    /// <summary>left, stale, too-long</summary>
    [MaxLength(16)] public string? EndedReason { get; set; }
    public DateTime LastPresenceAt { get; set; } = DateTime.UtcNow;
    public bool NotesOn { get; set; }
    public long? NotesBy { get; set; }
    public long? MessageId { get; set; }
    [Column(TypeName = "jsonb")] public List<CollabHuddlePerson> People { get; set; } = new();
}
