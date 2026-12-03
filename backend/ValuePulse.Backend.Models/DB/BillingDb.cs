using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A price plan the provider charges organisations on: a monthly base fee plus unit rates on usage metrics, each with
/// an included allowance. Rates live in <see cref="RatesJson"/>: [{ metric, price, per, included }].
/// </summary>
public class BillingPlanDb
{
    public Guid Id { get; set; }
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(500)] public string? Description { get; set; }
    [Required, MaxLength(3)] public string Currency { get; set; } = "USD";
    [Column(TypeName = "numeric(14,2)")] public decimal BaseFee { get; set; }
    [Column(TypeName = "jsonb")] public string RatesJson { get; set; } = "[]";
    public bool Archived { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>Which plan an organisation is billed on, with an optional discount.</summary>
public class TenantBillingDb
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)] public long CompanyId { get; set; }
    public Guid? PlanId { get; set; }
    [Column(TypeName = "numeric(5,2)")] public decimal DiscountPercent { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// One organisation's month, frozen: the usage and the plan as they were, the charge lines and the total. Once
/// final it isn't recalculated, so past bills don't change when things are deleted or prices move.
/// </summary>
public class UsageStatementDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>first day of the month (UTC)</summary>
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    [MaxLength(200)] public string CompanyName { get; set; } = "";
    [MaxLength(120)] public string? PlanName { get; set; }
    [MaxLength(3)] public string Currency { get; set; } = "USD";
    [Column(TypeName = "jsonb")] public string UsageJson { get; set; } = "{}";
    [Column(TypeName = "jsonb")] public string PlanJson { get; set; } = "{}";
    [Column(TypeName = "jsonb")] public string LinesJson { get; set; } = "[]";
    [Column(TypeName = "numeric(14,2)")] public decimal Subtotal { get; set; }
    [Column(TypeName = "numeric(14,2)")] public decimal Discount { get; set; }
    [Column(TypeName = "numeric(14,2)")] public decimal Total { get; set; }
    /// <summary>final (frozen at month end or by hand)</summary>
    [MaxLength(16)] public string Status { get; set; } = "final";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(120)] public string? CreatedBy { get; set; }
}
