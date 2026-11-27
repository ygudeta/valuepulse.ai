using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.Graph.Semantic
{

    /// <summary>
    /// The root container for the Business Knowledge Graph.
    /// </summary>
    public class BusinessOntology
    {
        public string Domain { get; set; } // e.g., "Genomics", "Healthcare"
        public string Description { get; set; }
        public List<BusinessEntity> Entities { get; set; } = new();
        public List<SemanticEdge> Relationships { get; set; } = new();
        /// <summary>Operating rules decisions must respect (crew duty limits, driver hours, labor rules); certified with the ontology.</summary>
        public List<DecisionRule> Rules { get; set; } = new();
    }

    /// <summary>
    /// A decision rule: data the DecisionIQ solver compiles into constraints. `Kind` is one of the solver's rule shapes
    /// (qualification, max_duty_span, min_rest_before_duty, max_work_rolling, ...); `Params` holds its limit, window and
    /// lookup table. Rules often come from a rule pack (FAA Part 117, FMCSA Hours of Service) and cite their source.
    /// </summary>
    public class DecisionRule
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string Kind { get; set; } = "";
        /// <summary>Entity key the rule applies to (e.g. the Crew Member entity).</summary>
        public string AppliesTo { get; set; } = "";
        /// <summary>hard = never broken; soft = allowed at a penalty.</summary>
        public string Severity { get; set; } = "hard";
        public double? Penalty { get; set; }
        public bool Enabled { get; set; } = true;
        public string? Pack { get; set; }
        public string? Citation { get; set; }
        public string? Source { get; set; }
        /// <summary>{limit, unit, windowHours, measure, table: [{from, to, limit | limits}]}</summary>
        public System.Text.Json.JsonElement? Params { get; set; }
        public string? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    /// <summary>
    /// Represents a high-level business concept (e.g., "Patient", "Order").
    /// An entity might map to one or more physical tables.
    /// </summary>
    public class BusinessEntity
    {
        public string Id { get; set; }
        public string ShortId { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Symbol { get; set; }
        public string Color { get; set; }

        /// <summary>
        /// Categorization: "Event", "Person", "Place", "Object", "Document"
        /// </summary>
        public string Type { get; set; }

        /// <summary>
        /// The physical tables that compose this entity.
        /// Useful if you merge "OrderHeader" and "OrderLines" into one Entity.
        /// </summary>
        public List<string> MappedTableIds { get; set; } = new();

        public List<EntityAttribute> KeyAttributes { get; set; } = new();

        /// <summary>Human review state of this AI-generated entity (null = never reviewed, still as the AI suggested it).</summary>
        public EntityReview? Review { get; set; }
    }

    /// <summary>Who last edited and/or reviewed an ontology entity.</summary>
    public class EntityReview
    {
        /// <summary>True once a person has checked the entity (editing it also counts).</summary>
        public bool Reviewed { get; set; }
        public string? ReviewedBy { get; set; }
        public long? ReviewedById { get; set; }
        public DateTime? ReviewedAt { get; set; }

        /// <summary>True when a person changed the entity, its attributes or its relationships.</summary>
        public bool Edited { get; set; }
        public string? EditedBy { get; set; }
        public DateTime? EditedAt { get; set; }
    }

    public class EntityAttribute
    {
        public string Name { get; set; } // e.g., "Case ID"
        public string DataType { get; set; }
        public string Description { get; set; }
        /// <summary>Physical column of the entity's mapped table this attribute reads (e.g. "case_id"). Null for unmapped entities.</summary>
        public string Column { get; set; }
    }

    /// <summary>
    /// A semantic verb connecting two entities.
    /// Replaces "Left Join" with business meaning.
    /// </summary>
    public class SemanticEdge
    {
        public string SourceEntityId { get; set; }
        public string TargetEntityId { get; set; }

        /// <summary>
        /// The active verb. E.g., "PLACED", "DIAGNOSED_WITH", "HAS_PROFILE"
        /// </summary>
        public string RelationshipVerb { get; set; }

        /// <summary>
        /// The inverse verb. E.g., "PLACED_BY", "BELONGS_TO"
        /// </summary>
        public string InverseVerb { get; set; }

        /// <summary>
        /// Business description of the link.
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// 1:1, 1:N, N:M
        /// </summary>
        public string Cardinality { get; set; }

        /// <summary>
        /// The columns the relationship joins on, when the tables can't say it themselves (no declared keys, as in
        /// most lakehouse tables, or differently named columns: flight.assigned_tail = aircraft.tail_number).
        /// Source column belongs to the source entity's table, target column to the target's. Empty = resolve from
        /// declared keys and saved joins.
        /// </summary>
        public List<JoinColumnPair> JoinColumns { get; set; }
    }

    public class JoinColumnPair
    {
        public string SourceColumn { get; set; }
        public string TargetColumn { get; set; }
    }
}


