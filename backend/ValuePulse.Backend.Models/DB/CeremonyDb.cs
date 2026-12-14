using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A CollabIQ ceremony (stand-up, design session or retro): one calendar event plus its thread and outcomes.</summary>
public class CeremonyDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public Guid MeetingId { get; set; }
    /// <summary>The channel whose members are the audience: only they can open, read or join.</summary>
    public Guid ChannelId { get; set; }
    /// <summary>standup, design, retro</summary>
    [MaxLength(16)] public string Type { get; set; } = "standup";
    [MaxLength(200)] public string Title { get; set; } = "";
    public long OrganizerUserId { get; set; }
    public DateTime StartsAt { get; set; }
    public bool Weekdays { get; set; }
    /// <summary>scheduled, running, ended, missed (a repeating day that was cancelled or never ran)</summary>
    [MaxLength(16)] public string Status { get; set; } = "scheduled";
    public long? PrdPageId { get; set; }
    [MaxLength(100)] public string? Release { get; set; }
    public long? NotesPageId { get; set; }
    /// <summary>The wiki space a ceremony created for notes. Spaces are reused by this id only, never by name.</summary>
    public long? NotesSpaceId { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    [Column(TypeName = "jsonb")] public CeremonyState State { get; set; } = new();
    [ConcurrencyCheck] public int Version { get; set; }
}

public class CeremonyState
{
    public List<CeremonyAgent> Agents { get; set; } = new();
    public List<CeremonyMessage> Messages { get; set; } = new();
    public List<CeremonyProposal> Proposals { get; set; } = new();
    public List<CeremonyDrawing> Drawings { get; set; } = new();
    public int Turn { get; set; }
    public int Turns { get; set; }
}

public class CeremonyAgent
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public bool Accepted { get; set; }
}

public class CeremonyMessage
{
    public int Id { get; set; }
    public long AuthorId { get; set; }
    public string Author { get; set; } = "";
    public bool Agent { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Work items are kept as ids and shown per reader, so a title never reaches someone without access.</summary>
    public List<CeremonySection> Sections { get; set; } = new();
    public DateTime At { get; set; }
}

public class CeremonySection
{
    public string Heading { get; set; } = "";
    public List<long> ItemIds { get; set; } = new();
}

/// <summary>A proposed decision, open question or lesson. Only a person accepts or rejects it.</summary>
public class CeremonyProposal
{
    public int Id { get; set; }
    /// <summary>decision, question, lesson</summary>
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public long? AgentId { get; set; }
    public string By { get; set; } = "";
    /// <summary>proposed, accepted, rejected</summary>
    public string Status { get; set; } = "proposed";
}

public class CeremonyDrawing
{
    public string Title { get; set; } = "";
    public Guid? FileId { get; set; }
    public List<string> Outline { get; set; } = new();
}

/// <summary>A work item added in a ceremony: who may read it is that ceremony's audience.</summary>
public class CeremonyItemDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CeremonyId { get; set; }
    public long ItemId { get; set; }
    /// <summary>The real title; the tracker holds a placeholder when the ceremony's channel is private.</summary>
    [MaxLength(200)] public string Title { get; set; } = "";
}

/// <summary>A lesson a person accepted into an agent's memory. Removing is soft.</summary>
public class AgentLessonDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long AgentId { get; set; }
    public long CeremonyId { get; set; }
    [MaxLength(500)] public string Text { get; set; } = "";
    /// <summary>helped, not-helped, or null</summary>
    [MaxLength(16)] public string? Verdict { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RemovedAt { get; set; }
}
