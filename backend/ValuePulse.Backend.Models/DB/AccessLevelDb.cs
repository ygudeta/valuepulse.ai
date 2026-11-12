using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A company-defined, reusable bundle of permissions for one resource kind (e.g. a "Finance Auditor" level for
/// data products), offered next to the built-in levels (Viewer, Analyst, Editor, Steward) when granting access.
/// Grants store the permission keys themselves, so changing a level later does not alter existing grants.
/// </summary>
public class AccessLevelDb
{
    public Guid Id { get; set; }

    public long CompanyId { get; set; }

    [ForeignKey(nameof(CompanyId))]
    public CompanyDB? Company { get; set; }

    /// <summary>Resource kind the level applies to, e.g. <c>product</c>.</summary>
    [Required, MaxLength(64)]
    public string ResourceKind { get; set; } = "product";

    [Required, MaxLength(60)]
    public string Name { get; set; } = "";

    [MaxLength(240)]
    public string? Description { get; set; }

    public List<string> PermissionKeys { get; set; } = new();

    public long CreatedById { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}
