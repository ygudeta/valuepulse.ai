using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    /// <summary>
    /// Apache Ossie state that ValuePulse carries but does not interpret, so a document imported from another tool
    /// exports again without losing anything (the spec requires consumers to preserve extension data they don't
    /// understand). Lives on a semantic view, a measure, a dimension or a relationship.
    /// </summary>
    public class OssieInterop
    {
        /// <summary>Other vendors' <c>nonportable_extensions</c> on this element (ValuePulse's own are rebuilt on export).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OssieExtensionRecord>? Extensions { get; set; }

        /// <summary><c>nonportable_dialects</c> entries ValuePulse didn't use (other engines' versions of the expression).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OssieDialectRecord>? Dialects { get; set; }

        /// <summary>"model" for a measure that was a model-scoped Ossie metric (spans datasets); null = dataset-scoped.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Scope { get; set; }

        /// <summary><c>ai_context</c> content ValuePulse doesn't map (raw JSON: a string, or an object without the mapped keys).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? AiContextJson { get; set; }

        // ---- semantic view (dataset) level only ----

        /// <summary>The dataset name used in Ossie, so a rename in YAML survives the round trip.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DatasetName { get; set; }

        /// <summary>Ossie <c>unique_keys</c> (field names).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<List<string>>? UniqueKeys { get; set; }

        /// <summary>Other vendors' extensions on fields that are plain columns (not dimensions), by field name.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, List<OssieExtensionRecord>>? FieldExtensions { get; set; }

        /// <summary>Other vendors' model-level extensions (kept on the first dataset of the imported document).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OssieExtensionRecord>? ModelExtensions { get; set; }

        /// <summary>Model-level <c>ai_context</c> (raw JSON), kept on the first dataset of the imported document.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ModelAiContextJson { get; set; }
    }

    /// <summary>One <c>nonportable_extensions</c> entry: vendor name and its <c>data</c> object as raw JSON.</summary>
    public class OssieExtensionRecord
    {
        public string VendorName { get; set; } = "";
        public string DataJson { get; set; } = "{}";
    }

    /// <summary>One <c>nonportable_dialects</c> entry.</summary>
    public class OssieDialectRecord
    {
        public string Dialect { get; set; } = "";
        public string Expression { get; set; } = "";
    }

    /// <summary>
    /// Edits to a table's semantics saved from Ossie YAML that are not live yet. Certifying copies them onto the live
    /// view and clears the draft; until then the AI and every reader keep using the certified semantics.
    /// </summary>
    public class SemanticViewDraft
    {
        public string? Description { get; set; }
        public string? RowGranularity { get; set; }
        public List<string> UniqueKey { get; set; } = new();
        public List<Measure> Measures { get; set; } = new();
        public List<Dimension> Dimensions { get; set; } = new();
        public List<Relationship> Relationships { get; set; } = new();
        /// <summary>null = keep the live KPIs.</summary>
        public List<Kpi>? Kpis { get; set; }
        /// <summary>null = keep the live sample queries.</summary>
        public List<GoldenQuery>? SampleQueries { get; set; }
        public OssieInterop? Ossie { get; set; }

        /// <summary>The YAML as the person saved it ("table" scope: this table's document; "product:{id}": the whole product's).</summary>
        public string? SourceYaml { get; set; }
        /// <summary>"table" or "product:{id}".</summary>
        public string Scope { get; set; } = "table";
        public long? UpdatedBy { get; set; }
        public string? UpdatedByName { get; set; }
        public DateTime UpdatedAt { get; set; }
        /// <summary>Fingerprint of the live semantics the draft was made from; certify refuses if the live view changed since.</summary>
        public string? BaseHash { get; set; }
    }
}
