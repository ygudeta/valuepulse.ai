using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// Where a company's Work IQ files are stored: "local" (development), "azure" (Azure Blob Storage) or "s3" (Amazon S3
/// or an S3-compatible service). Set by a company admin. Secret settings are never returned to the client.
/// </summary>
public class WorkIqStorageSettingsDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    [ForeignKey(nameof(CompanyId))] public CompanyDB? Company { get; set; }

    [Required, MaxLength(16)] public string Provider { get; set; } = "local";

    /// <summary>Provider settings: azure {connectionString | accountName+accountKey | serviceUri+sasToken, container, prefix};
    /// s3 {region, bucket, accessKeyId, secretAccessKey, serviceUrl?, forcePathStyle?, prefix}.</summary>
    [Column(TypeName = "jsonb")] public Dictionary<string, string?> Settings { get; set; } = new();

    [MaxLength(32)] public string Status { get; set; } = "untested";
    public string? LastError { get; set; }
    public DateTime? LastTestedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>A Work IQ folder or file. Private to its owner unless shared; public only through a link token.</summary>
public class WorkIqFileDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    [ForeignKey(nameof(CompanyId))] public CompanyDB? Company { get; set; }
    public long OwnerUserId { get; set; }

    /// <summary>Containing folder; null = the owner's root ("My files").</summary>
    public Guid? ParentId { get; set; }

    [Required, MaxLength(255)] public string Name { get; set; } = "";
    /// <summary>folder | document | spreadsheet | presentation | pdf | other</summary>
    [Required, MaxLength(16)] public string Kind { get; set; } = "other";
    [MaxLength(128)] public string? ContentType { get; set; }
    public long Size { get; set; }

    /// <summary>Object key in the store, and which store holds it (a later provider change does not orphan old files).</summary>
    [MaxLength(512)] public string? StorageKey { get; set; }
    [MaxLength(16)] public string? StorageProvider { get; set; }
    public int Version { get; set; }
    /// <summary>Local storage with a cloud copy: the highest version already copied to the cloud connection.</summary>
    public int SyncedVersion { get; set; }

    public bool Starred { get; set; }
    public DateTime? TrashedAt { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public long? UpdatedBy { get; set; }
    public DateTime? LastOpenedAt { get; set; }

    /// <summary>Public link: off (null) by default. When set, anyone with the token can open the file without signing in.</summary>
    [MaxLength(64)] public string? PublicToken { get; set; }
    /// <summary>viewer | commenter | editor</summary>
    [MaxLength(16)] public string? PublicRole { get; set; }
    public DateTime? PublicSince { get; set; }

    /// <summary>Docs-style document tabs: a tab after the first is its own file whose parent (and <see cref="TabOfId"/>) is
    /// the document; it shares the document's access, is never listed on its own and goes with it to the trash.</summary>
    public Guid? TabOfId { get; set; }
    public int TabOrder { get; set; }
    /// <summary>The tab's name (on the document itself: its first tab's name; null = "Tab 1").</summary>
    [MaxLength(80)] public string? TabName { get; set; }
}

/// <summary>A file or folder shared with one person, or with a team (Access Management) when <see cref="TeamKey"/> is set
/// (then UserId is 0): everyone in the team and its sub-teams gets the role. Sharing a folder covers everything inside it.</summary>
public class WorkIqShareDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public Guid FileId { get; set; }
    [ForeignKey(nameof(FileId))] public WorkIqFileDb? File { get; set; }
    public long UserId { get; set; }
    /// <summary>A team share (Arango AccessTeam key); null for a person.</summary>
    [MaxLength(64)] public string? TeamKey { get; set; }
    /// <summary>owner | editor | commenter | viewer</summary>
    [Required, MaxLength(16)] public string Role { get; set; } = "viewer";
    /// <summary>The person's own star (the owner's star lives on the file).</summary>
    public bool Starred { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>One saved version of a WorkIQ file (the bytes stay in the store under the versioned key).</summary>
public class WorkIqFileVersionDb
{
    public long Id { get; set; }
    public Guid FileId { get; set; }
    [ForeignKey(nameof(FileId))] public WorkIqFileDb? File { get; set; }
    public int Version { get; set; }
    public long Size { get; set; }
    [MaxLength(512)] public string StorageKey { get; set; } = "";
    [MaxLength(32)] public string StorageProvider { get; set; } = "local";
    /// <summary>Null for a save through a public editor link.</summary>
    public long? CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    /// <summary>"created", "saved", "restored" (from version N), "copied".</summary>
    [MaxLength(64)] public string? Note { get; set; }
}

/// <summary>One person's history with a file: when they last opened and edited it (reasons on Home; "new" when shared and never opened).</summary>
public class WorkIqUserFileDb
{
    public long Id { get; set; }
    public Guid FileId { get; set; }
    [ForeignKey(nameof(FileId))] public WorkIqFileDb? File { get; set; }
    public long UserId { get; set; }
    public DateTime? OpenedAt { get; set; }
    public DateTime? EditedAt { get; set; }
}

/// <summary>A person's own label (as in Gmail), with a colour.</summary>
public class WorkIqLabelDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(80)] public string Name { get; set; } = "";
    [MaxLength(16)] public string Color { get; set; } = "#5B8DEF";
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}

public class WorkIqFileLabelDb
{
    public long Id { get; set; }
    public long LabelId { get; set; }
    [ForeignKey(nameof(LabelId))] public WorkIqLabelDb? Label { get; set; }
    public Guid FileId { get; set; }
    [ForeignKey(nameof(FileId))] public WorkIqFileDb? File { get; set; }
}

/// <summary>
/// A computer syncing a local folder with WorkIQ (WorkIQ for desktop). Paired with a one-time code; afterwards it
/// authenticates with a device token (only its hash is stored). Its files live in RootFolderId, shown under Computers.
/// </summary>
public class WorkIqDeviceDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(40)] public string? Platform { get; set; }
    [MaxLength(400)] public string? LocalPath { get; set; }
    public Guid? RootFolderId { get; set; }
    /// <summary>Pairing: a short code shown in WorkIQ, valid for 10 minutes, used once.</summary>
    [MaxLength(16)] public string? PairCode { get; set; }
    public DateTime? PairExpiresAt { get; set; }
    [MaxLength(128)] public string? TokenHash { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? PairedAt { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public int FilesSynced { get; set; }
    public long BytesSynced { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>
/// A company's own template (uploaded by an admin, or saved from a WorkIQ file). Its bytes live in the company's WorkIQ
/// storage (StorageProvider / StorageKey); New › From a template copies them into a new file.
/// </summary>
public class WorkIqTemplateDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>document | spreadsheet | presentation | pdf</summary>
    [MaxLength(20)] public string Kind { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(400)] public string? Description { get; set; }
    [MaxLength(10)] public string Extension { get; set; } = "";
    [MaxLength(400)] public string StorageKey { get; set; } = "";
    [MaxLength(40)] public string StorageProvider { get; set; } = "local";
    public long Size { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Downstream lineage: a WorkIQ file or wiki page built from a data product / asset (or a table). Written when PulseIQ
/// puts research or a dataset from added sources into a file, and when a wiki page links to a product or table.
/// PulseBI boards are read from their own sources instead.
/// </summary>
public class AssetLinkDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>product | table</summary>
    [MaxLength(20)] public string SourceKind { get; set; } = "";
    [MaxLength(200)] public string SourceId { get; set; } = "";
    /// <summary>workiq_file | wiki_page</summary>
    [MaxLength(20)] public string TargetKind { get; set; } = "";
    [MaxLength(64)] public string TargetId { get; set; } = "";
    /// <summary>research | dataset | written | linked</summary>
    [MaxLength(20)] public string How { get; set; } = "";
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>Someone asked a file's owner for access ("Request access"): pending until the owner approves or denies it.</summary>
public class WorkIqAccessRequestDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public Guid FileId { get; set; }
    public long RequesterId { get; set; }
    /// <summary>viewer | commenter | editor</summary>
    [Required, MaxLength(16)] public string Role { get; set; } = "viewer";
    [MaxLength(1000)] public string? Message { get; set; }
    /// <summary>pending | approved | denied</summary>
    [Required, MaxLength(16)] public string Status { get; set; } = "pending";
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public long? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
}

/// <summary>A comment on a WorkIQ file (Docs-style): a thread (ParentId null) or a reply, anchored to a place in the
/// file (JSON: Word selection, sheet + cell, slide, PDF page, with the quoted text). Kept apart from the file's bytes so
/// replies, resolve, edits and mentions work the same for every file type.</summary>
public class WorkIqCommentDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public Guid FileId { get; set; }
    public Guid? ParentId { get; set; }
    public long AuthorId { get; set; }
    [Required, MaxLength(8000)] public string Text { get; set; } = "";
    /// <summary>Where it points (threads only): {"kind":"word|cell|slide|page","label":"…","quote":"…",…}</summary>
    [MaxLength(4000)] public string? Anchor { get; set; }
    /// <summary>People @mentioned (comma-separated ids).</summary>
    [MaxLength(1000)] public string? Mentions { get; set; }
    /// <summary>Assigned to (threads): a person who must act on it.</summary>
    public long? AssigneeId { get; set; }
    public bool Resolved { get; set; }
    public long? ResolvedBy { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? EditedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}
