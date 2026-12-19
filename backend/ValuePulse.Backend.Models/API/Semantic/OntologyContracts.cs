using System;
using System.Threading.Tasks;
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

        /// <summary>Join columns set on the relationship ({source, target} column names); empty = resolved from keys.</summary>
        [JsonPropertyName("join")]
        public List<OntologyJoinColumn> Join { get; set; }
    }

    public class OntologyJoinColumn
    {
        [JsonPropertyName("source")]
        public string Source { get; set; }

        [JsonPropertyName("target")]
        public string Target { get; set; }
    }

    public class OntologyEntityAttribute
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        /// <summary>Physical column this attribute reads. Sent by clients to pin a mapping; returned resolved.</summary>
        [JsonPropertyName("column")]
        // nullable: with <Nullable>enable</Nullable> a non-nullable string is implicitly [Required], so saving an
        // attribute without a column failed with "Entities[4].Attributes[0].Column required" instead of being resolved
        public string? Column { get; set; }

        /// <summary>
        /// True when the attribute matches a real column of the entity's table, false when it matches none
        /// (its data would always be empty), null when the entity has no table to check against.
        /// </summary>
        [JsonPropertyName("grounded")]
        public bool? Grounded { get; set; }

        /// <summary>"owners": only the product's owner, custodians and approvers see the values.</summary>
        [JsonPropertyName("access")]
        public string? Access { get; set; }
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
        /// <summary>"owners": only the product's owner, custodians and approvers see this entity's rows.</summary>
        [JsonPropertyName("access")]
        public string? Access { get; set; }

        [JsonPropertyName("review")]
        public OntologyEntityReviewDto? Review { get; set; }

        /// <summary>Names of the entity's computed properties (usable as conditions in automations). The definitions are read through the computed-property endpoints.</summary>
        [JsonPropertyName("computed")]
        public List<string>? Computed { get; set; }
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

        /// <summary>The row as the source has it: every column of the table by its physical name (the source of truth;
        /// `values` only covers the ontology's attributes).</summary>
        [JsonPropertyName("fields")]
        public Dictionary<string, object> Fields { get; set; }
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
        public string? Entity { get; set; }

        /// <summary>How many top rows the answer graph starts from (the graph's "root nodes" setting; 1-30, default 10).</summary>
        [JsonPropertyName("rows")]
        public int? Rows { get; set; }

        /// <summary>Chat use: stop right after planning when the path has fewer steps than this and no ranking (the
        /// chat's SQL answer covers single-table questions), without the summary call.</summary>
        [JsonPropertyName("minSteps")]
        public int? MinSteps { get; set; }

        /// <summary>The previous question in the chat, so a follow-up ("now only Delta") keeps its context.</summary>
        [JsonPropertyName("previous")]
        public string? Previous { get; set; }

        /// <summary>Chat: called once the path through the ontology is planned, before any query runs, so the
        /// thinking panel can draw the entities and relationships the answer will use.</summary>
        [JsonIgnore]
        public Func<OntologyTracePreview, Task>? OnPlanned { get; set; }
    }

    /// <summary>The planned path through the ontology (entities on the path, the relationships joining them, and the
    /// entities next to it for context), small enough to draw while PulseIQ is still thinking.</summary>
    public class OntologyTracePreview
    {
        [JsonPropertyName("reading")]
        public string? Reading { get; set; }

        [JsonPropertyName("ranking")]
        public string? Ranking { get; set; }

        [JsonPropertyName("nodes")]
        public List<OntologyTraceNode> Nodes { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<OntologyTraceEdge> Edges { get; set; } = new();
    }

    public class OntologyTraceNode
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        /// <summary>The table the entity is mapped to.</summary>
        [JsonPropertyName("table")] public string? Table { get; set; }
        /// <summary>Position on the path (0 = start); null for an entity shown only as context.</summary>
        [JsonPropertyName("step")] public int? Step { get; set; }
        [JsonPropertyName("filters")] public List<string> Filters { get; set; } = new();
        /// <summary>The entity's icon and colour in the ontology, so the live path looks like the Reasoning graph.</summary>
        [JsonPropertyName("symbol")] public string? Symbol { get; set; }
        [JsonPropertyName("color")] public string? Color { get; set; }
    }

    public class OntologyTraceEdge
    {
        [JsonPropertyName("from")] public string From { get; set; } = "";
        [JsonPropertyName("to")] public string To { get; set; } = "";
        /// <summary>The relationship, e.g. "operates".</summary>
        [JsonPropertyName("label")] public string? Label { get; set; }
        /// <summary>The join, e.g. "flight.aircraft_id = aircraft.aircraft_id".</summary>
        [JsonPropertyName("keys")] public string? Keys { get; set; }
        [JsonPropertyName("onPath")] public bool OnPath { get; set; }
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

        /// <summary>Where the time went (ms): plan, queries, ranking, summary, graph, total.</summary>
        [JsonPropertyName("timings")]
        public Dictionary<string, long> Timings { get; set; } = new();

        /// <summary>True when the same question was answered from the same data in the last few minutes.</summary>
        [JsonPropertyName("cached")]
        public bool Cached { get; set; }

        /// <summary>Set when no valid path could be built; the summary then explains why.</summary>
        [JsonPropertyName("error")]
        public string Error { get; set; }

        /// <summary>"Which X have the most Y": the X rows ranked by a count or total of their linked Y rows.</summary>
        [JsonPropertyName("ranking")]
        public InvestigationRanking Ranking { get; set; }

        /// <summary>The answer as a graph: the rows it is based on, linked by the path's joins.</summary>
        [JsonPropertyName("graph")]
        public InvestigationGraph Graph { get; set; }

        /// <summary>Where the queries ran, e.g. "PostgreSQL · retail" (for "Show how").</summary>
        [JsonPropertyName("source")]
        public string Source { get; set; }
    }

    public class InvestigationRanking
    {
        /// <summary>The ranked step (its rows are the items) and the step whose rows are counted or totalled.</summary>
        [JsonPropertyName("step")] public int Step { get; set; }
        [JsonPropertyName("by")] public int By { get; set; }
        [JsonPropertyName("entityName")] public string EntityName { get; set; }
        /// <summary>What the value is, e.g. "Cancelled flights".</summary>
        [JsonPropertyName("label")] public string Label { get; set; }
        [JsonPropertyName("agg")] public string Agg { get; set; }
        [JsonPropertyName("columns")] public List<string> Columns { get; set; } = new();
        [JsonPropertyName("rows")] public List<InvestigationRankRow> Rows { get; set; } = new();
        [JsonPropertyName("sql")] public string Sql { get; set; }
    }

    public class InvestigationRankRow
    {
        [JsonPropertyName("key")] public string Key { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("value")] public double? Value { get; set; }
        [JsonPropertyName("values")] public List<object> Values { get; set; } = new();
        [JsonPropertyName("fields")] public Dictionary<string, object> Fields { get; set; }
    }

    public class InvestigationGraph
    {
        [JsonPropertyName("nodes")]
        public List<InvestigationNode> Nodes { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<InvestigationEdge> Edges { get; set; } = new();
    }

    public class InvestigationNode
    {
        [JsonPropertyName("key")]
        public string Key { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("entity")]
        public string Entity { get; set; }

        [JsonPropertyName("entityName")]
        public string EntityName { get; set; }

        /// <summary>The path step this row belongs to.</summary>
        [JsonPropertyName("step")]
        public int Step { get; set; }

        /// <summary>Position in the step's ranking (0 = first), when the step is ranked.</summary>
        [JsonPropertyName("rank")]
        public int? Rank { get; set; }

        /// <summary>The ranked value (e.g. hourly wage), when the step is ranked by a number.</summary>
        [JsonPropertyName("measure")]
        public double? Measure { get; set; }

        [JsonPropertyName("columns")]
        public List<string> Columns { get; set; } = new();

        [JsonPropertyName("values")]
        public List<object> Values { get; set; } = new();

        /// <summary>Every column of the source row by its physical name.</summary>
        [JsonPropertyName("fields")]
        public Dictionary<string, object> Fields { get; set; }

        /// <summary>"row" (a source row) or "group" (a value the answer breaks the rows down by, e.g. a disruption type).</summary>
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "row";

        /// <summary>For a group: how many of the answer's rows have this value.</summary>
        [JsonPropertyName("count")]
        public long? Count { get; set; }
    }

    public class InvestigationEdge
    {
        [JsonPropertyName("source")]
        public string Source { get; set; }

        [JsonPropertyName("target")]
        public string Target { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }
    }

    public class InvestigationStep
    {
        /// <summary>When the rows happened: the first and last value of the entity's main date column ("start_local 2026-09-24 to 2026-09-26").</summary>
        [JsonPropertyName("dates")]
        public string? Dates { get; set; }

        [JsonPropertyName("index")]
        public int Index { get; set; }

        /// <summary>The join columns the step's SQL matched on ("superhero.eye_colour_id = colour.id"); null for the first step.</summary>
        [JsonPropertyName("matchedOn")]
        public string? MatchedOn { get; set; }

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

        /// <summary>
        /// The count is only the part reached through the previous step, not a total: previous rows with no match here, or rows
        /// of this entity that meet the step's own filters but don't link back (e.g. 73 of 80 examinations have no patient record).
        /// </summary>
        [JsonPropertyName("coverage")]
        public string? Coverage { get; set; }

        /// <summary>Column the examples / list are ordered by, when the plan ranked them.</summary>
        [JsonPropertyName("rankedBy")]
        public string RankedBy { get; set; }

        /// <summary>The SQL that lists this step's rows (read-only, shown under "Show how").</summary>
        [JsonPropertyName("sql")]
        public string Sql { get; set; }
    }

    public class InvestigationMeasure
    {
        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("value")]
        public double? Value { get; set; }

        /// <summary>How many of the step's rows have a value for this measure (sum/avg/min/max skip empty rows), so
        /// "average delay 45" can say it rests on 1 of 4 disruptions.</summary>
        [JsonPropertyName("recorded")]
        public long? Recorded { get; set; }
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
        /// <summary>The source row by column (for actions on this row: the key column's value).</summary>
        [JsonPropertyName("fields")]
        public Dictionary<string, object> Fields { get; set; }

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
