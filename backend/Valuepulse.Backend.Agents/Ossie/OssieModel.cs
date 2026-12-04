using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Valuepulse.Backend.Agents.Ossie;

/// <summary>Constants of the Apache Ossie core metadata specification this code implements.</summary>
public static class OssieSpec
{
    /// <summary>The spec version core-spec/spec.md and the vendored ossie-schema.json declare.</summary>
    public const string Version = "0.3.0.dev0";

    /// <summary>ValuePulse's <c>vendor_name</c> for its <c>nonportable_extensions</c>.</summary>
    public const string Vendor = "VALUEPULSE";

    /// <summary>The only dialect the spec defines (the top-level <c>sql</c> of an expression).</summary>
    public const string PortableDialect = "OSSIE_SQL_2026";

    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}

/// <summary>One Ossie semantic model document (the document root, 0.3.0.dev0 flat shape).</summary>
public sealed class OssieDocument
{
    [JsonPropertyName("version")] public string Version { get; set; } = OssieSpec.Version;
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("ai_context")] public JsonNode? AiContext { get; set; }
    [JsonPropertyName("datasets")] public List<OssieDataset> Datasets { get; set; } = new();
    [JsonPropertyName("relationships")] public List<OssieRelationship>? Relationships { get; set; }
    [JsonPropertyName("metrics")] public List<OssieMetric>? Metrics { get; set; }
    [JsonPropertyName("nonportable_extensions")] public List<OssieExtension>? Extensions { get; set; }
}

public sealed class OssieDataset
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("primary_key")] public List<string>? PrimaryKey { get; set; }
    [JsonPropertyName("unique_keys")] public List<List<string>>? UniqueKeys { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("ai_context")] public JsonNode? AiContext { get; set; }
    [JsonPropertyName("fields")] public List<OssieField>? Fields { get; set; }
    [JsonPropertyName("metrics")] public List<OssieMetric>? Metrics { get; set; }
    [JsonPropertyName("nonportable_extensions")] public List<OssieExtension>? Extensions { get; set; }
}

public sealed class OssieField
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("expression")] public OssieExpression Expression { get; set; } = new();
    [JsonPropertyName("dimension")] public OssieDimension? Dimension { get; set; }
    [JsonPropertyName("label")] public string? Label { get; set; }
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("datatype")] public string? DataType { get; set; }
    [JsonPropertyName("ai_context")] public JsonNode? AiContext { get; set; }
    [JsonPropertyName("extended_metadata")] public JsonObject? ExtendedMetadata { get; set; }
    [JsonPropertyName("nonportable_extensions")] public List<OssieExtension>? Extensions { get; set; }
}

public sealed class OssieDimension
{
    [JsonPropertyName("is_time")] public bool? IsTime { get; set; }
}

public sealed class OssieMetric
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("expression")] public OssieExpression Expression { get; set; } = new();
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("datatype")] public string? DataType { get; set; }
    [JsonPropertyName("ai_context")] public JsonNode? AiContext { get; set; }
    [JsonPropertyName("extended_metadata")] public JsonObject? ExtendedMetadata { get; set; }
    [JsonPropertyName("nonportable_extensions")] public List<OssieExtension>? Extensions { get; set; }
}

public sealed class OssieExpression
{
    /// <summary>Primary, portable form (OSSIE_SQL_2026).</summary>
    [JsonPropertyName("sql")] public string? Sql { get; set; }
    [JsonPropertyName("nonportable_dialects")] public List<OssieDialectExpression>? Dialects { get; set; }
}

public sealed class OssieDialectExpression
{
    [JsonPropertyName("dialect")] public string Dialect { get; set; } = "";
    [JsonPropertyName("expression")] public string Expression { get; set; } = "";
}

public sealed class OssieRelationship
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("from")] public string From { get; set; } = "";
    [JsonPropertyName("to")] public string To { get; set; } = "";
    [JsonPropertyName("from_columns")] public List<string> FromColumns { get; set; } = new();
    [JsonPropertyName("to_columns")] public List<string> ToColumns { get; set; } = new();
    [JsonPropertyName("cardinality")] public string? Cardinality { get; set; }
    [JsonPropertyName("ai_context")] public JsonNode? AiContext { get; set; }
    [JsonPropertyName("nonportable_extensions")] public List<OssieExtension>? Extensions { get; set; }
}

public sealed class OssieExtension
{
    [JsonPropertyName("vendor_name")] public string VendorName { get; set; } = "";
    [JsonPropertyName("data")] public JsonObject Data { get; set; } = new();
}

/// <summary>A validation finding. <c>Path</c> is a dotted path into the document (<c>datasets[0].fields[2].name</c>).</summary>
public sealed record OssieIssue(string Path, string Message, string Severity)
{
    public const string Error = "error";
    public const string Warning = "warning";
}
