using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.API.Services.Engines;

/// <summary>
/// A compute engine the customer brings (Trino, Spark, DuckDB) that reads Iceberg tables straight from object storage
/// through Iceberg REST catalogs. Each catalog is the Iceberg REST view of an existing ValuePulse connection
/// (Databricks → Unity Catalog, Snowflake → Horizon, BigQuery → BigLake metastore): ValuePulse mints short-lived
/// catalog tokens from that connection's credentials and the catalog vends temporary storage credentials, so the
/// engine never stores long-lived keys.
/// </summary>
public sealed class ComposableEngineDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>trino | spark | duckdb</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    /// <summary>Trino coordinator URL, Spark Connect URL (sc://host:15002, as reached from the DecisionIQ service), or the DecisionIQ service (DuckDB).</summary>
    [JsonPropertyName("endpoint")] public string Endpoint { get; set; } = "";
    [JsonPropertyName("username")] public string? Username { get; set; }
    [JsonPropertyName("password")] public string? Password { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("catalogs")] public List<EngineCatalog> Catalogs { get; set; } = new();
    [JsonPropertyName("lastTest")] public EngineTestResult? LastTest { get; set; }
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class EngineCatalog
{
    /// <summary>Catalog name on the engine (identifier, e.g. dbx_decisioniq).</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>The ValuePulse connection whose tables this catalog serves and whose credentials mint its tokens.</summary>
    [JsonPropertyName("connectionId")] public long ConnectionId { get; set; }
    /// <summary>unity | snowflake-horizon | biglake (derived from the connection platform when empty).</summary>
    [JsonPropertyName("kind")] public string? Kind { get; set; }
    /// <summary>Iceberg REST warehouse: Databricks catalog name, Snowflake database, or bl://projects/P/catalogs/C.</summary>
    [JsonPropertyName("warehouse")] public string Warehouse { get; set; } = "";
    /// <summary>Overrides the catalog endpoint derived from the connection.</summary>
    [JsonPropertyName("uri")] public string? Uri { get; set; }
    /// <summary>Billing / quota project for BigLake requests (x-goog-user-project).</summary>
    [JsonPropertyName("project")] public string? Project { get; set; }
}

public sealed class EngineTestResult
{
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("engine")] public string? Engine { get; set; }
    [JsonPropertyName("catalogs")] public List<EngineCatalogTest> Catalogs { get; set; } = new();
}

public sealed class EngineCatalogTest
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    /// <summary>catalog | read: how far the test got (listing tables needs only the catalog; reading data needs vended credentials).</summary>
    [JsonPropertyName("stage")] public string Stage { get; set; } = "";
    [JsonPropertyName("tables")] public List<string> Tables { get; set; } = new();
    [JsonPropertyName("sample")] public string? Sample { get; set; }
    [JsonPropertyName("rows")] public long? Rows { get; set; }
    [JsonPropertyName("ms")] public double Ms { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

public sealed class EngineSaveRequest
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("endpoint")] public string? Endpoint { get; set; }
    [JsonPropertyName("username")] public string? Username { get; set; }
    /// <summary>Null keeps the stored password.</summary>
    [JsonPropertyName("password")] public string? Password { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("catalogs")] public List<EngineCatalog>? Catalogs { get; set; }
}

/// <summary>What the UI shows (no password).</summary>
public sealed class EngineDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("endpoint")] public string Endpoint { get; set; } = "";
    [JsonPropertyName("username")] public string? Username { get; set; }
    [JsonPropertyName("hasPassword")] public bool HasPassword { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("catalogs")] public List<EngineCatalogDto> Catalogs { get; set; } = new();
    [JsonPropertyName("lastTest")] public EngineTestResult? LastTest { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; }
}

public sealed class EngineCatalogDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("connectionId")] public long ConnectionId { get; set; }
    [JsonPropertyName("connection")] public string? Connection { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("warehouse")] public string Warehouse { get; set; } = "";
    [JsonPropertyName("uri")] public string Uri { get; set; } = "";
    /// <summary>True when the endpoint was entered by hand (otherwise it is derived from the connection).</summary>
    [JsonPropertyName("customUri")] public bool CustomUri { get; set; }
    [JsonPropertyName("project")] public string? Project { get; set; }
}

/// <summary>A catalog with everything an engine needs right now: endpoint, a fresh bearer token, extra headers.</summary>
public sealed record ResolvedCatalog(EngineCatalog Catalog, string Kind, string Uri, string Warehouse, string Token,
    IReadOnlyDictionary<string, string> Headers, string Platform, string ConnectionName);

public sealed class EngineException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
