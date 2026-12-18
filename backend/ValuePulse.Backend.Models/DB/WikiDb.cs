using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A wiki space (Engineering, Finance…): its own page tree. Company-wide (everyone reads) or restricted to members.</summary>
public class WikiSpaceDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(500)] public string? Description { get; set; }
    [MaxLength(64)] public string Icon { get; set; } = "solar--book-bookmark-bold-duotone";
    [MaxLength(16)] public string Color { get; set; } = "#5B8DEF";
    /// <summary>"company" (all company users can read) or "restricted" (members only).</summary>
    [MaxLength(16)] public string Visibility { get; set; } = "company";
    public long OwnerUserId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? ArchivedAt { get; set; }
}

public class WikiSpaceMemberDb
{
    public long Id { get; set; }
    public long SpaceId { get; set; }
    [ForeignKey(nameof(SpaceId))] public WikiSpaceDb? Space { get; set; }
    /// <summary>The person, or 0 when the member is a group (a role).</summary>
    public long UserId { get; set; }
    /// <summary>A role of the company (Roles page) used as a group: everyone with that role gets Role.</summary>
    public long? GroupRoleId { get; set; }
    /// <summary>owner | editor | viewer</summary>
    [MaxLength(16)] public string Role { get; set; } = "viewer";
}

/// <summary>A wiki page: nested under a parent page, ordered in the sidebar, typed, owned, optionally verified.</summary>
public class WikiPageDb
{
    public long Id { get; set; }
    public long SpaceId { get; set; }
    [ForeignKey(nameof(SpaceId))] public WikiSpaceDb? Space { get; set; }
    public long? ParentId { get; set; }
    public int Order { get; set; }
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    /// <summary>overview | guide | reference | troubleshooting</summary>
    [MaxLength(24)] public string Type { get; set; } = "guide";
    [MaxLength(80)] public string? Category { get; set; }
    [MaxLength(300)] public string? Summary { get; set; }
    public string ContentHtml { get; set; } = "";
    /// <summary>Plain text of the page (search, PulseIQ).</summary>
    public string ContentText { get; set; } = "";
    public long OwnerUserId { get; set; }
    public bool Verified { get; set; }
    public long? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }
    /// <summary>When the owner should review it again (stale after this).</summary>
    public DateTime? ReviewBy { get; set; }
    public int Version { get; set; } = 1;
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public long? UpdatedBy { get; set; }
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? TrashedAt { get; set; }
}

public class WikiPageVersionDb
{
    public long Id { get; set; }
    public long PageId { get; set; }
    [ForeignKey(nameof(PageId))] public WikiPageDb? Page { get; set; }
    public int Version { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    public string ContentHtml { get; set; } = "";
    public long? CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    [MaxLength(64)] public string? Note { get; set; }
}

/// <summary>A comment on a wiki page. A thread is a comment with no parent; replies point at it. A passage comment keeps the quoted text (and a little context) so it survives edits of the page.</summary>
public class WikiCommentDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long PageId { get; set; }
    public Guid? ParentId { get; set; }
    public long AuthorId { get; set; }
    [MaxLength(8000)] public string Text { get; set; } = "";
    /// <summary>Ids of the people mentioned (comma separated), parsed on the server.</summary>
    [MaxLength(400)] public string? Mentions { get; set; }
    /// <summary>The passage the thread is about (null: a comment on the whole page).</summary>
    [MaxLength(600)] public string? Quote { get; set; }
    [MaxLength(80)] public string? Prefix { get; set; }
    [MaxLength(80)] public string? Suffix { get; set; }
    /// <summary>Where the passage starts, counted in characters of the page text with whitespace dropped. Picks the right match when the quote repeats.</summary>
    public int? Offset { get; set; }
    public bool Resolved { get; set; }
    public long? ResolvedBy { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? EditedAt { get; set; }
    /// <summary>Soft delete; DeletedBy tells who (the author, or an owner removing someone else's comment).</summary>
    public DateTime? DeletedAt { get; set; }
    public long? DeletedBy { get; set; }
}

public class WikiCommentReactionDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public Guid CommentId { get; set; }
    public long UserId { get; set; }
    [MaxLength(16)] public string Emoji { get; set; } = "";
}

/// <summary>A person's own choice to follow (or stop following) a page. Without a row, the page's owner follows.</summary>
public class WikiFollowDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PageId { get; set; }
    public long UserId { get; set; }
    public bool Following { get; set; }
}

/// <summary>One in-app notification about a wiki page. Repeats while unread are folded into one entry (Count).</summary>
public class WikiNotificationDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    public long PageId { get; set; }
    public Guid? ThreadId { get; set; }
    public long? ActorId { get; set; }
    /// <summary>mention | reply | update</summary>
    [MaxLength(16)] public string Kind { get; set; } = "";
    [MaxLength(300)] public string Text { get; set; } = "";
    public int Count { get; set; } = 1;
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
}
