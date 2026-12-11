using System.ComponentModel.DataAnnotations.Schema;
using ValuePulse.Backend.Models.API.Enum; 
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Products;

namespace ValuePulse.Backend.Models.DB
{

    public class JobExecution
    {
        public long Id { get; set; }

        public long CompanyId { get; set; }

        // Hierarchy Support
        public long? ParentJobId { get; set; }
        [ForeignKey("ParentJobId")]
        public virtual JobExecution ParentJob { get; set; }
        public virtual ICollection<JobExecution> ChildJobs { get; set; } = new List<JobExecution>();

        public long? ConnectionId { get; set; }
        [ForeignKey("ConnectionId")]
        public ConnectionDB Connection { get; set; }

        public long? ProductId { get; set; }
        [ForeignKey("ProductId")]
        public virtual ProductDB Product { get; set; }

        // NEW: Support for BI Board tracking
        public string? BoardId { get; set; } // ArangoDB Keys are strings

        public string? TableId { get; set; }
        public string HangfireJobId { get; set; }

        public string JobName { get; set; }
        public JobType JobType { get; set; }
        public JobStatus Status { get; set; }
        public string? Error { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        public long? DurationMs { get; set; }
    }


    public enum JobType
    {
        // Table Pipeline
        MetadataExtraction,
        SemanticAnalysis,
        TableSummaryGeneration,
        ColumnClassification,
        KpiGeneration,
        ProfilingSetup,
        Vectorization,
        LineageExtraction,
        QualityRuleGeneration,

        // Product Pipeline
        ProductDiscovery,
        RelationshipDiscovery,
        OntologyGeneration,
        GlossaryGeneration,

        // BI Pipeline
        DashboardRefresh, // Parent Job
        WidgetRefresh     // Child Task
    }
}