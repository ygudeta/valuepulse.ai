using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// One access to (or change of access on) a resource, for the Audit tab: who, what action, allowed or denied,
/// through what (owner, a grant, a role), from where. Repeated identical accesses are collapsed (see AccessEventLog).
/// </summary>
public class AccessEventDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }

    [Required, MaxLength(64)] public string ResourceKind { get; set; } = "";
    [Required, MaxLength(512)] public string ResourceId { get; set; } = "";

    public long? UserId { get; set; }

    /// <summary>Permission key used (e.g. productDetailsRead) or a change event (grant.create, grant.revoke...).</summary>
    [Required, MaxLength(96)] public string Action { get; set; } = "";

    public bool Allowed { get; set; }

    /// <summary>owner | grant | open | not-granted | no-role-permission | change</summary>
    [MaxLength(32)] public string? Via { get; set; }

    public Guid? GrantId { get; set; }

    /// <summary>Free text for change events (e.g. "Analyst · Data Analysts, expires Dec 9").</summary>
    [MaxLength(512)] public string? Detail { get; set; }

    [MaxLength(64)] public string? Ip { get; set; }
    [MaxLength(256)] public string? UserAgent { get; set; }

    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}
