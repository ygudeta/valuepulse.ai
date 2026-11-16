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
}

/// <summary>A file or folder shared with one person. Sharing a folder covers everything inside it.</summary>
public class WorkIqShareDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public Guid FileId { get; set; }
    [ForeignKey(nameof(FileId))] public WorkIqFileDb? File { get; set; }
    public long UserId { get; set; }
    /// <summary>owner | editor | commenter | viewer</summary>
    [Required, MaxLength(16)] public string Role { get; set; } = "viewer";
    /// <summary>The person's own star (the owner's star lives on the file).</summary>
    public bool Starred { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}
