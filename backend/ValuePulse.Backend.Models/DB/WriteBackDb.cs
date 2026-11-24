using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A view or table created in a source system from Explorer's grid (Sigma-style write-back): what was created, from
/// which table and query, by whom. It is the audit trail and the lineage edge source table → saved object.
/// </summary>
public class WriteBackDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    /// <summary>The catalog table the query ran on (its repository id).</summary>
    [MaxLength(200)] public string SourceRepositoryId { get; set; } = "";
    /// <summary>view | table</summary>
    [MaxLength(10)] public string Kind { get; set; } = "";
    /// <summary>Fully qualified name as created, e.g. public.revenue_by_route.</summary>
    [MaxLength(300)] public string Target { get; set; } = "";
    /// <summary>The statement that ran (CREATE VIEW … AS …).</summary>
    public string Statement { get; set; } = "";
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}
