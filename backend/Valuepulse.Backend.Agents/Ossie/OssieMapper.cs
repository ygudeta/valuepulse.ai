// The ValuePulse semantic models (SemanticViewVertex, Measure, …) are not nullable-annotated.
#pragma warning disable CS8601
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.Graph;
using SV = ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Ossie;

/// <summary>One table's semantics to export: its semantic view plus what the catalog knows about the table.</summary>
public sealed class OssieTableInput
{
    public SV.SemanticViewVertex View { get; set; } = null!;
    /// <summary>Table key (without "Table/"); defaults to the view's TableId.</summary>
    public string? TableKey { get; set; }
    /// <summary>Fully qualified physical name (catalog.schema.table); defaults to the view's provenance.</summary>
    public string? Source { get; set; }
    /// <summary>Short table name used for the dataset name; defaults to the last part of the source.</summary>
    public string? TableName { get; set; }
    /// <summary>Connection engine (Databricks, Snowflake, BigQuery, PostgreSQL …); defaults to the view's provenance.</summary>
    public string? Engine { get; set; }
    /// <summary>Physical columns with their certified descriptions and profiles; defaults to the view's own copy.</summary>
    public List<ColumnVertex>? Columns { get; set; }
}

public sealed class OssieModelInput
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public long? ProductId { get; set; }
    /// <summary>"asset", "360", or "table".</summary>
    public string? Kit { get; set; }
    public List<OssieTableInput> Tables { get; set; } = new();
}

public sealed class OssieImportOptions
{
    /// <summary>
    /// Maps a dataset to a table key: (ValuePulse table_id from the extension or null, dataset source) → table key or
    /// null when it matches no table. Default: the extension's table_id.
    /// </summary>
    public Func<string?, string, string?>? ResolveTableKey { get; set; }

    /// <summary>Engine of a table (to pick that engine's dialect among <c>nonportable_dialects</c>).</summary>
    public Func<string, string?>? EngineForTableKey { get; set; }
}

public sealed class OssieImportedDataset
{
    public string DatasetName { get; set; } = "";
    public string Source { get; set; } = "";
    public string? TableKey { get; set; }
    /// <summary>The Ossie dialect expressions were read in (null = the portable <c>sql</c>).</summary>
    public string? Dialect { get; set; }
    /// <summary>Semantics as ValuePulse stores them (Measures, Dimensions, Relationships, UniqueKey, …).</summary>
    public SV.SemanticViewVertex View { get; set; } = new();
}

public sealed class OssieImportResult
{
    public List<OssieImportedDataset> Datasets { get; } = new();
    public List<OssieIssue> Issues { get; } = new();
}

/// <summary>
/// Maps ValuePulse semantics (one <see cref="SV.SemanticViewVertex"/> per table) to and from an Apache Ossie semantic
/// model (core spec <see cref="OssieSpec.Version"/>): one dataset per table, every physical column and derived
/// dimension as a field, measures as dataset-scoped metrics, joins as relationships. ValuePulse-only state goes in a
/// <c>VALUEPULSE</c> non-portable extension; other vendors' extensions are carried through unchanged.
/// Does not touch the Cortex-style prompt YAML (<see cref="Agents.Intent.SemanticModelMapper"/>).
/// </summary>
public static class OssieMapper
{
    private static readonly Regex SimpleIdent = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    // ================================================================== dialects & types

    /// <summary>
    /// The Ossie <c>dialect</c> token for a connection engine (tokens from extensions/dialects.md where one exists).
    /// Null when the engine is unknown.
    /// </summary>
    public static string? DialectForEngine(string? engine)
    {
        if (string.IsNullOrWhiteSpace(engine)) return null;
        var e = engine.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
        return e switch
        {
            "unknown" or "none" => null,
            "databricks" or "spark" or "sparksql" or "deltalake" or "unitycatalog" => "DATABRICKS",
            "snowflake" => "SNOWFLAKE",
            "bigquery" or "googlebigquery" or "biglake" => "BIGQUERY",
            "postgres" or "postgresql" or "pg" => "POSTGRES",
            "redshift" or "amazonredshift" => "REDSHIFT",
            "trino" or "presto" or "starburst" or "athena" => "TRINO",
            "clickhouse" => "CLICKHOUSE",
            "mysql" or "mariadb" => "MYSQL",
            "sqlserver" or "mssql" or "tsql" or "azuresql" or "azuresqldatabase" or "synapse" or "fabric" => "TSQL",
            "oracle" or "oracledb" => "ORACLE",
            "duckdb" => "DUCKDB",
            "sqlite" => "SQLITE",
            _ => Regex.Replace(engine.Trim().ToUpperInvariant(), "[^A-Z0-9_]+", "_"),
        };
    }

    /// <summary>Ossie DataType for a physical/semantic type name; null when unknown.</summary>
    public static string? MapDataType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = raw.Trim().ToLowerInvariant();
        var head = Regex.Match(t, @"^[a-z_ 0-9]+").Value.Trim();
        if (t.Contains("with time zone") || t.Contains("timestamptz") || t.Contains("timestamp_tz") || t.Contains("timestamp_ltz") || t.Contains("datetimeoffset"))
            return "DateTimeTz";
        if (head.StartsWith("timestamp") || head.StartsWith("datetime") || head == "smalldatetime") return "DateTime";
        if (head == "date") return "Date";
        if (head.StartsWith("time")) return "Time";
        if (head is "bool" or "boolean" or "bit") return "Boolean";
        if (head is "int" or "integer" or "bigint" or "smallint" or "tinyint" or "mediumint" or "long" or "short" or "byte" or "int2" or "int4" or "int8" or "int64" or "int32" or "serial" or "bigserial")
            return "Integer";
        if (head.StartsWith("number"))
        {
            // NUMBER(p,0) is an integer; NUMBER / NUMBER(p,s>0) exact decimal
            var scale = Regex.Match(t, @"\(\s*\d+\s*,\s*(\d+)\s*\)");
            return scale.Success && scale.Groups[1].Value == "0" ? "Integer" : "Decimal";
        }
        if (head is "decimal" or "numeric" or "money" or "smallmoney" or "bignumeric" or "dec") return "Decimal";
        if (head is "float" or "double" or "real" or "float4" or "float8" or "float64" or "double precision" or "binary_double" or "binary_float") return "Float";
        if (head is "string" or "text" or "varchar" or "char" or "nvarchar" or "nchar" or "character" or "character varying" or "uuid" or "uniqueidentifier" or "enum" or "citext" or "ntext" or "clob" or "nvarchar2" or "varchar2" or "tinytext" or "mediumtext" or "longtext")
            return "String";
        return "Opaque";
    }

    private static bool IsTemporal(string? ossieType) => ossieType is "Date" or "Time" or "DateTime" or "DateTimeTz";

    /// <summary>ValuePulse-style type name for an Ossie DataType (used when the original type name wasn't kept).</summary>
    private static string? TypeNameFor(string? ossieType) => ossieType switch
    {
        null => null,
        "String" => "string",
        "Integer" => "integer",
        "Decimal" => "decimal",
        "Float" => "double",
        "Boolean" => "boolean",
        "Date" => "date",
        "Time" => "time",
        "DateTime" => "timestamp",
        "DateTimeTz" => "timestamp with time zone",
        _ => ossieType.ToLowerInvariant(),
    };

    // ================================================================== export

    public static string ToYaml(OssieModelInput input) => OssieYaml.ToYaml(ToOssie(input));

    public static OssieDocument ToOssie(OssieModelInput input)
    {
        var doc = new OssieDocument
        {
            Name = string.IsNullOrWhiteSpace(input.Name) ? "semantic_model" : input.Name.Trim(),
            Description = Blank(input.Description),
        };

        // dataset names first, so relationships can point at tables exported later
        var usedDatasetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plans = new List<DatasetPlan>();
        foreach (var t in input.Tables.Where(t => t?.View != null))
        {
            var key = NormalizeKey(t.TableKey ?? t.View.TableId);
            var source = Blank(t.Source) ?? Blank(t.View.Provenance?.SourceTable) ?? Blank(t.View.Table?.FullName) ?? key ?? "unknown";
            var shortName = Blank(t.TableName) ?? Blank(t.View.Table?.Name) ?? LastPart(source);
            var name = Unique(Blank(t.View.Ossie?.DatasetName) ?? SanitizeName(shortName), usedDatasetNames);
            var engine = Blank(t.Engine) ?? Blank(t.View.Provenance?.SourceSystem);
            plans.Add(new DatasetPlan(t, key, source, name, engine, DialectForEngine(engine)));
        }

        var byKey = plans.Where(p => p.Key != null).GroupBy(p => p.Key!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var p in plans) doc.Datasets.Add(ExportDataset(p));

        // relationships (need every dataset's fields)
        var relationships = new List<OssieRelationship>();
        var usedRelNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plans)
        {
            foreach (var r in p.Input.View.Relationships ?? new List<SV.Relationship>())
            {
                if (r == null) continue;
                var targetKey = NormalizeKey(r.TargetTableId);
                var rel = targetKey != null && byKey.TryGetValue(targetKey, out var target) ? ExportRelationship(p, target, r, usedRelNames) : null;
                if (rel != null) relationships.Add(rel);
                else p.Unmapped.Add(r); // other end isn't in this model, or the join isn't plain equality
            }
        }
        doc.Relationships = relationships.Count > 0 ? relationships : null;

        // relationships that can't be expressed portably ride along in the dataset's own extension
        for (var i = 0; i < plans.Count; i++)
        {
            if (plans[i].Unmapped.Count == 0) continue;
            var vp = VpData(doc.Datasets[i].Extensions);
            vp["unmapped_relationships"] = JsonSerializer.SerializeToNode(plans[i].Unmapped.Select(r => RelationshipToJson(r)).ToList());
        }

        // model-scoped metrics (measures imported from a model-level Ossie metric)
        var usedModelMetricNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var modelMetrics = new List<OssieMetric>();
        foreach (var p in plans)
            foreach (var m in (p.Input.View.Measures ?? new()).Where(m => m?.Ossie?.Scope == "model"))
                modelMetrics.Add(ExportMetric(m, Unique(m.Name, usedModelMetricNames), null, null, p.Dialect, modelScoped: true));
        doc.Metrics = modelMetrics.Count > 0 ? modelMetrics : null;

        // model level: ValuePulse identity + other vendors' model extensions (kept on the views on import)
        var modelVp = new JsonObject { ["exported_by"] = "ValuePulse" };
        if (input.ProductId != null) modelVp["product_id"] = input.ProductId.Value;
        if (!string.IsNullOrWhiteSpace(input.Kit)) modelVp["kit"] = input.Kit;
        var foreignModel = Dedup(plans.SelectMany(p => p.Input.View.Ossie?.ModelExtensions ?? new()));
        doc.Extensions = BuildExtensions(modelVp, foreignModel);
        var modelAi = plans.Select(p => p.Input.View.Ossie?.ModelAiContextJson).FirstOrDefault(x => x != null);
        if (modelAi != null) doc.AiContext = ParseJson(modelAi);
        return doc;
    }

    private sealed record DatasetPlan(OssieTableInput Input, string? Key, string Source, string Name, string? Engine, string? Dialect)
    {
        /// <summary>Column name → field name.</summary>
        public Dictionary<string, string> FieldByColumn { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Field name → column name for fields that are a plain column.</summary>
        public Dictionary<string, string> ColumnByField { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<SV.Relationship> Unmapped { get; } = new();
    }

    private static OssieDataset ExportDataset(DatasetPlan p)
    {
        var view = p.Input.View;
        var ds = new OssieDataset { Name = p.Name, Source = p.Source, Description = Blank(view.Description) };
        var fields = new List<OssieField>();
        var dims = (view.Dimensions ?? new()).Where(d => d != null && !string.IsNullOrWhiteSpace(d.Name)).ToList();
        var mergedDims = new HashSet<SV.Dimension>();

        // ---- physical columns
        var columns = (p.Input.Columns ?? view.Columns ?? new List<ColumnVertex>())
            .Where(c => c != null && !string.IsNullOrWhiteSpace(c.Name))
            .OrderBy(c => c.OrdinalPosition ?? int.MaxValue).ToList();
        if (columns.Count == 0 && view.TableColumns?.Count > 0)
            columns = view.TableColumns.Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .Select(c => new ColumnVertex { Name = c.Name, DataType = c.DataType, Description = c.Description }).ToList();

        foreach (var col in columns)
        {
            if (p.FieldByColumn.ContainsKey(col.Name)) continue;
            var fieldName = Unique(SimpleIdent.IsMatch(col.Name) ? col.Name : SanitizeName(col.Name), p.Names);
            p.FieldByColumn[col.Name] = fieldName;
            p.ColumnByField[fieldName] = col.Name;
            var dim = dims.FirstOrDefault(d => !mergedDims.Contains(d) && IsPhysicalDimensionOf(d, col.Name));
            if (dim != null) mergedDims.Add(dim);
            fields.Add(ExportColumnField(p, col, fieldName, dim));
        }

        // ---- derived dimensions (and physical ones whose column the catalog didn't list)
        foreach (var d in dims.Where(d => !mergedDims.Contains(d)))
            fields.Add(ExportDimensionField(p, d));

        // ---- the catalog listed no columns: declare the columns the measures aggregate, so their references resolve
        if (columns.Count == 0)
        {
            var known = new HashSet<string>(fields.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var m in (view.Measures ?? new()).Where(m => m != null && m.Ossie?.Scope != "model"))
            {
                var expr = CleanExpression(m.Expression);
                if (expr == null) continue;
                foreach (var r in OssieValidator.References(expr).Where(r => r.Parts.Length == 1 && SimpleIdent.IsMatch(r.Parts[0])))
                {
                    var col = r.Parts[0];
                    if (known.Contains(col) || p.Names.Contains(col)) continue; // a field by that name exists (metrics use field names)
                    var name = Unique(col, p.Names);
                    known.Add(name);
                    p.FieldByColumn.TryAdd(col, name);
                    p.ColumnByField[name] = col;
                    fields.Add(new OssieField
                    {
                        Name = name,
                        Expression = new OssieExpression { Sql = col },
                        Extensions = BuildExtensions(new JsonObject { ["role"] = "column", ["inferred"] = true }, null),
                    });
                }
            }
        }

        ds.Fields = fields.Count > 0 ? fields : null;

        // ---- metrics (dataset-scoped)
        var fieldNames = new HashSet<string>(fields.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        var metrics = new List<OssieMetric>();
        foreach (var m in (view.Measures ?? new()).Where(m => m != null && !string.IsNullOrWhiteSpace(m.Name) && m.Ossie?.Scope != "model"))
        {
            var name = p.Names.Contains(m.Name) ? Unique(SanitizeName(m.Name) + "_metric", p.Names) : Unique(m.Name, p.Names);
            metrics.Add(ExportMetric(m, name, fieldNames, p.ColumnByField, p.Dialect, modelScoped: false));
        }
        ds.Metrics = metrics.Count > 0 ? metrics : null;

        // ---- keys
        var pkFromColumns = columns.Where(c => c.IsPrimaryKey).Select(c => c.Name).ToList();
        var uniqueKey = (view.UniqueKey ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        var pkColumns = uniqueKey.Count > 0 && uniqueKey.All(p.FieldByColumn.ContainsKey) ? uniqueKey : pkFromColumns.Where(p.FieldByColumn.ContainsKey).ToList();
        if (pkColumns.Count > 0)
            ds.PrimaryKey = pkColumns.Select(c => p.FieldByColumn[c]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var uks = view.Ossie?.UniqueKeys?.Where(k => k?.Count > 0 && k.All(fieldNames.Contains)).ToList();
        ds.UniqueKeys = uks?.Count > 0 ? uks : null;

        // ---- AI context: what one row is
        ds.AiContext = BuildAiContext(null, Blank(view.RowGranularity), view.Ossie?.AiContextJson);

        // ---- ValuePulse extension
        var vp = new JsonObject();
        Put(vp, "table_id", p.Key);
        Put(vp, "source_system", p.Engine);
        Put(vp, "dialect", p.Dialect);
        Put(vp, "label", Blank(view.Label));
        Put(vp, "status", Blank(view.Status));
        Put(vp, "method", Blank(view.Method));
        if (view.Version != 0) vp["semantic_version"] = view.Version;
        vp["certified"] = view.CertifiedAt != null;
        Put(vp, "certified_at", view.CertifiedAt?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
        Put(vp, "certified_by", Blank(view.CertifiedByName));
        if (pkColumns.Count > 0 && !(uniqueKey.Count > 0 && uniqueKey.All(p.FieldByColumn.ContainsKey)))
        {
            // primary_key came from the columns' key flags; remember the view's own unique key so an unchanged key round-trips
            vp["pk_columns"] = ToArray(pkColumns);
            vp["unique_key"] = ToArray(uniqueKey);
        }
        else if (uniqueKey.Count > 0 && pkColumns.Count == 0) vp["unique_key"] = ToArray(uniqueKey);
        if (view.Kpis?.Count > 0) vp["kpis"] = JsonSerializer.SerializeToNode(view.Kpis);
        if (view.SampleQueries?.Count > 0) vp["sample_queries"] = JsonSerializer.SerializeToNode(view.SampleQueries);
        if (view.Health != null)
        {
            var h = new JsonObject { ["completeness_score"] = view.Health.CompletenessScore };
            Put(h, "last_profiled_at", view.Health.LastProfiledAt?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
            vp["health"] = h;
        }
        ds.Extensions = BuildExtensions(vp, view.Ossie?.Extensions);
        return ds;
    }

    private static bool IsPhysicalDimensionOf(SV.Dimension d, string column)
    {
        if (!string.Equals(d.Name, column, StringComparison.OrdinalIgnoreCase)) return false;
        var expr = Unquote(CleanExpression(d.Expression));
        return string.IsNullOrEmpty(expr) || string.Equals(expr, column, StringComparison.OrdinalIgnoreCase);
    }

    private static OssieField ExportColumnField(DatasetPlan p, ColumnVertex col, string fieldName, SV.Dimension? dim)
    {
        var profile = col.SemanticProfile;
        var certified = col.Stewardship?.DescriptionBy == "person" && !string.IsNullOrWhiteSpace(col.Description);
        var columnDescription = Blank(col.Description) ?? Blank(profile?.Description) ?? Blank(col.Comment);
        var f = new OssieField
        {
            Name = fieldName,
            Expression = new OssieExpression { Sql = SimpleIdent.IsMatch(col.Name) ? col.Name : QuoteAnsi(col.Name) },
            // a person-certified column description wins; then the dimension's own; then the catalog's
            Description = certified ? col.Description : Blank(dim?.Description) ?? columnDescription,
            DataType = MapDataType(Blank(dim?.DataType) ?? col.DataType),
        };
        var display = Blank(dim?.Label) ?? Blank(profile?.DisplayName);
        if (display != null && display != fieldName) f.DisplayName = display;

        var isTimeByType = IsTemporal(f.DataType);
        if (dim != null) f.Dimension = new OssieDimension { IsTime = dim.IsTimeHierarchy };
        else if (isTimeByType) f.Dimension = new OssieDimension { IsTime = true };

        var synonyms = (dim?.Synonyms ?? new()).Concat(profile?.Synonyms ?? new()).Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        f.AiContext = BuildAiContext(synonyms, null, dim?.Ossie?.AiContextJson);

        var agg = DefaultAggregation(profile?.SuggestedAggregations?.FirstOrDefault());
        if (agg == null && string.Equals(profile?.PrimaryRole, "Identifier", StringComparison.OrdinalIgnoreCase)) agg = "none";
        if (agg != null) f.ExtendedMetadata = new JsonObject { ["default_aggregation"] = agg };

        var vp = new JsonObject { ["role"] = dim != null ? "dimension" : "column" };
        if (fieldName != col.Name) vp["column"] = col.Name;
        Put(vp, "data_type", Blank(dim?.DataType) ?? Blank(col.DataType));
        if (dim != null && !string.IsNullOrWhiteSpace(col.DataType) && col.DataType != dim.DataType) vp["column_data_type"] = col.DataType;
        if (certified)
        {
            vp["description_certified"] = true;
            Put(vp, "description_by", Blank(col.Stewardship?.DescriptionByName));
            // the dimension's own description, restored on import while the certified text is left as is
            if (dim != null && dim.Description != f.Description)
            {
                vp["dimension_description"] = dim.Description ?? "";
                vp["certified_hash"] = ShortHash(f.Description);
            }
        }
        else if (col.Stewardship?.DescriptionBy == "ai") vp["description_by"] = "ai";
        if (dim != null)
        {
            Put(vp, "derivation_type", Blank(dim.DerivationType));
            vp["is_valid"] = dim.IsValid;
        }
        if (col.IsPrimaryKey) vp["is_primary_key"] = true;
        if (col.IsForeignKey)
        {
            vp["is_foreign_key"] = true;
            Put(vp, "references", string.Join(".", new[] { col.ReferencedTable, col.ReferencedColumn }.Where(x => !string.IsNullOrWhiteSpace(x))));
        }
        Put(vp, "primary_role", Blank(profile?.PrimaryRole));
        if (profile?.IsPII == true) vp["is_pii"] = true;
        var classification = dim?.Classification ?? col.Classification;
        if (classification != null) vp["classification"] = JsonSerializer.SerializeToNode(classification);
        if (col.DataProfile != null)
        {
            var dp = col.DataProfile;
            var prof = new JsonObject();
            if (dp.Rows != null) prof["rows"] = dp.Rows;
            if (dp.NonNull != null) prof["non_null"] = dp.NonNull;
            if (dp.Distinct != null) prof["distinct"] = dp.Distinct;
            if (dp.EmptyPct != null && double.IsFinite(dp.EmptyPct.Value)) prof["empty_pct"] = dp.EmptyPct;
            Put(prof, "min", dp.Min);
            Put(prof, "max", dp.Max);
            Put(prof, "format", dp.Format);
            Put(prof, "profiled_at", dp.ProfiledAt?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
            if (prof.Count > 0) vp["profile"] = prof;
        }
        var foreign = dim?.Ossie?.Extensions;
        if (dim == null && p.Input.View.Ossie?.FieldExtensions?.TryGetValue(fieldName, out var fx) == true) foreign = fx;
        f.Extensions = BuildExtensions(vp, foreign);
        return f;
    }

    private static OssieField ExportDimensionField(DatasetPlan p, SV.Dimension d)
    {
        var name = Unique(SimpleIdent.IsMatch(d.Name) ? d.Name : SanitizeName(d.Name), p.Names);
        var expr = CleanExpression(d.Expression) ?? d.SourceColumn ?? d.Name;
        var column = SimpleIdent.IsMatch(expr.Trim()) ? expr.Trim() : UnquotedIdent(expr);
        if (column != null && !p.FieldByColumn.ContainsKey(column))
        {
            // a plain column the catalog didn't list: joins and keys can still find it through this field
            p.FieldByColumn[column] = name;
            p.ColumnByField[name] = column;
        }
        var f = new OssieField
        {
            Name = name,
            Expression = ExportExpression(expr, p.Dialect, column != null, d.Ossie?.Dialects),
            Description = Blank(d.Description),
            DataType = MapDataType(d.DataType),
            Dimension = new OssieDimension { IsTime = d.IsTimeHierarchy },
            AiContext = BuildAiContext(d.Synonyms, null, d.Ossie?.AiContextJson),
        };
        if (Blank(d.Label) != null && d.Label != name) f.DisplayName = d.Label;
        var vp = new JsonObject { ["role"] = "dimension" };
        if (name != d.Name) vp["original_name"] = d.Name;
        Put(vp, "data_type", Blank(d.DataType));
        Put(vp, "derivation_type", Blank(d.DerivationType));
        Put(vp, "source_column", Blank(d.SourceColumn));
        if (d.SourceColumns?.Count > 0) vp["source_columns"] = ToArray(d.SourceColumns);
        vp["is_valid"] = d.IsValid;
        if (d.Classification != null) vp["classification"] = JsonSerializer.SerializeToNode(d.Classification);
        f.Extensions = BuildExtensions(vp, d.Ossie?.Extensions);
        return f;
    }

    private static OssieMetric ExportMetric(SV.Measure m, string name, HashSet<string>? fieldNames, Dictionary<string, string>? columnByField, string? dialect, bool modelScoped)
    {
        var expr = CleanExpression(m.Expression) ?? m.Name;
        var portable = modelScoped ? m.Ossie?.Dialects?.Any() != true : IsPortableAggregate(expr, fieldNames!);
        var metric = new OssieMetric
        {
            Name = name,
            Expression = modelScoped ? new OssieExpression { Sql = expr, Dialects = DialectList(m.Ossie?.Dialects, null) } : ExportExpression(expr, dialect, portable, m.Ossie?.Dialects),
            Description = Blank(m.Description),
            DataType = MetricDataType(expr, m.DataType),
            AiContext = BuildAiContext(m.Synonyms, null, m.Ossie?.AiContextJson),
        };
        if (Blank(m.Label) != null && m.Label != name) metric.DisplayName = m.Label;
        var vp = new JsonObject();
        if (name != m.Name) vp["original_name"] = m.Name;
        Put(vp, "data_type", Blank(m.DataType));
        vp["is_valid"] = m.IsValid;
        if (m.Classification != null) vp["classification"] = JsonSerializer.SerializeToNode(m.Classification);
        metric.Extensions = BuildExtensions(vp, m.Ossie?.Extensions);
        return metric;
    }

    private static string? MetricDataType(string expr, string? raw)
    {
        if (Regex.IsMatch(expr, @"^\s*COUNT\s*\(", RegexOptions.IgnoreCase) && !expr.Contains('/')) return "Integer";
        var t = MapDataType(raw);
        return t is "Integer" or "Decimal" or "Float" ? t : null;
    }

    private static OssieRelationship? ExportRelationship(DatasetPlan from, DatasetPlan to, SV.Relationship r, HashSet<string> usedNames)
    {
        var pairs = ParseJoinPairs(CleanExpression(r.JoinExpression));
        if (pairs == null || pairs.Count == 0) return null;
        var fromCols = new List<string>();
        var toCols = new List<string>();
        foreach (var (lq, lc, rq, rc) in pairs)
        {
            var lFrom = Matches(lq, from);
            var rTo = Matches(rq, to);
            var lTo = Matches(lq, to);
            var rFrom = Matches(rq, from);
            var swap = !(lFrom && rTo) && (lTo && rFrom || lTo && !lFrom);
            var (fc, tc) = swap ? (rc, lc) : (lc, rc);
            if (!from.FieldByColumn.TryGetValue(fc, out var ff) || !to.FieldByColumn.TryGetValue(tc, out var tf)) return null;
            fromCols.Add(ff);
            toCols.Add(tf);
        }
        var rel = new OssieRelationship
        {
            Name = Unique($"{from.Name}_to_{to.Name}", usedNames),
            From = from.Name,
            To = to.Name,
            FromColumns = fromCols,
            ToColumns = toCols,
            Cardinality = NormalizeCardinality(r.Cardinality),
        };
        var ai = r.Ossie?.AiContextJson != null ? ParseJson(r.Ossie.AiContextJson) : null;
        if (ai == null && Blank(r.Description) != null) ai = JsonValue.Create(r.Description);
        rel.AiContext = ai;
        var vp = new JsonObject();
        Put(vp, "original_name", Blank(r.Name));
        Put(vp, "join_expression", Blank(r.JoinExpression));
        Put(vp, "confidence", Blank(r.Confidence));
        if (r.OverlapScore != 0 && double.IsFinite(r.OverlapScore)) vp["overlap_score"] = r.OverlapScore;
        if (ai is not JsonValue) Put(vp, "description", Blank(r.Description)); // else the string ai_context carries it
        Put(vp, "target_table_id", Blank(r.TargetTableId));
        if (rel.Cardinality == null) vp["cardinality"] = r.Cardinality; // null or e.g. ManyToMany (not portable)
        vp["columns"] = ToArray(fromCols.Concat(toCols)); // what the join said at export, to tell an edited join
        rel.Extensions = BuildExtensions(vp, r.Ossie?.Extensions);
        return rel;
    }

    private static bool Matches(string qualifier, DatasetPlan p)
    {
        var q = Unquote(qualifier).ToLowerInvariant();
        if (q.Length == 0) return false;
        var lastQ = LastPart(q);
        var candidates = new[] { p.Source, LastPart(p.Source), p.Name, p.Key, p.Input.TableName, p.Input.View.Label }
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Unquote(x!).ToLowerInvariant());
        return candidates.Any(c => c == q || LastPart(c) == lastQ);
    }

    /// <summary>"LEFT JOIN b ON a.x = b.y AND a.z = b.w" → [(a, x, b, y), (a, z, b, w)]; null when it isn't plain equality.</summary>
    internal static List<(string LeftQualifier, string LeftColumn, string RightQualifier, string RightColumn)>? ParseJoinPairs(string? join)
    {
        if (string.IsNullOrWhiteSpace(join)) return null;
        var on = Regex.Match(join, @"\bON\b(?<cond>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var cond = on.Success ? on.Groups["cond"].Value : join;
        cond = cond.Trim();
        while (cond.StartsWith('(') && cond.EndsWith(')')) cond = cond[1..^1].Trim();
        var result = new List<(string, string, string, string)>();
        foreach (var part in Regex.Split(cond, @"\bAND\b", RegexOptions.IgnoreCase))
        {
            var m = Regex.Match(part.Trim().Trim('(', ')').Trim(), @"^(?<l>[^=<>!\s]+)\s*=\s*(?<r>[^=<>!\s]+)$");
            if (!m.Success) return null;
            var l = SplitQualified(m.Groups["l"].Value);
            var r = SplitQualified(m.Groups["r"].Value);
            if (l == null || r == null) return null;
            result.Add((l.Value.Q, l.Value.C, r.Value.Q, r.Value.C));
        }
        return result;
    }

    private static (string Q, string C)? SplitQualified(string s)
    {
        // last identifier is the column; anything before it is the table qualifier (may itself be dotted / quoted)
        var m = Regex.Match(s.Trim(), @"^(?<q>.+)\.(?<c>""[^""]+""|`[^`]+`|\[[^\]]+\]|[A-Za-z_][A-Za-z0-9_$]*)$");
        if (!m.Success) return null;
        return (Unquote(m.Groups["q"].Value), Unquote(m.Groups["c"].Value));
    }

    // ---- expressions

    private static OssieExpression ExportExpression(string expr, string? dialect, bool portable, List<SV.OssieDialectRecord>? preserved)
    {
        var e = new OssieExpression();
        string? emittedDialect = null;
        if (portable || dialect == null) e.Sql = expr;
        else
        {
            emittedDialect = dialect;
            e.Dialects = new List<OssieDialectExpression> { new() { Dialect = dialect, Expression = expr } };
        }
        foreach (var d in preserved ?? new())
        {
            if (string.IsNullOrWhiteSpace(d.Dialect) || string.IsNullOrWhiteSpace(d.Expression)) continue;
            if (string.Equals(d.Dialect, emittedDialect, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(d.Dialect, OssieSpec.PortableDialect, StringComparison.OrdinalIgnoreCase))
            {
                e.Sql ??= d.Expression;
                continue;
            }
            (e.Dialects ??= new()).Add(new OssieDialectExpression { Dialect = d.Dialect, Expression = d.Expression });
        }
        return e;
    }

    private static List<OssieDialectExpression>? DialectList(List<SV.OssieDialectRecord>? preserved, string? skip)
    {
        var list = (preserved ?? new()).Where(d => !string.IsNullOrWhiteSpace(d.Dialect) && !string.IsNullOrWhiteSpace(d.Expression)
                && !string.Equals(d.Dialect, skip, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(d.Dialect, OssieSpec.PortableDialect, StringComparison.OrdinalIgnoreCase))
            .Select(d => new OssieDialectExpression { Dialect = d.Dialect, Expression = d.Expression }).ToList();
        return list.Count > 0 ? list : null;
    }

    private static readonly HashSet<string> PortableFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "SUM", "AVG", "MIN", "MAX", "COUNT", "COALESCE", "NULLIF",
    };

    private static readonly Regex Token = new(@"\s+|[A-Za-z_][A-Za-z0-9_]*|\d+(\.\d+)?|[()+\-*/,]", RegexOptions.Compiled);

    /// <summary>
    /// True when a measure is plain aggregate arithmetic over the dataset's declared fields (SUM(x), AVG(x),
    /// COUNT(DISTINCT x), SUM(a)/COUNT(b) …), which reads the same in every engine and in OSSIE_SQL_2026.
    /// </summary>
    public static bool IsPortableAggregate(string expr, HashSet<string> fieldNames)
    {
        var tokens = new List<string>();
        var pos = 0;
        while (pos < expr.Length)
        {
            var m = Token.Match(expr, pos);
            if (!m.Success || m.Index != pos) return false;
            if (!string.IsNullOrWhiteSpace(m.Value)) tokens.Add(m.Value);
            pos += m.Length;
        }
        var sawAggregate = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (!char.IsLetter(t[0]) && t[0] != '_') continue;
            var isCall = i + 1 < tokens.Count && tokens[i + 1] == "(";
            if (isCall)
            {
                if (!PortableFunctions.Contains(t)) return false;
                if (t.ToUpperInvariant() is "SUM" or "AVG" or "MIN" or "MAX" or "COUNT") sawAggregate = true;
                continue;
            }
            if (t.Equals("DISTINCT", StringComparison.OrdinalIgnoreCase)) continue;
            if (!fieldNames.Contains(t)) return false;
        }
        // COUNT(*): '*' right after '(' is fine; other '*' are multiplication
        return sawAggregate;
    }

    // ================================================================== import

    public static OssieImportResult FromYaml(string yaml, OssieImportOptions? options = null) =>
        FromOssie(OssieYaml.ParseDocument(yaml), options);

    public static OssieImportResult FromOssie(OssieDocument doc, OssieImportOptions? options = null)
    {
        options ??= new OssieImportOptions();
        var result = new OssieImportResult();
        var foreignModelExt = SplitExtensions(doc.Extensions, out _);

        // ---- datasets
        var byName = new Dictionary<string, (OssieImportedDataset Imported, OssieDataset Ds, Dictionary<string, string> ColumnByField)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < doc.Datasets.Count; i++)
        {
            var ds = doc.Datasets[i];
            var path = $"datasets[{i}]";
            var foreign = SplitExtensions(ds.Extensions, out var vp);
            var vpTableId = Str(vp, "table_id");
            var tableKey = options.ResolveTableKey != null ? options.ResolveTableKey(vpTableId, ds.Source) : vpTableId;
            if (tableKey == null)
                result.Issues.Add(new OssieIssue(path + ".source", $"Dataset '{ds.Name}' (source '{ds.Source}') matches no table here.", OssieIssue.Error));
            var engine = tableKey != null ? options.EngineForTableKey?.Invoke(tableKey) : null;
            var dialect = DialectForEngine(engine) ?? Str(vp, "dialect");

            var view = new SV.SemanticViewVertex
            {
                TableId = tableKey,
                Label = Str(vp, "label") ?? ds.Name,
                Description = ds.Description,
                Ossie = new SV.OssieInterop(),
                Provenance = new SV.Provenance { SourceSystem = engine ?? Str(vp, "source_system"), SourceTable = ds.Source },
            };
            if (!string.Equals(ds.Name, SanitizeName(LastPart(ds.Source)), StringComparison.Ordinal)) view.Ossie.DatasetName = ds.Name;
            ReadAiContext(ds.AiContext, mapInstructions: true, out _, out var rowGrain, out var dsAiRest);
            view.RowGranularity = rowGrain;
            view.Ossie.AiContextJson = dsAiRest;
            if (foreign.Count > 0) view.Ossie.Extensions = foreign;
            if (i == 0)
            {
                if (foreignModelExt.Count > 0) view.Ossie.ModelExtensions = foreignModelExt;
                if (doc.AiContext != null) view.Ossie.ModelAiContextJson = doc.AiContext.ToJsonString();
            }
            // ValuePulse bookkeeping (the API keeps the live values; read here so the objects round-trip whole)
            view.Status = Str(vp, "status")!;
            view.Method = Str(vp, "method")!;
            view.Version = (int)(Double(vp, "semantic_version") ?? 0);
            if (DateTime.TryParse(Str(vp, "certified_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var certifiedAt)) view.CertifiedAt = certifiedAt;
            view.CertifiedByName = Str(vp, "certified_by");
            if (vp?["health"] is JsonObject health)
                view.Health = new SV.Health
                {
                    CompletenessScore = Double(health, "completeness_score") ?? 0,
                    LastProfiledAt = DateTime.TryParse(Str(health, "last_profiled_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var lp) ? lp : null,
                };
            view.Kpis = Deserialize<List<SV.Kpi>>(vp?["kpis"]) ?? new();
            view.SampleQueries = Deserialize<List<SV.GoldenQuery>>(vp?["sample_queries"]) ?? new();

            // fields
            var columnByField = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var fields = ds.Fields ?? new();
            for (var f = 0; f < fields.Count; f++)
            {
                var field = fields[f];
                var ffx = SplitExtensions(field.Extensions, out var fvp);
                var role = Str(fvp, "role") ?? "dimension"; // a field from another tool is a dimension
                var expr = PickExpression(field.Expression, dialect, out var otherDialects);
                var column = Str(fvp, "column") ?? (expr != null && SimpleIdent.IsMatch(expr.Trim()) ? expr.Trim() : UnquotedIdent(expr));
                if (column != null) columnByField[field.Name] = column;
                if (role == "column")
                {
                    if (ffx.Count > 0) (view.Ossie.FieldExtensions ??= new())[field.Name] = ffx;
                    continue;
                }
                ReadAiContext(field.AiContext, mapInstructions: false, out var syn, out _, out var aiRest);
                var rawType = Str(fvp, "data_type");
                var dim = new SV.Dimension
                {
                    Name = OriginalName(field.Name, Str(fvp, "original_name")),
                    Label = field.DisplayName ?? field.Name,
                    // a certified column description is the catalog's; unless it was edited, keep the dimension's own
                    Description = Bool(fvp, "description_certified") == true && fvp!.ContainsKey("dimension_description") && Str(fvp, "certified_hash") == ShortHash(field.Description)
                        ? Blank(Str(fvp, "dimension_description"))
                        : field.Description,
                    DataType = rawType != null && MapDataType(rawType) == field.DataType ? rawType : TypeNameFor(field.DataType) ?? rawType,
                    IsTimeHierarchy = field.Dimension?.IsTime ?? IsTemporal(field.DataType),
                    Expression = expr ?? field.Name,
                    SourceColumn = Str(fvp, "source_column") ?? column,
                    SourceColumns = StrList(fvp, "source_columns") ?? (column != null ? new List<string> { column } : new()),
                    DerivationType = Str(fvp, "derivation_type") ?? (column != null ? "Physical" : "Expression"),
                    IsValid = Bool(fvp, "is_valid") ?? true,
                    Classification = Deserialize<DataClassification>(fvp?["classification"]),
                    Synonyms = syn,
                };
                var interop = Interop(ffx, otherDialects, aiRest, null);
                if (interop != null) dim.Ossie = interop;
                view.Dimensions.Add(dim);
            }

            // metrics
            var metrics = ds.Metrics ?? new();
            foreach (var metric in metrics)
            {
                var measure = ImportMetric(metric, dialect, modelScoped: false);
                view.Measures.Add(measure);
            }

            // keys
            var pkColumns = (ds.PrimaryKey ?? new()).Select(k => columnByField.TryGetValue(k, out var c) ? c : k).ToList();
            var keptPk = StrList(vp, "pk_columns");
            var keptUk = StrList(vp, "unique_key");
            if (keptPk != null && SameSet(keptPk, pkColumns)) view.UniqueKey = keptUk ?? new();
            else if (pkColumns.Count > 0) view.UniqueKey = pkColumns;
            else view.UniqueKey = keptPk == null ? keptUk ?? new() : new();
            if (ds.UniqueKeys?.Count > 0) view.Ossie.UniqueKeys = ds.UniqueKeys;

            // relationships the document couldn't express
            if (vp?["unmapped_relationships"] is JsonArray unmapped)
                foreach (var r in unmapped) if (RelationshipFromJson(r) is { } rel) view.Relationships.Add(rel);

            var imported = new OssieImportedDataset { DatasetName = ds.Name, Source = ds.Source, TableKey = tableKey, Dialect = dialect, View = view };
            result.Datasets.Add(imported);
            byName.TryAdd(ds.Name, (imported, ds, columnByField));
        }

        // ---- relationships (stored on the "from" table, like discovered joins)
        var rels = doc.Relationships ?? new();
        for (var i = 0; i < rels.Count; i++)
        {
            var r = rels[i];
            if (!byName.TryGetValue(r.From, out var from) || !byName.TryGetValue(r.To, out var to))
            {
                result.Issues.Add(new OssieIssue($"relationships[{i}]", $"Relationship '{r.Name}' joins a dataset that isn't in the document.", OssieIssue.Error));
                continue;
            }
            var foreign = SplitExtensions(r.Extensions, out var vp);
            var fromCols = r.FromColumns.Select(c => from.ColumnByField.TryGetValue(c, out var col) ? col : c).ToList();
            var toCols = r.ToColumns.Select(c => to.ColumnByField.TryGetValue(c, out var col) ? col : c).ToList();
            var keptColumns = StrList(vp, "columns");
            var unchanged = keptColumns != null && keptColumns.SequenceEqual(r.FromColumns.Concat(r.ToColumns), StringComparer.OrdinalIgnoreCase);
            var engine = from.Imported.View.Provenance?.SourceSystem;
            string Q(string c) => SimpleIdent.IsMatch(c) ? c : ValuePulse.Backend.DialectRules.QuotedColumnFixer.QuoteIdentifier(c, engine);
            var join = unchanged && Str(vp, "join_expression") is { } kept
                ? kept
                : $"LEFT JOIN {to.Ds.Source} ON " + string.Join(" AND ", fromCols.Zip(toCols, (fc, tc) => $"{from.Ds.Source}.{Q(fc)} = {to.Ds.Source}.{Q(tc)}"));
            // a string ai_context is the join's description; anything else is carried through
            string? description = Str(vp, "description");
            string? aiRest = null;
            if (r.AiContext is JsonValue v && v.GetValueKind() == JsonValueKind.String) description = v.GetValue<string>();
            else if (r.AiContext != null) aiRest = r.AiContext.ToJsonString();
            var rel = new SV.Relationship
            {
                Name = unchanged ? Str(vp, "original_name") ?? r.Name : r.Name,
                TargetTableId = to.Imported.TableKey != null ? "Table/" + to.Imported.TableKey : Str(vp, "target_table_id"),
                JoinExpression = join,
                Confidence = Str(vp, "confidence") ?? "Verified",
                Description = description,
                OverlapScore = Double(vp, "overlap_score") ?? 0,
                Cardinality = r.Cardinality ?? (vp != null && vp.ContainsKey("cardinality") ? Str(vp, "cardinality") : "ManyToOne"),
            };
            var interop = Interop(foreign, null, aiRest, null);
            if (interop != null) rel.Ossie = interop;
            from.Imported.View.Relationships.Add(rel);
        }

        // ---- model-scoped metrics: kept on the first dataset they reference
        foreach (var metric in doc.Metrics ?? new())
        {
            var sql = metric.Expression.Sql ?? metric.Expression.Dialects?.FirstOrDefault()?.Expression ?? "";
            var home = Regex.Matches(sql, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\.\s*[A-Za-z_]")
                .Select(m => m.Groups[1].Value).Select(n => byName.TryGetValue(n, out var h) ? h.Imported : null)
                .FirstOrDefault(x => x != null) ?? result.Datasets.FirstOrDefault();
            if (home == null) continue;
            home.View.Measures.Add(ImportMetric(metric, null, modelScoped: true));
        }

        foreach (var d in result.Datasets)
            if (d.View.Ossie != null && IsEmpty(d.View.Ossie)) d.View.Ossie = null;
        return result;
    }

    private static SV.Measure ImportMetric(OssieMetric metric, string? dialect, bool modelScoped)
    {
        var mfx = SplitExtensions(metric.Extensions, out var mvp);
        string? expr;
        List<SV.OssieDialectRecord>? otherDialects;
        if (modelScoped)
        {
            expr = metric.Expression.Sql ?? metric.Expression.Dialects?.FirstOrDefault()?.Expression;
            otherDialects = metric.Expression.Dialects?.Select(d => new SV.OssieDialectRecord { Dialect = d.Dialect, Expression = d.Expression }).ToList();
            if (otherDialects?.Count == 0) otherDialects = null;
        }
        else expr = PickExpression(metric.Expression, dialect, out otherDialects);
        ReadAiContext(metric.AiContext, mapInstructions: false, out var syn, out _, out var aiRest);
        var rawType = Str(mvp, "data_type");
        var measure = new SV.Measure
        {
            Name = OriginalName(metric.Name, Str(mvp, "original_name")),
            Label = metric.DisplayName ?? metric.Name,
            Description = metric.Description,
            DataType = rawType != null && MetricDataType(expr ?? "", rawType) == metric.DataType ? rawType : TypeNameFor(metric.DataType) ?? rawType,
            Expression = expr ?? metric.Name,
            IsValid = Bool(mvp, "is_valid") ?? true,
            Classification = Deserialize<DataClassification>(mvp?["classification"]),
            Synonyms = syn,
        };
        var interop = Interop(mfx, otherDialects, aiRest, modelScoped ? "model" : null);
        if (interop != null) measure.Ossie = interop;
        return measure;
    }

    /// <summary>The expression in the table's own dialect when the document has one, else the portable <c>sql</c>.</summary>
    private static string? PickExpression(OssieExpression? e, string? dialect, out List<SV.OssieDialectRecord>? others)
    {
        others = null;
        if (e == null) return null;
        var entries = e.Dialects ?? new();
        OssieDialectExpression? used = dialect != null ? entries.FirstOrDefault(d => string.Equals(d.Dialect, dialect, StringComparison.OrdinalIgnoreCase)) : null;
        string? chosen = used?.Expression;
        if (chosen == null)
        {
            chosen = e.Sql ?? entries.FirstOrDefault(d => string.Equals(d.Dialect, OssieSpec.PortableDialect, StringComparison.OrdinalIgnoreCase))?.Expression;
            if (chosen != null) used = entries.FirstOrDefault(d => string.Equals(d.Dialect, OssieSpec.PortableDialect, StringComparison.OrdinalIgnoreCase));
        }
        if (chosen == null && entries.Count > 0) chosen = entries[0].Expression; // keep that entry too: its dialect isn't ours
        var list = entries.Where(d => !ReferenceEquals(d, used))
            .Select(d => new SV.OssieDialectRecord { Dialect = d.Dialect, Expression = d.Expression }).ToList();
        if (used != null && used.Dialect != OssieSpec.PortableDialect && e.Sql != null && e.Sql != chosen)
            list.Add(new SV.OssieDialectRecord { Dialect = OssieSpec.PortableDialect, Expression = e.Sql });
        others = list.Count > 0 ? list : null;
        return chosen;
    }

    private static SV.OssieInterop? Interop(List<SV.OssieExtensionRecord> ext, List<SV.OssieDialectRecord>? dialects, string? ai, string? scope)
    {
        if (ext.Count == 0 && dialects == null && ai == null && scope == null) return null;
        return new SV.OssieInterop
        {
            Extensions = ext.Count > 0 ? ext : null,
            Dialects = dialects,
            AiContextJson = ai,
            Scope = scope,
        };
    }

    private static bool IsEmpty(SV.OssieInterop o) =>
        o.Extensions == null && o.Dialects == null && o.Scope == null && o.AiContextJson == null && o.DatasetName == null &&
        o.UniqueKeys == null && o.FieldExtensions == null && o.ModelExtensions == null && o.ModelAiContextJson == null;

    private static string OriginalName(string name, string? original) =>
        original != null && name.StartsWith(SanitizeName(original), StringComparison.OrdinalIgnoreCase) ? original : name;

    // ================================================================== ai_context & extensions

    private static JsonNode? BuildAiContext(List<string>? synonyms, string? instructions, string? restJson)
    {
        var rest = restJson != null ? ParseJson(restJson) : null;
        var syn = synonyms?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var hasMapped = syn?.Count > 0 || instructions != null;
        if (!hasMapped) return rest?.DeepClone();
        JsonObject obj;
        if (rest is JsonObject ro) obj = (JsonObject)ro.DeepClone();
        else
        {
            obj = new JsonObject();
            if (rest is JsonValue rv && rv.GetValueKind() == JsonValueKind.String && instructions == null) instructions = rv.GetValue<string>();
        }
        var ordered = new JsonObject();
        if (instructions != null) ordered["instructions"] = instructions;
        if (syn?.Count > 0) ordered["synonyms"] = ToArray(syn);
        foreach (var (k, v) in obj) if (!ordered.ContainsKey(k)) ordered[k] = v?.DeepClone();
        return ordered;
    }

    private static void ReadAiContext(JsonNode? ai, bool mapInstructions, out List<string> synonyms, out string? instructions, out string? restJson)
    {
        synonyms = new List<string>();
        instructions = null;
        restJson = null;
        if (ai == null) return;
        if (ai is not JsonObject obj)
        {
            restJson = ai.ToJsonString();
            return;
        }
        var rest = new JsonObject();
        foreach (var (k, v) in obj)
        {
            if (k == "synonyms" && v is JsonArray arr && arr.All(x => x is JsonValue xv && xv.GetValueKind() == JsonValueKind.String))
                synonyms.AddRange(arr.Select(x => x!.GetValue<string>()));
            else if (mapInstructions && k == "instructions" && v is JsonValue iv && iv.GetValueKind() == JsonValueKind.String)
                instructions = iv.GetValue<string>();
            else rest[k] = v?.DeepClone();
        }
        if (rest.Count > 0) restJson = rest.ToJsonString();
    }

    private static List<OssieExtension>? BuildExtensions(JsonObject? vp, IEnumerable<SV.OssieExtensionRecord>? foreign)
    {
        var list = new List<OssieExtension>();
        if (vp != null && vp.Count > 0) list.Add(new OssieExtension { VendorName = OssieSpec.Vendor, Data = vp });
        foreach (var f in foreign ?? Enumerable.Empty<SV.OssieExtensionRecord>())
        {
            if (string.Equals(f.VendorName, OssieSpec.Vendor, StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new OssieExtension { VendorName = f.VendorName, Data = ParseJson(f.DataJson) as JsonObject ?? new JsonObject() });
        }
        return list.Count > 0 ? list : null;
    }

    private static List<SV.OssieExtensionRecord> SplitExtensions(List<OssieExtension>? exts, out JsonObject? vp)
    {
        vp = null;
        var foreign = new List<SV.OssieExtensionRecord>();
        foreach (var e in exts ?? new())
        {
            if (string.Equals(e.VendorName, OssieSpec.Vendor, StringComparison.OrdinalIgnoreCase))
            {
                if (e.Data == null) continue;
                if (vp == null) vp = e.Data;
                else foreach (var (k, v) in e.Data) if (!vp.ContainsKey(k)) vp[k] = v?.DeepClone();
            }
            else foreign.Add(new SV.OssieExtensionRecord { VendorName = e.VendorName, DataJson = (e.Data ?? new JsonObject()).ToJsonString() });
        }
        return foreign;
    }

    private static JsonObject VpData(List<OssieExtension>? exts)
    {
        var e = exts?.FirstOrDefault(x => x.VendorName == OssieSpec.Vendor);
        if (e != null) return e.Data;
        throw new InvalidOperationException("dataset has no ValuePulse extension");
    }

    private static List<SV.OssieExtensionRecord> Dedup(IEnumerable<SV.OssieExtensionRecord> records) =>
        records.GroupBy(r => r.VendorName + "\u0001" + r.DataJson).Select(g => g.First()).ToList();

    private static JsonObject RelationshipToJson(SV.Relationship r)
    {
        var o = new JsonObject();
        Put(o, "name", r.Name);
        Put(o, "target_table_id", r.TargetTableId);
        Put(o, "join_expression", r.JoinExpression);
        Put(o, "confidence", r.Confidence);
        Put(o, "description", r.Description);
        if (r.OverlapScore != 0 && double.IsFinite(r.OverlapScore)) o["overlap_score"] = r.OverlapScore;
        Put(o, "cardinality", r.Cardinality);
        if (r.Ossie?.Extensions?.Count > 0)
            o["nonportable_extensions"] = new JsonArray(r.Ossie.Extensions.Select(x => (JsonNode)new JsonObject { ["vendor_name"] = x.VendorName, ["data"] = ParseJson(x.DataJson) }).ToArray());
        return o;
    }

    private static SV.Relationship? RelationshipFromJson(JsonNode? n)
    {
        if (n is not JsonObject o) return null;
        var r = new SV.Relationship
        {
            Name = Str(o, "name")!,
            TargetTableId = Str(o, "target_table_id")!,
            JoinExpression = Str(o, "join_expression")!,
            Confidence = Str(o, "confidence")!,
            Description = Str(o, "description")!,
            OverlapScore = Double(o, "overlap_score") ?? 0,
            Cardinality = Str(o, "cardinality")!,
        };
        if (o["nonportable_extensions"] is JsonArray ext)
            r.Ossie = new SV.OssieInterop
            {
                Extensions = ext.OfType<JsonObject>().Select(x => new SV.OssieExtensionRecord { VendorName = Str(x, "vendor_name") ?? "", DataJson = x["data"]?.ToJsonString() ?? "{}" }).ToList(),
            };
        return r;
    }

    // ================================================================== small helpers

    internal static string? NormalizeKey(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        id = id.Trim();
        return id.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? id[6..] : id;
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    internal static string LastPart(string s)
    {
        var parts = Regex.Split(s.Trim(), @"\.(?=(?:[^""`]*[""`][^""`]*[""`])*[^""`]*$)");
        return Unquote(parts[^1]);
    }

    private static string Unquote(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Trim();
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '`' && s[^1] == '`') || (s[0] == '[' && s[^1] == ']')))
            return s[1..^1];
        return s;
    }

    private static string? UnquotedIdent(string? expr)
    {
        if (string.IsNullOrWhiteSpace(expr)) return null;
        var m = Regex.Match(expr.Trim(), @"^(""([^""]|"""")+""|`[^`]+`|\[[^\]]+\])$");
        return m.Success ? Unquote(expr.Trim()).Replace("\"\"", "\"") : null;
    }

    private static string QuoteAnsi(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    internal static string SanitizeName(string? s)
    {
        var n = Regex.Replace((s ?? "").Trim(), @"[^A-Za-z0-9_]+", "_").Trim('_');
        if (n.Length == 0) n = "unnamed";
        if (char.IsDigit(n[0])) n = "_" + n;
        return n;
    }

    private static string Unique(string name, HashSet<string> used)
    {
        var candidate = name;
        for (var i = 2; !used.Add(candidate); i++) candidate = $"{name}_{i}";
        return candidate;
    }

    /// <summary>Some stored expressions are JSON wrappers ({"sql": "..."}); unwrap them like the semantics endpoint does.</summary>
    internal static string? CleanExpression(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = raw.Trim();
        if (t.StartsWith('{') && t.EndsWith('}'))
        {
            try
            {
                using var doc = JsonDocument.Parse(t);
                foreach (var key in new[] { "value", "sql", "expression", "text" })
                    if (doc.RootElement.TryGetProperty(key, out var v)) return v.ToString();
            }
            catch (JsonException) { }
        }
        return t;
    }

    private static string? NormalizeCardinality(string? c)
    {
        if (string.IsNullOrWhiteSpace(c)) return null;
        var k = c.Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
        return k switch
        {
            "manytoone" or "n:1" or "m:1" => "ManyToOne",
            "onetomany" or "1:n" or "1:m" => "OneToMany",
            "onetoone" or "1:1" => "OneToOne",
            _ => null,
        };
    }

    private static string? DefaultAggregation(string? suggested)
    {
        if (string.IsNullOrWhiteSpace(suggested)) return null;
        var k = suggested.Trim().ToLowerInvariant().Replace(" ", "_").Replace("(", "").Replace(")", "");
        return k switch
        {
            "sum" or "avg" or "min" or "max" or "count" or "median" or "stddev" or "variance" => k,
            "average" or "mean" => "avg",
            "count_distinct" or "distinct_count" or "countdistinct" => "count_distinct",
            "none" => "none",
            _ => null,
        };
    }

    private static string ShortHash(string? text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text ?? "")))[..12].ToLowerInvariant();

    private static void Put(JsonObject o, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) o[key] = value;
    }

    private static JsonArray ToArray(IEnumerable<string> items) => new(items.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());

    private static JsonNode? ParseJson(string json)
    {
        try { return JsonNode.Parse(json); } catch (JsonException) { return null; }
    }

    private static string? Str(JsonObject? o, string key) =>
        o != null && o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : null;

    private static bool? Bool(JsonObject? o, string key) =>
        o != null && o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? jv.GetValue<bool>() : null;

    private static double? Double(JsonObject? o, string key) =>
        o != null && o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number ? jv.GetValue<double>() : null;

    private static List<string>? StrList(JsonObject? o, string key) =>
        o != null && o.TryGetPropertyValue(key, out var v) && v is JsonArray a
            ? a.Where(x => x is JsonValue xv && xv.GetValueKind() == JsonValueKind.String).Select(x => x!.GetValue<string>()).ToList()
            : null;

    private static T? Deserialize<T>(JsonNode? n) where T : class
    {
        if (n == null) return null;
        try { return n.Deserialize<T>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
        catch (JsonException) { return null; }
    }

    private static bool SameSet(List<string> a, List<string> b) =>
        a.Count == b.Count && a.All(x => b.Contains(x, StringComparer.OrdinalIgnoreCase));
}
