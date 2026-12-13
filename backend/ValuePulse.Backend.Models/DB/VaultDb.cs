using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A credential kept for agents and people. Only the current version's value is stored, encrypted.</summary>
public class VaultSecretDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    [Required, MaxLength(80)] public string Name { get; set; } = "";
    [MaxLength(200)] public string? Description { get; set; }
    public long OwnerUserId { get; set; }
    public int Version { get; set; } = 1;
    /// <summary>Null once the secret is revoked.</summary>
    public string? Ciphertext { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime RotatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>Who may fetch a secret, what for and when.</summary>
public class VaultGrantDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public Guid SecretId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(200)] public string Purpose { get; set; } = "";
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime? LastReadAt { get; set; }
    public int? LastReadVersion { get; set; }
}

/// <summary>An account asking for access to a secret, decided on the secret's page.</summary>
public class VaultRequestDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public Guid SecretId { get; set; }
    public long UserId { get; set; }
    [Required, MaxLength(200)] public string Purpose { get; set; } = "";
    public int Hours { get; set; }
    /// <summary>pending | approved | declined</summary>
    [Required, MaxLength(16)] public string Status { get; set; } = "pending";
    public DateTime CreatedAt { get; set; }
    public long? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
}
