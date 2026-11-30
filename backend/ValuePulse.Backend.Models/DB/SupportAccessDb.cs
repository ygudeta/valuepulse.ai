using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// An organisation's permission for the provider (back office) to enter it as an administrator, for a limited time.
/// The provider can open the organisation only while a grant is active; revoking it ends any visit at once.
/// </summary>
public class SupportAccessGrantDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long GrantedByUserId { get; set; }
    public DateTime GrantedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public long? RevokedByUserId { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
}
