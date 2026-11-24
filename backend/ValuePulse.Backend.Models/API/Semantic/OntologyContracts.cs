using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Semantic
{
    // Mirrors the frontend contract (types.d.ts). Three payload shapes:
    //   - OntologyEntitiesGraph : products.ontology.json          (/ontology)
    //   - OntologyItemsGraph    : products.ontology.graph.<x>.json (/ontology/graph/{key})
    //   - OntologyItemRow[]     : /ontology/data/{key}

    public class OntologyEdge
    {
        [JsonPropertyName("source")]
        public string Source { get; set; }

        [JsonPropertyName("target")]
        public string Target { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }
    }

    public class OntologyEntityAttribute
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        /// <summary>Physical column this attribute reads. Sent by clients to pin a mapping; returned resolved.</summary>
        [JsonPropertyName("column")]
        public string Column { get; set; }

        /// <summary>
        /// True when the attribute matches a real column of the entity's table, false when it matches none
        /// (its data would always be empty), null when the entity has no table to check against.
        /// </summary>
        [JsonPropertyName("grounded")]
        public bool? Grounded { get; set; }
    }

    /// <summary>A physical column an entity's attributes can be mapped to.</summary>
    public class OntologyColumnDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }
    }

    public class OntologyEntityNode
    {
        [JsonPropertyName("key")]
        public string Key { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("attributes")]
        public List<OntologyEntityAttribute> Attributes { get; set; } = new();

        [JsonPropertyName("color")]
        public string Color { get; set; }

        [JsonPropertyName("symbol")]
        public string Symbol { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("instances")]
        public long? Instances { get; set; }

        /// <summary>Columns of the entity's mapped table (what attributes may point at). Null when unmapped.</summary>
        [JsonPropertyName("columns")]
        public List<OntologyColumnDto> Columns { get; set; }

        /// <summary>Catalog full name of the table this entity reads (its first mapped table), so people see where the data comes from.</summary>
        [JsonPropertyName("table")]
        public string? Table { get; set; }

        /// <summary>Review state: "ai" (untouched AI suggestion), "reviewed", or "edited".</summary>
        [JsonPropertyName("review")]
        public OntologyEntityReviewDto? Review { get; set; }
    }

    public class OntologyEntityReviewDto
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = "ai";
        [JsonPropertyName("by")]
        public string? By { get; set; }
        [JsonPropertyName("at")]
        public DateTime? At { get; set; }
    }

    public class OntologyCertificationDto
    {
        /// <summary>"draft" or "certified".</summary>
        [JsonPropertyName("status")]
        public string Status { get; set; } = "draft";
        [JsonPropertyName("by")]
        public string? By { get; set; }
        [JsonPropertyName("at")]
        public DateTime? At { get; set; }
        [JsonPropertyName("version")]
        public int? Version { get; set; }
    }

    public class OntologyChangeDto
    {
        [JsonPropertyName("at")]
        public DateTime At { get; set; }
        [JsonPropertyName("by")]
        public string? By { get; set; }
        [JsonPropertyName("action")]
        public string Action { get; set; } = "";
        [JsonPropertyName("summary")]
        public string Summary { get; set; } = "";
    }

    // products.ontology.json
    public class OntologyEntitiesGraph
    {
        /// <summary>Ontology version; send it back when saving so stale edits are rejected.</summary>
        [JsonPropertyName("version")]
        public int Version { get; set; } = 1;

        [JsonPropertyName("certification")]
        public OntologyCertificationDto Certification { get; set; } = new();

        /// <summary>Most recent human changes, newest first.</summary>
        [JsonPropertyName("history")]
        public List<OntologyChangeDto> History { get; set; } = new();

        [JsonPropertyName("description")]
        public string Description { get; set; }

        [JsonPropertyName("entities")]
        public List<OntologyEntityNode> Entities { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<OntologyEdge> Edges { get; set; } = new();

        /// <summary>Decision rules (crew duty limits, driver hours, labor rules) certified with the ontology.</summary>
        [JsonPropertyName("rules")]
        public List<OntologyRuleDto> Rules { get; set; } = new();
    }

    public class OntologyRuleDto
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("kind")] public string Kind { get; set; } = "";
        [JsonPropertyName("appliesTo")] public string AppliesTo { get; set; } = "";
        [JsonPropertyName("severity")] public string Severity { get; set; } = "hard";
        [JsonPropertyName("penalty")] public double? Penalty { get; set; }
        [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
        [JsonPropertyName("pack")] public string? Pack { get; set; }
        [JsonPropertyName("citation")] public string? Citation { get; set; }
        [JsonPropertyName("source")] public string? Source { get; set; }
        [JsonPropertyName("params")] public System.Text.Json.JsonElement? Params { get; set; }
        [JsonPropertyName("updatedBy")] public string? UpdatedBy { get; set; }
        [JsonPropertyName("updatedAt")] public DateTime? UpdatedAt { get; set; }
    }

    public class OntologyItemNode
    {
        [JsonPropertyName("key")]
        public string Key { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        // Positional values, index-aligned to the owning entity's `attributes`.
        [JsonPropertyName("values")]
        public List<object> Values { get; set; } = new();

        // Pointer to OntologyEntityNode.key.
        [JsonPropertyName("entity")]
        public string Entity { get; set; }
    }

    /// <summary>Why a Data-tab list is empty or needs care, shown to the user instead of a generic "no data".</summary>
    public class OntologyDataNotice
    {
        /// <summary>no-link-value | no-match | shared-link-value | source-not-found</summary>
        [JsonPropertyName("code")]
        public string Code { get; set; }

        [JsonPropertyName("message")]
        public string Message { get; set; }

        /// <summary>The physical column the notice is about, when there is one.</summary>
        [JsonPropertyName("column")]
        public string Column { get; set; }
    }

    // ------------------------------------------------------------------ investigations
    // A question answered as a PATH through the ontology: each step is a business entity
    // reached from the previous one through a declared relationship, with a real count,
    // measures, breakdowns and examples. The AI only chooses the path; the SQL is built
    // from verified joins and real columns.

    public class InvestigationRequest
    {
        [JsonPropertyName("question")]
        public string Question { get; set; }

        /// <summary>Entity the user is looking at (a hint for where to start).</summary>
        [JsonPropertyName("entity")]
        public string Entity { get; set; }
    }

    public class InvestigationResult
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("question")]
        public string Question { get; set; }

        /// <summary>How the question was read, in plain words (so ambiguity is visible).</summary>
        [JsonPropertyName("reading")]
        public string Reading { get; set; }

        /// <summary>The bottom line in one or two plain sentences (rendered as the answer's headline).</summary>
        [JsonPropertyName("headline")]
        public string Headline { get; set; }

        /// <summary>2-3 concrete facts worth acting on.</summary>
        [JsonPropertyName("highlights")]
        public List<string> Highlights { get; set; } = new();

        /// <summary>One concrete next step.</summary>
        [JsonPropertyName("nextStep")]
        public string NextStep { get; set; }

        /// <summary>Questions the user can ask next (rendered as clickable chips).</summary>
        [JsonPropertyName("followUps")]
        public List<string> FollowUps { get; set; } = new();

        /// <summary>Business-ready Markdown answer (same content as the structured fields; for plain renderers).</summary>
        [JsonPropertyName("summary")]
        public string Summary { get; set; }

        [JsonPropertyName("steps")]
        public List<InvestigationStep> Steps { get; set; } = new();

        /// <summary>Parts of the question the data can't answer (e.g. "rebooking isn't recorded").</summary>
        [JsonPropertyName("notInData")]
        public List<string> NotInData { get; set; } = new();

        [JsonPropertyName("warnings")]
        public List<string> Warnings { get; set; } = new();

        /// <summary>Set when no valid path could be built; the summary then explains why.</summary>
        [JsonPropertyName("error")]
        public string Error { get; set; }
    }

    public class InvestigationStep
    {
        [JsonPropertyName("index")]
        public int Index { get; set; }

        [JsonPropertyName("entity")]
        public string Entity { get; set; }

        [JsonPropertyName("entityName")]
        public string EntityName { get; set; }

        /// <summary>How this step is reached from the previous one, e.g. "Disruption impacts Flight".</summary>
        [JsonPropertyName("via")]
        public string Via { get; set; }

        /// <summary>Why this step is in the path.</summary>
        [JsonPropertyName("purpose")]
        public string Purpose { get; set; }

        /// <summary>Human-readable filters, e.g. "Affected Airport is SLC".</summary>
        [JsonPropertyName("filters")]
        public List<string> Filters { get; set; } = new();

        [JsonPropertyName("count")]
        public long? Count { get; set; }

        [JsonPropertyName("measures")]
        public List<InvestigationMeasure> Measures { get; set; } = new();

        [JsonPropertyName("breakdowns")]
        public List<OntologyScopeBreakdown> Breakdowns { get; set; } = new();

        /// <summary>Attribute names the example/list values are aligned to (table headers).</summary>
        [JsonPropertyName("columns")]
        public List<string> Columns { get; set; } = new();

        /// <summary>Top rows of this step (values aligned to the entity's attributes).</summary>
        [JsonPropertyName("examples")]
        public List<OntologyItemRow> Examples { get; set; } = new();

        /// <summary>All rows in this entity's table, so the count can be read as a share.</summary>
        [JsonPropertyName("tableTotal")]
        public long? TableTotal { get; set; }

        /// <summary>Data-quality caveat for this step (e.g. ids reused in the source data -> upper bound).</summary>
        [JsonPropertyName("caveat")]
        public string Caveat { get; set; }

        /// <summary>Column the examples / list are ordered by, when the plan ranked them.</summary>
        [JsonPropertyName("rankedBy")]
        public string RankedBy { get; set; }
    }

    public class InvestigationMeasure
    {
        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("value")]
        public double? Value { get; set; }
    }

    public record ConceptDataResult(List<OntologyItemRow> Rows, long Total, OntologyDataNotice Notice);

    // products.ontology.graph.<concept>.json
    public class OntologyItemsGraph
    {
        [JsonPropertyName("nodes")]
        public List<OntologyItemNode> Nodes { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<OntologyEdge> Edges { get; set; } = new();

        [JsonPropertyName("summary")]
        public string Summary { get; set; }

        [JsonPropertyName("resolvedConcepts")]
        public List<string> ResolvedConcepts { get; set; } = new();

        /// <summary>How much of the answer the drawn examples represent (full count + breakdowns).</summary>
        [JsonPropertyName("scope")]
        public OntologyGraphScope Scope { get; set; }
    }

    /// <summary>
    /// The full size of the answer behind a graph, so summaries never present the handful of drawn
    /// examples as the whole picture ("the only disruption on file" when there are hundreds).
    /// </summary>
    public class OntologyGraphScope
    {
        /// <summary>Rows matching the question (before the example limit); null when it couldn't be counted.</summary>
        [JsonPropertyName("total")]
        public long? Total { get; set; }

        /// <summary>Root examples actually drawn.</summary>
        [JsonPropertyName("shown")]
        public int Shown { get; set; }

        /// <summary>Counts by low-cardinality attributes of the root (e.g. Status), over the full answer.</summary>
        [JsonPropertyName("breakdowns")]
        public List<OntologyScopeBreakdown> Breakdowns { get; set; } = new();
    }

    public class OntologyScopeBreakdown
    {
        [JsonPropertyName("attribute")]
        public string Attribute { get; set; }

        [JsonPropertyName("values")]
        public List<OntologyScopeBucket> Values { get; set; } = new();
    }

    public class OntologyScopeBucket
    {
        [JsonPropertyName("value")]
        public string Value { get; set; }

        [JsonPropertyName("count")]
        public long Count { get; set; }
    }

    // /ontology/data/{key} payload (OntologyItemsData)
    public class OntologyItemRow
    {
        [JsonPropertyName("key")]
        public string Key { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("values")]
        public List<object> Values { get; set; } = new();

        // Pointer to OntologyEntityNode.key.
        [JsonPropertyName("entity")]
        public string Entity { get; set; }
    }
}
