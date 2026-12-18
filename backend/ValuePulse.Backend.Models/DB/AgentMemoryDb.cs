namespace ValuePulse.Backend.Models.DB;

/// <summary>A note an AI agent keeps: a lesson, feedback, gotcha or decision. Held under the agent's account.</summary>
public class AgentMemoryDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long AgentUserId { get; set; }
    public string Title { get; set; } = "";
    public string Type { get; set; } = "lesson";
    public string Text { get; set; } = "";
    /// <summary>Comma separated, lower case.</summary>
    public string Tags { get; set; } = "";
    public string LinksJson { get; set; } = "[]";
    public string? SourceTask { get; set; }
    public int Version { get; set; } = 1;
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Set once a person edits the note: the agent can then only suggest changes.</summary>
    public long? EditedByPersonId { get; set; }
    public DateTime? EditedByPersonAt { get; set; }
    public string? SuggestionJson { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    /// <summary>Why the note needs checking (a linked file changed), or null.</summary>
    public string? NeedsChecking { get; set; }
}

/// <summary>What one recall gave an agent: the notes, as they read at that moment.</summary>
public class AgentMemoryReadDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long AgentUserId { get; set; }
    public string Task { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int Matched { get; set; }
    public string ItemsJson { get; set; } = "[]";
}

/// <summary>A connected Git repository whose map is kept as wiki pages.</summary>
public class CodeMapDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string RepoUrl { get; set; } = "";
    public string Branch { get; set; } = "main";
    /// <summary>The read token, encrypted with data protection. Never returned.</summary>
    public string? TokenProtected { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long? WikiSpaceId { get; set; }
    public string? LastCommit { get; set; }
    /// <summary>File path to content id at the last refresh: tells which files changed since.</summary>
    public string FilesJson { get; set; } = "{}";
    public DateTime? LastCheckedAt { get; set; }
    /// <summary>never, ok or failed.</summary>
    public string Status { get; set; } = "never";
    public string? Error { get; set; }
    public DateTime? DeletedAt { get; set; }
}

/// <summary>One entry of a map's access list: a person (or agent) or a team.</summary>
public class CodeMapAccessDb
{
    public long Id { get; set; }
    public long CodeMapId { get; set; }
    public long? UserId { get; set; }
    public string? TeamKey { get; set; }
    public string Role { get; set; } = "viewer";
}

public class CodeMapPageDb
{
    public long Id { get; set; }
    public long CodeMapId { get; set; }
    /// <summary>architecture, flows or module:name.</summary>
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public long WikiPageId { get; set; }
    public string SourcesHash { get; set; } = "";
    public string SourcesJson { get; set; } = "[]";
    /// <summary>The page as ValuePulse last wrote it (without the commit line): a different page text means a person edited it.</summary>
    public string GeneratedHtml { get; set; } = "";
    public string WrittenHtml { get; set; } = "";
    public string? SuggestionHtml { get; set; }
    public string? Commit { get; set; }
    public string? DiagramSvg { get; set; }
    public string? DiagramSource { get; set; }
    public string? DiagramDescription { get; set; }
}

public class CodeMapRefreshDb
{
    public long Id { get; set; }
    public long CodeMapId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string? FromCommit { get; set; }
    public string? ToCommit { get; set; }
    public string Status { get; set; } = "ok";
    public string? Error { get; set; }
    public string Trigger { get; set; } = "manual";
    public string ChangesJson { get; set; } = "[]";
}
