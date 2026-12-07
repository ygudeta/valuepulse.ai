using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Data;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.Logging;
using X = DocumentFormat.OpenXml.Spreadsheet;

namespace ValuePulse.Backend.API.Services.DecisionIq;

public sealed class PublishRequest
{
    /// <summary>Key of the run's result table to publish (roster, plan, decisions…).</summary>
    [JsonPropertyName("table")] public string Table { get; set; } = "";
    /// <summary>schema.name in the source (BigQuery: dataset.name).</summary>
    [JsonPropertyName("target")] public string? Target { get; set; }
    /// <summary>pushdown (the source's own SQL) | engine:&lt;key&gt; (Trino/Spark/DuckDB on the Iceberg catalog) | workiq (Excel file)</summary>
    [JsonPropertyName("via")] public string? Via { get; set; }
    /// <summary>workiq: the tables to put in the workbook (empty = all)</summary>
    [JsonPropertyName("tables")] public List<string>? Tables { get; set; }
}

public sealed class PublishDestination
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    /// <summary>pushdown | engine | workiq</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    /// <summary>platform (pushdown) or engine type (trino/spark/duckdb)</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "";
}

public sealed class PublishColumn
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("sqlType")] public string SqlType { get; set; } = "";
    [JsonPropertyName("meta")] public bool Meta { get; set; }
}

public sealed class PublishTableOption
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("rows")] public int Rows { get; set; }
    [JsonPropertyName("defaultTarget")] public string DefaultTarget { get; set; } = "";
}

public sealed class PublishPreview
{
    [JsonPropertyName("connection")] public string Connection { get; set; } = "";
    [JsonPropertyName("connectionId")] public long ConnectionId { get; set; }
    [JsonPropertyName("platform")] public string Platform { get; set; } = "";
    [JsonPropertyName("sourceTable")] public string? SourceTable { get; set; }
    [JsonPropertyName("schemas")] public List<string> Schemas { get; set; } = new();
    [JsonPropertyName("tables")] public List<PublishTableOption> Tables { get; set; } = new();
    [JsonPropertyName("table")] public string Table { get; set; } = "";
    [JsonPropertyName("target")] public string Target { get; set; } = "";
    [JsonPropertyName("exists")] public bool Exists { get; set; }
    [JsonPropertyName("rows")] public int Rows { get; set; }
    [JsonPropertyName("columns")] public List<PublishColumn> Columns { get; set; } = new();
    /// <summary>What runs: create (if missing), remove this run's earlier rows, then the inserts (first one shown).</summary>
    [JsonPropertyName("statement")] public string Statement { get; set; } = "";
    [JsonPropertyName("batches")] public int Batches { get; set; }
    [JsonPropertyName("published")] public List<RunPublication> Published { get; set; } = new();
    [JsonPropertyName("destinations")] public List<PublishDestination> Destinations { get; set; } = new();
    [JsonPropertyName("via")] public string Via { get; set; } = "pushdown";
    /// <summary>Publishing the same run again replaces its rows (false: every publish is appended as a new version)</summary>
    [JsonPropertyName("replaces")] public bool Replaces { get; set; } = true;
}

public sealed class RunPublication
{
    [JsonPropertyName("table")] public string Table { get; set; } = "";
    [JsonPropertyName("target")] public string Target { get; set; } = "";
    [JsonPropertyName("connection")] public string Connection { get; set; } = "";
    [JsonPropertyName("platform")] public string Platform { get; set; } = "";
    [JsonPropertyName("rows")] public int Rows { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("writeBackId")] public long WriteBackId { get; set; }
    [JsonPropertyName("via")] public string? Via { get; set; }
    /// <summary>workiq: the Excel file</summary>
    [JsonPropertyName("fileId")] public Guid? FileId { get; set; }
}

/// <summary>
/// Publishes a DecisionIQ plan (one result table of a run) back to the source system the scenario read from: creates the
/// plan table when it is missing, removes rows an earlier publish of the same run wrote, and appends the run's rows,
/// each stamped with the run, scenario, objective, publisher and time. Approved plans pile up as versions that
/// downstream systems can read (latest = max diq_published_at). Nothing else in the source is changed or dropped.
/// </summary>
public sealed class DecisionIqPublisher
{
    private static readonly Regex Part = new("^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.Compiled);
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "from", "to", "date", "order", "group", "user", "level", "size", "select", "table", "where", "start", "end", "role",
        "action", "comment", "number", "option", "rows", "row", "session", "uid", "value", "values", "key", "time", "timestamp", "hour",
        "check", "column", "current", "file", "index", "mode", "share", "type", "status", "limit", "range", "partition",
    };

    private readonly DecisionIqService _service;
    private readonly WriteBackService _writer;
    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly ILogger<DecisionIqPublisher> _log;
    private readonly ValuePulse.Backend.API.Services.Engines.ComposableEngineService _engines;
    private readonly ValuePulse.Backend.API.Services.WorkIq.WorkIqService _workIq;
    private readonly PublishedLineageService _lineage;

    public DecisionIqPublisher(DecisionIqService service, WriteBackService writer, ArangoGraphService arango, AppDbContext db, ICurrentUserContext user,
        ILogger<DecisionIqPublisher> log, ValuePulse.Backend.API.Services.Engines.ComposableEngineService engines, ValuePulse.Backend.API.Services.WorkIq.WorkIqService workIq,
        PublishedLineageService lineage)
    { _service = service; _writer = writer; _arango = arango; _db = db; _user = user; _log = log; _engines = engines; _workIq = workIq; _lineage = lineage; }

    // ------------------------------------------------------------------ lineage

    /// <summary>
    /// The full name the catalog gives the written table: the target with the parts the source's names carry
    /// (SQL Server database, BigQuery project, the Databricks/Snowflake catalog behind an engine's catalog alias);
    /// Snowflake and Oracle store unquoted names in capitals.
    /// </summary>
    private static string CatalogName(Plan p, Route r, string target)
    {
        var src = (p.SourceTable ?? "").Split('.');
        var t = target.Split('.');
        if (r.Engine != null)
            return string.Join(".", (src.Length > 2 ? src[..^2] : Array.Empty<string>()).Concat(t.Skip(1)));
        var full = p.Platform == "bigquery"
            ? (src.Length >= 3 ? src[0] + "." : "") + target
            : string.Join(".", (src.Length > t.Length ? src[..(src.Length - t.Length)] : Array.Empty<string>()).Concat(t));
        return p.Platform is "snowflake" or "oracledb" ? full.ToUpperInvariant() : full;
    }

    /// <summary>Source tables (every bound dataset) → the run → the published table or workbook, with column flows.</summary>
    private async Task RecordLineageAsync(Plan p, Route r, PublishRequest req, RunPublication pub, string? catalogTarget)
    {
        var bindings = p.Run.Bindings.Where(b => !string.IsNullOrWhiteSpace(b.Table)).ToList();
        var result = p.Run.Result!.Value;
        var columns = new List<PublishedColumnFlow>();
        var keys = r.Via == "workiq" ? (req.Tables is { Count: > 0 } ? req.Tables : p.Tables.Select(t => t.Key).ToList()) : new List<string> { req.Table };
        if (result.TryGetProperty("tables", out var ts) && ts.ValueKind == JsonValueKind.Array)
            foreach (var t in ts.EnumerateArray())
            {
                var key = t.GetProperty("key").GetString() ?? "";
                if (!keys.Contains(key)) continue;
                var title = t.TryGetProperty("title", out var tt) ? tt.GetString() ?? key : key;
                foreach (var c in t.GetProperty("columns").EnumerateArray())
                {
                    var ck = c.GetProperty("key").GetString() ?? "";
                    var label = c.TryGetProperty("label", out var cl) ? cl.GetString() ?? ck : ck;
                    var targetColumn = r.Via == "workiq" ? $"{title} · {label}" : ColumnName(ck);
                    foreach (var (ds, field, derived) in DecisionIqProvenance.Of(p.Run.Template, key, ck))
                    {
                        var b = bindings.FirstOrDefault(x => x.Dataset == ds);
                        if (b?.Table == null || !b.Fields.TryGetValue(field, out var col) || string.IsNullOrWhiteSpace(col)) continue;
                        columns.Add(new PublishedColumnFlow { SourceTable = b.Table, SourceColumn = col, TargetColumn = targetColumn, Derived = derived });
                    }
                }
            }
        var engine = r.Engine != null ? $"{r.Label} ({r.Engine.Type})" : r.Via == "workiq" ? "WorkIQ" : "compute pushdown";
        await _lineage.RecordAsync(new PublishedLineageDoc
        {
            CompanyId = _user.CompanyId,
            TargetKind = r.Via == "workiq" ? "file" : "table",
            Target = r.Via == "workiq" ? pub.Target.Replace(" › ", "/") : catalogTarget ?? pub.Target,
            TargetUrl = pub.FileId is { } fid ? $"/workiq/file/{fid}" : null,
            ConnectionId = r.Via == "workiq" ? null : p.Connection.Id,
            ProducerKind = "decisioniq", ProducerId = p.Run.ScenarioKey, ProducerName = $"DecisionIQ · {p.Run.ScenarioName}",
            ProducerUrl = $"/decisioniq/{p.Run.ProductId}/{p.Run.ScenarioKey}",
            Detail = $"run {p.Run.Key} · {p.Run.Solver} · ontology v{p.Run.Ontology.Version} · written via {engine}",
            Sources = bindings.Select(b => b.Table!).ToList(), Columns = columns, By = pub.By, At = pub.At,
        });
        // the new table gets into the catalog (and its columns into the lineage view) with the next metadata refresh
        if (r.Via != "workiq") await _lineage.RefreshCatalogAsync(p.Connection.Id, _user.CompanyId);
    }

    /// <summary>Where a publish goes: the source's own SQL, or an engine writing to the Iceberg catalog.</summary>
    private sealed record Route(string Via, string Dialect, string Label, ValuePulse.Backend.API.Services.Engines.ComposableEngineService.WritableEngine? Engine);

    private async Task<(List<PublishDestination> All, Route Route)> RouteAsync(Plan p, string? via, CancellationToken ct)
    {
        var writable = await _engines.WritableForTableAsync(p.SourceTableId, ct);
        var all = new List<PublishDestination>
        {
            new() { Id = "pushdown", Kind = "pushdown", Type = p.Platform, Label = "Compute pushdown", Detail = $"{DecisionIqService.PlatformLabel(p.Connection.PlatformName)} runs the SQL on {p.Connection.Name}" },
        };
        foreach (var e in writable)
            all.Add(new PublishDestination { Id = "engine:" + e.Key, Kind = "engine", Type = e.Type, Label = e.Name, Detail = $"{EngineLabel(e.Type)} writes Iceberg through catalog {e.Catalog}" });
        all.Add(new PublishDestination { Id = "workiq", Kind = "workiq", Type = "xlsx", Label = "Excel in WorkIQ", Detail = "A workbook in My Drive › DecisionIQ, one sheet per table" });
        via = string.IsNullOrWhiteSpace(via) ? "pushdown" : via;
        if (via == "workiq") return (all, new Route("workiq", "", "WorkIQ", null));
        if (via.StartsWith("engine:"))
        {
            var e = writable.FirstOrDefault(x => "engine:" + x.Key == via) ?? throw new DecisionIqException(400, "That engine has no Iceberg catalog for this source.");
            return (all, new Route(via, e.Type switch { "trino" => "trino", "spark" => "spark", _ => "duckdb" }, e.Name, e));
        }
        return (all, new Route("pushdown", p.Platform, p.Connection.Name ?? "", null));
    }

    private static string EngineLabel(string type) => type switch { "trino" => "Trino", "spark" => "Apache Spark", "duckdb" => "DuckDB", _ => type };

    private sealed record Plan(DecisionRunDoc Run, ConnectionDB Connection, string Platform, string SourceTableId, string? SourceTable,
        List<(string Key, string Title, JsonElement Columns, JsonElement Rows)> Tables);

    private async Task<Plan> LoadAsync(long productId, string runKey, CancellationToken ct)
    {
        var run = await _service.GetRunAsync(productId, runKey, ct);
        if (run.Status is not ("optimal" or "feasible") || run.Result is not { ValueKind: JsonValueKind.Object } result)
            throw new DecisionIqException(400, "Only a run that found a plan can be published.");
        // the source the scenario read from: the first bound dataset with a catalog table
        var binding = run.Bindings.FirstOrDefault(b => !string.IsNullOrWhiteSpace(b.TableId))
            ?? throw new DecisionIqException(400, "The run has no source table to publish to.");
        var tableId = binding.TableId!.Split('/').Last();
        var dbv = await _arango.GetDatabaseByTableIdAsync("Table/" + tableId);
        if (dbv?.ConnectionId == null || !long.TryParse(dbv.ConnectionId, out var cid))
            throw new DecisionIqException(404, $"This run read {binding.Table ?? "a table"} that is no longer in the catalog. Run the scenario again, then publish the new run.");
        var connection = await _db.Connections.FirstOrDefaultAsync(c => c.Id == cid && c.CompanyId == _user.CompanyId, ct)
            ?? throw new DecisionIqException(404, "The source connection of the plan was not found.");
        var tables = new List<(string, string, JsonElement, JsonElement)>();
        if (result.TryGetProperty("tables", out var ts) && ts.ValueKind == JsonValueKind.Array)
            foreach (var t in ts.EnumerateArray())
            {
                var key = t.GetProperty("key").GetString() ?? "";
                // the rules table describes the run, not the plan
                if (key is "rules" or "" || !t.TryGetProperty("rows", out var rows) || rows.GetArrayLength() == 0) continue;
                tables.Add((key, t.TryGetProperty("title", out var ti) ? ti.GetString() ?? key : key, t.GetProperty("columns"), rows));
            }
        if (tables.Count == 0) throw new DecisionIqException(400, "The run has no plan table to publish.");
        return new Plan(run, connection, connection.PlatformName?.ToLowerInvariant() ?? "", tableId, binding.Table, tables);
    }

    private static string Prefix(string template) => template.Split('_')[0] switch { "aircraft" => "airline", var p => p };

    /// <summary>Next to the source tables: schema of the bound table; BigLake/Iceberg tables in BigQuery go to a decisioniq_plans dataset.</summary>
    private static string DefaultTarget(Plan p, string tableKey, Route? r = null)
    {
        var parts = (p.SourceTable ?? "").Split('.');
        var name = $"diq_{Prefix(p.Run.Template)}_{tableKey}".ToLowerInvariant();
        if (r?.Engine is { } e) return $"{e.Catalog}.{e.Namespace}.{name}";
        // Databricks / Snowflake keep the catalog or database (catalog.schema.name); the others create in the connected database
        var schema = p.Platform == "bigquery" && parts.Length >= 4 ? "decisioniq_plans"
            : p.Platform is "databricks" or "snowflake" && parts.Length >= 3 ? $"{parts[^3]}.{parts[^2]}"
            : parts.Length >= 2 ? parts[^2] : "";
        return schema.Length > 0 && schema.Split('.').All(Part.IsMatch) ? $"{schema}.{name}" : name;
    }

    internal static string ColumnName(string key)
    {
        var n = Regex.Replace(key.ToLowerInvariant(), "[^a-z0-9_]", "_");
        if (n.Length == 0 || char.IsDigit(n[0])) n = "c_" + n;
        return Reserved.Contains(n) ? n switch { "from" => "from_site", "to" => "to_site", "date" => "plan_date", "start" => "start_time", "end" => "end_time", _ => "plan_" + n } : n;
    }

    private static string SqlType(string platform, string type) => (platform, type) switch
    {
        ("trino", "integer") => "BIGINT",
        ("trino", "date") => "DATE",
        ("trino", "datetime" or "timestamp") => "TIMESTAMP(6)",
        ("trino", "string") => "VARCHAR",
        ("trino", _) => "DOUBLE",
        ("spark", "integer") => "BIGINT",
        ("spark", "date") => "DATE",
        ("spark", "datetime" or "timestamp") => "TIMESTAMP",
        ("spark", "string") => "STRING",
        ("spark", _) => "DOUBLE",
        ("duckdb", "integer") => "BIGINT",
        ("duckdb", "date") => "DATE",
        ("duckdb", "datetime" or "timestamp") => "TIMESTAMP",
        ("duckdb", "string") => "VARCHAR",
        ("duckdb", _) => "DOUBLE",
        ("bigquery", "integer") => "INT64",
        ("bigquery", "date") => "DATE",
        ("bigquery", "datetime" or "timestamp") => "TIMESTAMP",
        ("bigquery", "string") => "STRING",
        ("bigquery", _) => "FLOAT64",
        ("databricks", "integer") => "BIGINT",
        ("databricks", "date") => "DATE",
        ("databricks", "datetime" or "timestamp") => "TIMESTAMP",
        ("databricks", "string") => "STRING",
        ("databricks", _) => "DOUBLE",
        ("oracledb", "integer") => "NUMBER(19)",
        ("oracledb", "date") => "DATE",
        ("oracledb", "datetime" or "timestamp") => "TIMESTAMP",
        ("oracledb", "string") => "VARCHAR2(400 CHAR)",
        ("oracledb", _) => "BINARY_DOUBLE",
        ("mssql", "integer") => "BIGINT",
        ("mssql", "date") => "DATE",
        ("mssql", "datetime" or "timestamp") => "DATETIME2",
        ("mssql", "string") => "NVARCHAR(400)",
        ("mssql", _) => "FLOAT",
        (_, "integer") => "BIGINT",
        (_, "date") => "DATE",
        (_, "datetime" or "timestamp") => "TIMESTAMP",
        ("mysql", "string") => "VARCHAR(400)",
        (_, "string") => "VARCHAR(400)",
        ("mysql", _) => "DOUBLE",
        ("snowflake", _) => "FLOAT",
        _ => "DOUBLE PRECISION",
    };

    private static string Str(string platform, string s)
    {
        if (s.Length > 400) s = s[..400];
        return platform switch
        {
            "bigquery" or "databricks" or "spark" => "'" + s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n") + "'",
            "mysql" => "'" + s.Replace("\\", "\\\\").Replace("'", "''") + "'",
            "mssql" => "N'" + s.Replace("'", "''") + "'",
            _ => "'" + s.Replace("'", "''") + "'",
        };
    }

    private static string DateLit(string platform, DateTime d, bool time) => platform switch
    {
        "mssql" => $"CAST('{d.ToString(time ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd", CultureInfo.InvariantCulture)}' AS {(time ? "DATETIME2" : "DATE")})",
        _ => $"{(time ? "TIMESTAMP" : "DATE")} '{d.ToString(time ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd", CultureInfo.InvariantCulture)}'",
    };

    private static string Literal(string platform, string type, JsonElement v)
    {
        if (v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "NULL";
        switch (type)
        {
            case "date" or "datetime" or "timestamp":
                var text = v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
                return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                    ? DateLit(platform, d, type != "date") : "NULL";
            case "string":
                return Str(platform, v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText());
            default:
                double n;
                if (v.ValueKind == JsonValueKind.Number) n = v.GetDouble();
                else if (v.ValueKind == JsonValueKind.True) n = 1;
                else if (v.ValueKind == JsonValueKind.False) n = 0;
                else if (!double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return "NULL";
                if (double.IsNaN(n) || double.IsInfinity(n)) return "NULL";
                return type == "integer" ? Math.Round(n).ToString("0", CultureInfo.InvariantCulture) : n.ToString("R", CultureInfo.InvariantCulture);
        }
    }

    private string ResolveTarget(Plan p, string? requested, string tableKey, Route r)
    {
        var parts = (string.IsNullOrWhiteSpace(requested) ? DefaultTarget(p, tableKey, r) : requested.Trim()).Split('.');
        if (r.Engine != null)
        {
            if (parts.Length != 3 || parts.Any(x => !Part.IsMatch(x)))
                throw new DecisionIqException(400, $"Use catalog.namespace.name on {r.Label}, e.g. {DefaultTarget(p, tableKey, r)}.");
            if (!parts[0].Equals(r.Engine.Catalog, StringComparison.OrdinalIgnoreCase))
                throw new DecisionIqException(400, $"{r.Label} writes through catalog {r.Engine.Catalog}: start the name with {r.Engine.Catalog}.");
            return string.Join(".", parts);
        }
        if (parts.Length is < 1 or > 3 || parts.Any(x => !Part.IsMatch(x)))
            throw new DecisionIqException(400, "Use letters, digits and underscores for the name, e.g. schema.diq_shift_roster.");
        if (p.Platform is "mssql" or "postgresql" or "bigquery" && parts.Length == 3) parts = parts[1..];
        if (p.Platform == "bigquery" && parts.Length != 2) throw new DecisionIqException(400, "Use dataset.name for BigQuery, e.g. decisioniq_plans.diq_shift_roster.");
        return string.Join(".", parts);
    }

    private sealed record Built(string Target, List<PublishColumn> Columns, string Create, string Delete, List<string> Inserts, int Rows);

    private async Task<Built> BuildAsync(Plan p, PublishRequest req, string publishedAt, Route r, CancellationToken ct)
    {
        var t = p.Tables.FirstOrDefault(x => x.Key == req.Table);
        if (t.Key == null) throw new DecisionIqException(400, "Choose one of the run's tables.");
        var target = ResolveTarget(p, req.Target, t.Key, r);
        var pf = r.Dialect;
        var cols = new List<(string Key, PublishColumn Col)>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in t.Columns.EnumerateArray())
        {
            var key = c.GetProperty("key").GetString() ?? "";
            var type = c.TryGetProperty("type", out var ty) ? ty.GetString() ?? "string" : "string";
            var name = ColumnName(key);
            while (!used.Add(name)) name += "_2";
            cols.Add((key, new PublishColumn { Name = name, Label = c.TryGetProperty("label", out var l) ? l.GetString() ?? key : key, Type = type, SqlType = SqlType(pf, type) }));
        }
        var meta = new (string Name, string Label, string Type)[]
        {
            ("diq_run_id", "DecisionIQ run", "string"), ("diq_scenario", "Scenario", "string"), ("diq_objective", "Plan objective", "number"),
            ("diq_published_by", "Published by", "string"), ("diq_published_at", "Published at", "timestamp"),
        };
        var all = cols.Select(x => x.Col).Concat(meta.Select(m => new PublishColumn { Name = m.Name, Label = m.Label, Type = m.Type, SqlType = SqlType(pf, m.Type), Meta = true })).ToList();
        var defs = string.Join(",\n  ", all.Select(c => $"{c.Name} {c.SqlType}"));
        var create = pf switch
        {
            "mssql" => $"IF OBJECT_ID(N'{target}', N'U') IS NULL\nCREATE TABLE {target} (\n  {defs}\n)",
            "oracledb" => $"BEGIN\n  EXECUTE IMMEDIATE 'CREATE TABLE {target} ({defs.Replace("\n  ", " ")})';\nEXCEPTION WHEN OTHERS THEN IF SQLCODE != -955 THEN RAISE; END IF;\nEND;",
            "spark" => $"CREATE TABLE IF NOT EXISTS {target} (\n  {defs}\n) USING iceberg",
            _ => $"CREATE TABLE IF NOT EXISTS {target} (\n  {defs}\n)",
        };
        var runLit = Str(pf, p.Run.Key);
        var delete = $"DELETE FROM {target} WHERE diq_run_id = {runLit}";
        var objective = p.Run.Result is { } res && res.TryGetProperty("objective", out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty("optimized", out var ov) && ov.ValueKind == JsonValueKind.Number
            ? ov.GetDouble().ToString("R", CultureInfo.InvariantCulture) : "NULL";
        var by = (await _db.Users.Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct)) ?? $"user {_user.UserId}";
        var stamp = $"{runLit}, {Str(pf, p.Run.ScenarioName)}, {objective}, {Str(pf, by)}, {DateLit(pf, DateTime.Parse(publishedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal), true)}";
        var names = string.Join(", ", all.Select(c => c.Name));
        var values = t.Rows.EnumerateArray().Select(row =>
            "(" + string.Join(", ", cols.Select(c => Literal(pf, c.Col.Type, row.TryGetProperty(c.Key, out var v) ? v : default))) + ", " + stamp + ")").ToList();
        // multi-row VALUES (SQL Server ≤1000 rows; Oracle has no multi-row VALUES before 23ai → INSERT ALL)
        var size = pf == "oracledb" ? 200 : 500;
        var inserts = values.Chunk(size).Select(chunk => pf == "oracledb"
            ? "INSERT ALL\n" + string.Join("\n", chunk.Select(v => $"  INTO {target} ({names}) VALUES {v}")) + "\nSELECT 1 FROM DUAL"
            : $"INSERT INTO {target} ({names}) VALUES\n" + string.Join(",\n", chunk)).ToList();
        return new Built(target, all, create, delete, inserts, values.Count);
    }

    /// <summary>A plan table this product's runs already published to (the catalog only sees it after a metadata refresh).</summary>
    private async Task<bool> PublishedBeforeAsync(Plan p, string target)
    {
        var hits = await _arango.QueryAsync<int>(
            "FOR r IN @@c FILTER r.productId == @p AND r.companyId == @co AND r.published != null FOR x IN r.published FILTER LOWER(x.target) == LOWER(@t) LIMIT 1 RETURN 1",
            new Dictionary<string, object> { { "@c", DecisionIqService.RunCollection }, { "p", p.Run.ProductId }, { "co", _user.CompanyId }, { "t", target } });
        return hits.Count > 0;
    }

    public async Task<PublishPreview> PreviewAsync(long productId, string runKey, PublishRequest req, CancellationToken ct)
    {
        var p = await LoadAsync(productId, runKey, ct);
        if (string.IsNullOrWhiteSpace(req.Table)) req.Table = p.Tables[0].Key;
        var (all, r) = await RouteAsync(p, req.Via, ct);
        var tables = p.Tables.Select(t => new PublishTableOption { Key = t.Key, Title = t.Title, Rows = t.Rows.GetArrayLength(), DefaultTarget = DefaultTarget(p, t.Key, r) }).ToList();
        if (r.Via == "workiq")
        {
            var name = WorkbookName(p);
            return new PublishPreview
            {
                Connection = "WorkIQ", Platform = "workiq", SourceTable = p.SourceTable, Tables = tables, Table = req.Table, Target = $"My Drive › DecisionIQ › {name}",
                Rows = p.Tables.Where(t => req.Tables is not { Count: > 0 } || req.Tables.Contains(t.Key)).Sum(t => t.Rows.GetArrayLength()),
                Published = p.Run.Published ?? new(), Destinations = all, Via = r.Via,
            };
        }
        var b = await BuildAsync(p, req, DateTime.UtcNow.ToString("o"), r, ct);
        var first = b.Inserts.FirstOrDefault() ?? "";
        var lines = first.Split('\n');
        if (lines.Length > 5) first = string.Join("\n", lines.Take(4)) + $"\n  … {b.Rows - 3:N0} more rows";
        return new PublishPreview
        {
            Connection = r.Engine != null ? $"{r.Label} · catalog {r.Engine.Catalog}" : p.Connection.Name ?? "", ConnectionId = p.Connection.Id,
            Platform = r.Engine != null ? "engine_" + r.Engine.Type : p.Connection.PlatformName ?? p.Platform,
            SourceTable = p.SourceTable,
            Schemas = r.Engine != null ? r.Engine.Namespaces.Select(n => $"{r.Engine.Catalog}.{n}").ToList() : await _writer.SchemasAsync(p.SourceTableId),
            Tables = tables, Table = req.Table, Target = b.Target,
            Exists = (r.Engine == null && await _writer.ExistsAsync(p.SourceTableId, b.Target)) || await PublishedBeforeAsync(p, b.Target),
            Rows = b.Rows, Columns = b.Columns,
            Statement = Replaces(r) ? $"{b.Create.TrimEnd(';')};\n\n{b.Delete};\n\n{first};" : $"{b.Create.TrimEnd(';')};\n\n{first};",
            Batches = b.Inserts.Count, Published = p.Run.Published ?? new(), Destinations = all, Via = r.Via, Replaces = Replaces(r),
        };
    }

    /// <summary>
    /// Whether a re-publish removes the run's earlier rows. Spark deletes copy-on-write (rewrites data files); Trino and
    /// DuckDB write Iceberg delete files, which catalogs such as Unity Catalog refuse below format v3, so they only append.
    /// </summary>
    private static bool Replaces(Route r) => r.Engine == null || r.Engine.Type == "spark";

    private static string WorkbookName(Plan p) =>
        Regex.Replace($"{p.Run.ScenarioName} plan {p.Run.StartedAt:yyyy-MM-dd HHmm} UTC", @"[\\/:*?""<>|]", "-") + ".xlsx";

    /// <param name="denyReason">the caller's write-back permission on the source table (null = allowed)</param>
    public async Task<RunPublication> PublishAsync(long productId, string runKey, PublishRequest req, Func<string, Task<string?>> denyReason, CancellationToken ct)
    {
        var p = await LoadAsync(productId, runKey, ct);
        var (_, r) = await RouteAsync(p, req.Via, ct);
        var at = DateTime.UtcNow;
        var by = (await _db.Users.Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct)) ?? "";
        RunPublication pub;
        string? catalogTarget = null;
        if (r.Via == "workiq") pub = await SaveWorkbookAsync(p, req, at, by, ct);
        else
        {
            if (await denyReason(p.SourceTableId) is { } why) throw new DecisionIqException(403, "Publishing writes to the source: " + why);
            var b = await BuildAsync(p, req, at.ToString("o"), r, ct);
            var step = "creating the table";
            try
            {
                if (r.Engine != null)
                {
                    step = $"running on {r.Label}";
                    var steps = new List<string> { b.Create };
                    if (Replaces(r)) steps.Add(b.Delete);
                    await _engines.ExecuteStatementsAsync(r.Engine.Key, p.SourceTableId, steps.Concat(b.Inserts).ToList(), ct);
                }
                else
                {
                    await _writer.ExecuteAsync(p.Connection, b.Create, ct);
                    step = "removing this run's earlier rows";
                    await _writer.ExecuteAsync(p.Connection, b.Delete, ct);
                    step = "writing the rows";
                    foreach (var ins in b.Inserts) await _writer.ExecuteAsync(p.Connection, ins, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not DecisionIqException)
            {
                _log.LogWarning("DecisionIQ publish of run {Run} to {Target} via {Via} failed while {Step}: {Error}", LogSafe.Clean(runKey), LogSafe.Clean(b.Target), LogSafe.Clean(r.Via), step, ex.Message);
                // engines append JVM / Python stack traces: keep the message
                var msg = Regex.Replace(ex.Message, @"\s*(JVM stacktrace:|Traceback \(most recent)[\s\S]*$", "").Trim();
                if (Regex.IsMatch(msg, "denied|permission|not authorized|insufficient|privilege|forbidden|403|read.?only", RegexOptions.IgnoreCase))
                    msg = (r.Engine != null
                        ? $"The catalog {r.Engine.Catalog} vended read-only access for {b.Target}: the account behind it needs write (create table / insert) rights on that namespace. "
                        : $"The connection '{p.Connection.Name}' can read but not write to {b.Target}. Give its account create/insert rights on that schema (or pick another schema). ")
                        + "Source said: " + msg;
                throw new DecisionIqException(400, $"{r.Label}: failed while {step}. {msg}");
            }
            var audit = new WriteBackDb
            {
                CompanyId = _user.CompanyId, ConnectionId = p.Connection.Id, SourceRepositoryId = p.SourceTableId, Kind = "plan", Target = b.Target,
                Statement = $"-- via {r.Via}\n{b.Create.TrimEnd(';')};\n{b.Delete};\n-- {b.Inserts.Count} INSERT statement(s), {b.Rows} rows, run {runKey}", CreatedBy = _user.UserId,
            };
            _db.WriteBacks.Add(audit);
            await _db.SaveChangesAsync(ct);
            catalogTarget = CatalogName(p, r, b.Target);
            pub = new RunPublication
            {
                Table = req.Table, Target = b.Target, Connection = r.Engine != null ? $"{r.Label} → {p.Connection.Name}" : p.Connection.Name ?? "",
                Platform = r.Engine != null ? r.Engine.Type : p.Connection.PlatformName ?? "", Rows = b.Rows, At = at, By = by, WriteBackId = audit.Id, Via = r.Via,
            };
        }
        await RecordLineageAsync(p, r, req, pub, catalogTarget);
        var list = (p.Run.Published ?? new()).Where(x => !(x.Table == pub.Table && x.Target.Equals(pub.Target, StringComparison.OrdinalIgnoreCase))).Append(pub).ToList();
        await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { published: @p } IN @@c OPTIONS { mergeObjects: false }",
            new Dictionary<string, object> { { "@c", DecisionIqService.RunCollection }, { "k", runKey }, { "p", list } });
        _log.LogInformation("DecisionIQ: user {User} published run {Run} ({Table}, {Rows} rows) to {Target} via {Via}", _user.UserId, LogSafe.Clean(runKey), LogSafe.Clean(pub.Table), pub.Rows, LogSafe.Clean(pub.Target), LogSafe.Clean(r.Via));
        return pub;
    }

    // ------------------------------------------------------------------ Excel in WorkIQ

    /// <summary>The run as a workbook in My Drive › DecisionIQ: a Summary sheet (scenario, run, objective, KPIs), the solver comparison (Compare all) and one sheet per table.</summary>
    private async Task<RunPublication> SaveWorkbookAsync(Plan p, PublishRequest req, DateTime at, string by, CancellationToken ct)
    {
        var chosen = p.Tables.Where(t => req.Tables is not { Count: > 0 } || req.Tables.Contains(t.Key)).ToList();
        if (chosen.Count == 0) throw new DecisionIqException(400, "Choose at least one table for the workbook.");
        var result = p.Run.Result!.Value;
        var sheets = new List<(string Name, List<string> Header, List<List<object?>> Rows)>();
        var summary = new List<List<object?>>
        {
            new() { "Scenario", p.Run.ScenarioName }, new() { "Run", p.Run.Key }, new() { "Run at (UTC)", p.Run.StartedAt.ToString("yyyy-MM-dd HH:mm") },
            new() { "Run by", p.Run.By }, new() { "Status", p.Run.Status }, new() { "Engine / solver", $"{p.Run.Engine} / {p.Run.Solver}" },
            new() { "Ontology version", p.Run.Ontology.Version }, new() { "Source", $"{p.Connection.Name} ({p.SourceTable})" },
            new() { "Exported by", by }, new() { "Exported at (UTC)", at.ToString("yyyy-MM-dd HH:mm") },
        };
        if (result.TryGetProperty("objective", out var o) && o.ValueKind == JsonValueKind.Object)
        {
            summary.Add(new() { "" });
            summary.Add(new() { "Objective", o.TryGetProperty("label", out var l) ? l.GetString() : "" });
            if (o.TryGetProperty("baseline", out var bv) && bv.ValueKind == JsonValueKind.Number) summary.Add(new() { "Baseline", bv.GetDouble() });
            if (o.TryGetProperty("optimized", out var ov) && ov.ValueKind == JsonValueKind.Number) summary.Add(new() { "Optimized", ov.GetDouble() });
        }
        if (result.TryGetProperty("kpis", out var kpis) && kpis.ValueKind == JsonValueKind.Array)
        {
            summary.Add(new() { "" });
            summary.Add(new() { "KPI", "Baseline", "Optimized", "Unit" });
            foreach (var k in kpis.EnumerateArray())
                summary.Add(new()
                {
                    k.TryGetProperty("label", out var kl) ? kl.GetString() : "",
                    k.TryGetProperty("baseline", out var kb) && kb.ValueKind == JsonValueKind.Number ? kb.GetDouble() : null,
                    k.TryGetProperty("optimized", out var ko) && ko.ValueKind == JsonValueKind.Number ? ko.GetDouble() : null,
                    k.TryGetProperty("unit", out var ku) ? ku.GetString() : "",
                });
        }
        sheets.Add(("Summary", new List<string> { "Item", "Value", "", "" }, summary));
        // Compare all solvers: every solver that ran on the same model, and the one whose plan this is
        if (result.TryGetProperty("stats", out var st) && st.TryGetProperty("comparison", out var cmp) && cmp.ValueKind == JsonValueKind.Array)
        {
            var rows = cmp.EnumerateArray()
                .Where(c => c.TryGetProperty("status", out var cs) && cs.GetString() != "Not available"
                            && !(c.TryGetProperty("solverId", out var id) && (id.GetString() ?? "").Contains("cuopt") && (!c.TryGetProperty("objective", out var co) || co.ValueKind != JsonValueKind.Number)))
                .Select(c => new List<object?>
                {
                    c.TryGetProperty("solver", out var sv) ? sv.GetString() : "",
                    c.TryGetProperty("version", out var ve) ? ve.GetString() : "",
                    c.TryGetProperty("status", out var ss) ? ss.GetString() : "",
                    c.TryGetProperty("objective", out var ob) && ob.ValueKind == JsonValueKind.Number ? ob.GetDouble() : null,
                    c.TryGetProperty("gap", out var g) && g.ValueKind == JsonValueKind.Number ? g.GetDouble() : null,
                    c.TryGetProperty("seconds", out var se) && se.ValueKind == JsonValueKind.Number ? se.GetDouble() : null,
                    c.TryGetProperty("chosen", out var ch) && ch.ValueKind == JsonValueKind.True ? "Kept" : "",
                    c.TryGetProperty("note", out var nt) ? nt.GetString() : "",
                }).ToList();
            if (rows.Count > 0)
                sheets.Add(("Solver comparison", new List<string> { "Solver", "Version", "Status", "Objective", "Gap", "Seconds", "Plan", "Note" }, rows));
        }
        // every table of the run (plan tables chosen + the rules applied)
        var all = result.TryGetProperty("tables", out var ts) && ts.ValueKind == JsonValueKind.Array ? ts.EnumerateArray().ToList() : new();
        foreach (var t in all)
        {
            var key = t.GetProperty("key").GetString() ?? "";
            if (key != "rules" && !chosen.Any(c => c.Key == key)) continue;
            var cols = t.GetProperty("columns").EnumerateArray().Select(c => (Key: c.GetProperty("key").GetString() ?? "", Label: c.TryGetProperty("label", out var cl) ? cl.GetString() ?? "" : "")).ToList();
            var rows = t.TryGetProperty("rows", out var rr) && rr.ValueKind == JsonValueKind.Array
                ? rr.EnumerateArray().Select(row => cols.Select(c => row.TryGetProperty(c.Key, out var v) ? Cell(v) : null).ToList()).ToList() : new();
            var title = t.TryGetProperty("title", out var tt) ? tt.GetString() ?? key : key;
            sheets.Add((SheetName(title, sheets.Select(x => x.Name)), cols.Select(c => c.Label).ToList(), rows));
        }
        var bytes = Xlsx(sheets);
        var folder = await _workIq.FolderPathAsync(_user.CompanyId, _user.UserId, new[] { "DecisionIQ" }, ct);
        using var ms = new MemoryStream(bytes);
        var name = WorkbookName(p);
        var file = await _workIq.CreateFileAsync(_user.CompanyId, _user.UserId, folder, name, ms, ct,
            contentType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        return new RunPublication
        {
            Table = string.Join(",", chosen.Select(c => c.Key)), Target = $"My Drive › DecisionIQ › {file.Name}", Connection = "WorkIQ", Platform = "xlsx",
            Rows = chosen.Sum(c => c.Rows.GetArrayLength()), At = at, By = by, Via = "workiq", FileId = file.Id,
        };
    }

    private static object? Cell(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.GetDouble(),
        JsonValueKind.String => v.GetString(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => v.GetRawText(),
    };

    private static string SheetName(string title, IEnumerable<string> used)
    {
        var n = Regex.Replace(title, @"[\[\]:*?/\\]", " ").Trim();
        if (n.Length > 31) n = n[..31].Trim();
        var baseName = n;
        for (var i = 2; used.Contains(n, StringComparer.OrdinalIgnoreCase); i++) n = (baseName.Length > 28 ? baseName[..28] : baseName) + " " + i;
        return n;
    }

    /// <summary>A plain .xlsx (inline strings, numbers, bold header, frozen first row).</summary>
    private static byte[] Xlsx(List<(string Name, List<string> Header, List<List<object?>> Rows)> sheets)
    {
        using var ms = new MemoryStream();
        using (var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Create(ms, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new X.Workbook();
            var styles = wb.AddNewPart<DocumentFormat.OpenXml.Packaging.WorkbookStylesPart>();
            styles.Stylesheet = new X.Stylesheet(
                new X.Fonts(new X.Font(), new X.Font(new X.Bold())),
                new X.Fills(new X.Fill(new X.PatternFill { PatternType = X.PatternValues.None }), new X.Fill(new X.PatternFill { PatternType = X.PatternValues.Gray125 })),
                new X.Borders(new X.Border()),
                new X.CellFormats(new X.CellFormat(), new X.CellFormat { FontId = 1, ApplyFont = true }));
            var list = wb.Workbook.AppendChild(new X.Sheets());
            uint id = 1;
            foreach (var (name, header, rows) in sheets)
            {
                var ws = wb.AddNewPart<DocumentFormat.OpenXml.Packaging.WorksheetPart>();
                var data = new X.SheetData();
                X.Row Row(IEnumerable<object?> cells, bool bold) => new(cells.Select(c => c switch
                {
                    double d => new X.Cell { DataType = X.CellValues.Number, CellValue = new X.CellValue(d.ToString("R", CultureInfo.InvariantCulture)), StyleIndex = bold ? 1u : 0u },
                    int n => new X.Cell { DataType = X.CellValues.Number, CellValue = new X.CellValue(n.ToString(CultureInfo.InvariantCulture)), StyleIndex = bold ? 1u : 0u },
                    null => new X.Cell(),
                    _ => new X.Cell { DataType = X.CellValues.InlineString, InlineString = new X.InlineString(new X.Text(Clip(c.ToString() ?? "", 32000))), StyleIndex = bold ? 1u : 0u },
                }));
                data.Append(Row(header, true));
                foreach (var r in rows) data.Append(Row(r, false));
                ws.Worksheet = new X.Worksheet(
                    new X.SheetViews(new X.SheetView(new X.Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = X.PaneValues.BottomLeft, State = X.PaneStateValues.Frozen }) { WorkbookViewId = 0 }),
                    new X.Columns(new X.Column { Min = 1, Max = (uint)Math.Max(1, header.Count), Width = 20, CustomWidth = true }),
                    data);
                list.Append(new X.Sheet { Id = wb.GetIdOfPart(ws), SheetId = id++, Name = name });
            }
            wb.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..n];
}
