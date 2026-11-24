using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>Per-resource permission grant (principals + permission keys). Scoped by <see cref="CompanyId"/>.</summary>
public class ResourceGrantDb
{
    public Guid Id { get; set; }

    public long CompanyId { get; set; }

    [ForeignKey(nameof(CompanyId))]
    public CompanyDB? Company { get; set; }

    /// <summary>Discriminator, e.g. <c>product</c>, <c>explorer</c>, <c>user_delegate</c>.</summary>
    [Required, MaxLength(64)]
    public string ResourceKind { get; set; } = "";

    /// <summary>Target resource id (numeric entities stored as decimal string).</summary>
    [Required, MaxLength(512)]
    public string ResourceId { get; set; } = "";

    [Required, MaxLength(256)]
    public string Name { get; set; } = "";

    public string? Note { get; set; }

    [Required, MaxLength(64)]
    public string Status { get; set; } = "active";

    public long OwnerUserId { get; set; }

    [ForeignKey(nameof(OwnerUserId))]
    public UserDB? OwnerUser { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime? Expiry { get; set; }

    /// <summary>Last time this grant actually let someone open the resource (throttled; null = never used).</summary>
    public DateTime? LastUsedUtc { get; set; }

    public List<ResourceGrantPermissionDb> Permissions { get; set; } = [];
    public List<ResourceGrantPrincipalDb> Principals { get; set; } = [];
}
