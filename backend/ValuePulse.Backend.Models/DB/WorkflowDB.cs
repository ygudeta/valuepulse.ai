using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ValuePulse.Backend.Models.API.Workflow;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.Models.DB
{
    /// <summary>
    /// Represents a data access workflow request in the database.
    /// Properties match the VPTypeWorkflows.WorkflowFull source of truth.
    /// </summary>
    [Table("Workflows")]
    public class WorkflowDB : IBase
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }

        public long CompanyId { get; set; }
        public CompanyDB Company { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        [Required]
        public string Status { get; set; } // "pending", "approved", "expired", "rejected", "escalated"

        public long OwnerId { get; set; }
        public UserDB Owner { get; set; }

        /// <summary>"product" (a request for a new data product: initiative, ROI) or "access" (read-only access to a data
        /// product or asset for the requester, granted on approval).</summary>
        [MaxLength(16)]
        public string Type { get; set; } = "product";

        /// <summary>Access requests: the level asked for ("read").</summary>
        [MaxLength(16)]
        public string? AccessLevel { get; set; }

        /// <summary>Access requests: how long the access is wanted for.</summary>
        public int? RequestedDays { get; set; }

        /// <summary>Access requests: the grant made on approval.</summary>
        public Guid? GrantId { get; set; }

        public long ProductId { get; set; }
        public ProductDB Product { get; set; }

        [Required]
        public string Initiative { get; set; }

        [Required]
        public string Justification { get; set; }

        public string? Efficacy { get; set; }

        public double Escalated { get; set; }

        // --- TYPED JSONB PROPERTIES ---
        // EF Core uses the ValueConverters in AppDbContext to map these to JSONB columns.

        [Column(TypeName = "jsonb")]
        public RoiPayload? Roi { get; set; }

        [Column(TypeName = "jsonb")]
        public SavingPayload? Saving { get; set; }

        /// <summary>
        /// Maps to "ApprovalJson" column in DB via DbContext configuration.
        /// </summary>
        [Column(TypeName = "jsonb")]
        public WorkflowApprovalOperation? Approval { get; set; }

        /// <summary>
        /// Maps to "RejectionJson" column in DB via DbContext configuration.
        /// </summary>
        [Column(TypeName = "jsonb")]
        public WorkflowOperation? Rejection { get; set; }
    }
}