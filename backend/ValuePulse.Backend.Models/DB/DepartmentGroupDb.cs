using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A group (a role, or an Access Management team) tagged to a department: its members can find the data products
/// tagged with that department ("find"), or also read their data ("read", Internal products only). A group can be
/// tagged to several departments (cross-department access).
/// </summary>
public class DepartmentGroupDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>The company department's id (Company.Departments)</summary>
    [Required, MaxLength(64)] public string DepartmentId { get; set; } = "";
    /// <summary>role | team</summary>
    [Required, MaxLength(8)] public string GroupKind { get; set; } = "role";
    /// <summary>Role id, or team key</summary>
    [Required, MaxLength(64)] public string GroupId { get; set; } = "";
    /// <summary>find | read</summary>
    [Required, MaxLength(8)] public string Level { get; set; } = "find";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
