using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    public class SemanticViewVertex : ArangoVertex
    {
        public string TableId { get; set; }
        public int Version { get; set; }
        public string Status { get; set; } // "seeding", "validated", "active"
        public string Method { get; set; } // "heuristic", "llm", "heuristic+llm+stats"
        public string Label { get; set; }
        public string Description { get; set; }

        public List<Measure> Measures { get; set; } = new();
        public List<Dimension> Dimensions { get; set; } = new();
        public List<Dimension> TableColumns { get; set; } = new();
        public List<Relationship> Relationships { get; set; } = new();
        public List<Kpi> Kpis { get; set; } = new();

        public Health Health { get; set; }
        public Provenance Provenance { get; set; } 

        /// <summary>
        /// Defines what a single row represents in natural language.
        /// Example: "One row per Sales Order Line Item".
        /// Critical for AI to prevent "Fan-Trap" aggregation errors.
        /// </summary>
        public string RowGranularity { get; set; }

        /// <summary>
        /// The list of columns that form the unique identifier (Composite Key).
        /// Used by AI to determine correct GROUP BY grains.
        /// </summary>
        public List<string> UniqueKey { get; set; } = new();

        /// <summary>
        /// A repository of "Golden Record" queries that are known to be valid.
        /// Used for Few-Shot prompting to teach the AI valid syntax and business logic.
        /// </summary>
        public List<GoldenQuery> SampleQueries { get; set; } = new(); 

        /// <summary>
        /// Apache Ossie interchange state ValuePulse does not model itself (other vendors' extensions, unique keys,
        /// model-level extensions), kept so an Ossie import → export round trip loses nothing.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public OssieInterop? Ossie { get; set; }

        /// <summary>
        /// Pending edits (saved from Ossie YAML) that are not live yet. The live Measures/Dimensions/Relationships stay
        /// what was last certified until the draft is certified.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SemanticViewDraft? Draft { get; set; }

        /// <summary>Who last certified the live semantics (applied a draft), and when.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? CertifiedBy { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CertifiedByName { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTime? CertifiedAt { get; set; }

        // Navigational Properties (Not always persisted to Graph, used in DTOs)
        public TableVertex Table { get; set; }
        public List<ColumnVertex> Columns { get; set; }
    }

    public class Measure
    {
        public string Name { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public string DataType { get; set; }
        public string Expression { get; set; } // e.g., "SUM(amount)"
        public bool IsValid { get; set; }
        public DataClassification Classification { get; set; }
        public List<string> Synonyms { get; set; } = new();

        /// <summary>
        /// Set only on in-memory copies built for dashboard generation: where this business metric comes from
        /// ("saved KPI", "glossary"). Never stored on the semantic view.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? BusinessSource { get; set; }

        /// <summary>Ossie round-trip state (other vendors' extensions, other dialects, model scope).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public OssieInterop? Ossie { get; set; }
    }

    public class Dimension
    {
        public string Name { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public string DataType { get; set; } // "string", "date", "boolean"
        public bool IsTimeHierarchy { get; set; }
        public string Expression { get; set; } // e.g., "CASE WHEN..."

        

        /// <summary>
        /// The primary physical column driving this dimension. 
        /// Used for UI highlighting and simple lineage.
        /// </summary>
        public string SourceColumn { get; set; }

        /// <summary>
        /// Complete list of physical columns used in the expression.
        /// Supports complex lineage for multi-column derivations.
        /// </summary>
        public List<string> SourceColumns { get; set; } = new();

        /// <summary>
        /// The strategy used to derive this dimension.
        /// Values: "Physical", "Binning", "Relative", "TimeGrain", "Lookup", "Extraction"
        /// </summary>
        public string DerivationType { get; set; } 

        public bool IsValid { get; set; }
        public DataClassification Classification { get; set; }
        public List<string> Synonyms { get; set; } = new();

        /// <summary>Ossie round-trip state (other vendors' extensions, other dialects).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public OssieInterop? Ossie { get; set; }
    }

    public class Relationship
    {
        public string Name { get; set; }
        public string TargetTableId { get; set; } 
        public string JoinExpression { get; set; }

        /// <summary>
        /// "Verified" (Foreign Key) or "Inferred" (AI/Name Match).
        /// </summary>
        public string Confidence { get; set; }
        public string Description { get; set; }

      

        /// <summary>
        /// Statistical overlap between keys (0.0 to 1.0).
        /// High scores (e.g. >0.9) indicate a reliable join. 
        /// Low scores warn the AI of potential data loss.
        /// </summary>
        public double OverlapScore { get; set; }

        /// <summary>
        /// The join cardinality: "OneToOne", "OneToMany", "ManyToOne", "ManyToMany".
        /// Critical for determining if metrics need to be re-aggregated.
        /// </summary>
        public string Cardinality { get; set; }

        /// <summary>Ossie round-trip state (other vendors' extensions).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public OssieInterop? Ossie { get; set; }
    }

    public class Kpi
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string Expression { get; set; }
        public string Sql { get; set; }
        public bool IsValid { get; set; }
    }

    /// <summary>
    /// Represents a validated SQL query example ("Shot") for AI training.
    /// </summary>
    public class GoldenQuery
    {
        public string Intent { get; set; } 
        public string Sql { get; set; }    
        public bool IsVerified { get; set; }
        public double ExecutionTimeMs { get; set; }
    }

    public class Health
    {
        public DateTime? LastProfiledAt { get; set; }
        public double CompletenessScore { get; set; }
    }

    public class Provenance
    {
        public string SourceSystem { get; set; }
        public string SourceTable { get; set; }
    }

    public class SemanticRelationshipDto
    {
        public string Name { get; set; }
        public string TargetTableId { get; set; }

        // This matches what the UI expects ("expression")
        public string Expression { get; set; }

        public string Confidence { get; set; }
        public string Description { get; set; }
        public double OverlapScore { get; set; }
        public string Cardinality { get; set; }
    }
}