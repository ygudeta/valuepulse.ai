using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.DialectRules;

public static class SemanticModelMapper
{
    /// <summary>Every known column name of a view's table: physical columns, table columns, physical dimensions and the
    /// scoped graph metadata. Used to repair column names the AI wrote as single-quoted text.</summary>
    /// <summary>Does graph metadata describe this view's table? View table IDs come as a bare key ("abc"),
    /// a full id ("Table/abc") or a name, so all three forms are compared.</summary>
    public static bool IsTable(TableEmbeddingDto m, string? tableId)
    {
        var t = m?.TableVertex;
        if (t == null || string.IsNullOrEmpty(tableId)) return false;
        return t.Id == tableId || t.Key == tableId || t.Name == tableId
               || tableId.EndsWith("/" + t.Key) || (t.Id ?? "").EndsWith("/" + tableId);
    }

    /// <summary>
    /// What warehouse catalogs say about the tables in scope (the synced description and tags, each note already starting
    /// "From source (platform, synced date)"), as a block for an answer prompt; empty when no table has one.
    /// </summary>
    public static string SourceDetailsBlock(List<TableEmbeddingDto>? scopedMetadata)
    {
        var notes = (scopedMetadata ?? new List<TableEmbeddingDto>())
            .Where(m => !string.IsNullOrWhiteSpace(m?.TableVertex?.SourceNote))
            .Select(m => $"  - table: \"{Sanitize(m.TableVertex.Name)}\"\n    source_details: \"{Sanitize(m.TableVertex.SourceNote!, 400)}\"")
            .Distinct().ToList();
        if (notes.Count == 0) return "";
        return "\n# Source details from the warehouse catalog. When you quote them, say they are \"From source\".\nsource_details:\n" + string.Join("\n", notes) + "\n";
    }

    /// <summary>The graph's current column records for a view's table (a saved view keeps a copy from when it was built,
    /// which lacks later descriptions, certifications and value dictionaries).</summary>
    private static Dictionary<string, ColumnVertex> LiveColumns(SemanticViewVertex view, List<TableEmbeddingDto>? scopedMetadata)
    {
        var map = new Dictionary<string, ColumnVertex>(StringComparer.OrdinalIgnoreCase);
        var physical = scopedMetadata?.FirstOrDefault(m => IsTable(m, view.TableId));
        foreach (var c in (physical?.ColumnsWithProfiles?.Select(x => x.Column) ?? Enumerable.Empty<ColumnVertex>())
                     .Concat(physical?.ColumnVertices ?? new List<ColumnVertex>()))
            if (c?.Name != null && !map.ContainsKey(c.Name)) map[c.Name] = c;
        return map;
    }

    /// <summary>
    /// One physical column for the SQL prompt: name, type, unit, what it means (marked certified when a person wrote it)
    /// and, for categorical columns, every stored value with its row count and meaning. Values are what the data really
    /// holds, so filters can use them exactly ('B', not 'default').
    /// </summary>
    public enum ContextLayout { Classic, ProfileFirst, Lean, ProfileDimensionsMeasures }

    /// <summary>Default order of each table's sections for callers that do not choose one (dashboards, analysis tools).
    /// PulseIQ SQL generation passes Lean explicitly: Lean (profile, joins, measures; no derived dimensions) won the
    /// ContextLift re-test 2 for single-question SQL (+2.9 over profile-first, +1.3 over classic, lowest cost).</summary>
    public static ContextLayout Layout { get; set; } = ContextLayout.Classic;

    /// <summary>Experiments only (ContextLift control arm): false = physical columns as name and type, as before value
    /// dictionaries and descriptions were added.</summary>
    public static bool IncludeColumnDetail { get; set; } = true;

    /// <summary>Structured columns (label, unit, observed, values, rule, points to) instead of a free-text sentence.
    /// Experiment switch until the ContextLift re-test decides.</summary>
    public static bool StructuredColumns { get; set; } = false;

    internal static void AppendPhysicalColumn(StringBuilder sb, ColumnVertex col, IReadOnlyList<string>? pointsTo = null)
    {
        if (StructuredColumns && IncludeColumnDetail)
        {
            AppendStructuredColumn(sb, col, pointsTo);
            return;
        }
        if (!IncludeColumnDetail)
        {
            sb.AppendLine($"      - {col.Name} ({col.DataType})");
            return;
        }
        var line = new StringBuilder($"      - {col.Name} ({col.DataType})");
        if (!string.IsNullOrWhiteSpace(col.Classification?.Unit)) line.Append($" [unit: {col.Classification!.Unit}]");
        var desc = col.Description ?? col.SemanticProfile?.Description;
        if (!string.IsNullOrWhiteSpace(desc))
        {
            var certified = col.Stewardship?.DescriptionBy == "person";
            // a person's description is kept nearly whole (it often explains every code); AI drafts stay short
            line.Append($": {Clip(desc, certified ? 500 : 220)}{(certified ? " (confirmed by a person)" : "")}");
        }
        sb.AppendLine(line.ToString());
        var observed = ValuePulse.Backend.Connectors.AI.SemanticDiscoveryAgent.ObservedLine(col);
        if (observed != null) sb.AppendLine($"        observed: {observed}");
        if (col.Values is { Count: > 0 } values)
        {
            var parts = values.Select(v =>
            {
                var text = $"'{(v.Value ?? "").Replace("'", "''")}' ({v.Count:N0})";
                if (!string.IsNullOrWhiteSpace(v.Meaning)) text += $" = {Clip(v.Meaning, 80)}{(v.MeaningBy == "person" ? " (confirmed by a person)" : "")}";
                return text;
            });
            sb.AppendLine($"        values: {string.Join("; ", parts)}");
        }
    }

    /// <summary>
    /// BIRD-style column: short label (or the person-confirmed description), unit, observed facts, values with meanings,
    /// the rule of use, and what the column points to through joins.
    /// </summary>
    private static void AppendStructuredColumn(StringBuilder sb, ColumnVertex col, IReadOnlyList<string>? pointsTo)
    {
        var line = new StringBuilder($"      - {col.Name} ({col.DataType})");
        var personDesc = col.Stewardship?.DescriptionBy == "person" ? col.Description : null;
        if (!string.IsNullOrWhiteSpace(personDesc)) line.Append($" · {Clip(personDesc, 500)} (confirmed by a person)");
        else
        {
            var label = col.Facts?.Label ?? col.SemanticProfile?.DisplayName ?? col.Description;
            if (!string.IsNullOrWhiteSpace(label)) line.Append($" · {Clip(label, 80)}");
        }
        if (!string.IsNullOrWhiteSpace(col.Classification?.Unit)) line.Append($" [unit: {col.Classification!.Unit}]");
        sb.AppendLine(line.ToString());
        var observed = ValuePulse.Backend.Connectors.AI.SemanticDiscoveryAgent.ObservedLine(col);
        if (observed != null) sb.AppendLine($"        observed: {observed}");
        if (col.Values is { Count: > 0 } values)
            sb.AppendLine("        values: " + string.Join("; ", values.Select(v =>
                $"'{(v.Value ?? "").Replace("'", "''")}' ({v.Count:N0})" +
                (string.IsNullOrWhiteSpace(v.Meaning) ? "" : $" = {Clip(v.Meaning, 80)}{(v.MeaningBy == "person" ? " (confirmed by a person)" : "")}"))));
        if (!string.IsNullOrWhiteSpace(col.Facts?.Rule))
            sb.AppendLine($"        rule: {Clip(col.Facts!.Rule!, 200)}{(col.Facts.By == "person" ? " (confirmed by a person)" : "")}");
        if (pointsTo is { Count: > 0 })
            sb.AppendLine($"        points to: {string.Join("; ", pointsTo)}");
    }

    private static readonly System.Text.RegularExpressions.Regex JoinPair = new(
        @"([\w\.\[\]""`]+)\.([\[""`]?\w+[\]""`]?)\s*=\s*([\w\.\[\]""`]+)\.([\[""`]?\w+[\]""`]?)",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string Bare(string s) => s.Trim('[', ']', '"', '`').Split('.').Last().Trim('[', ']', '"', '`');

    /// <summary>
    /// Join facts for one table: for each join, which column of this table it uses, the other table and column, and the
    /// cardinality derived from observed keys (a side is "one" when its join column has as many distinct values as
    /// non-empty rows). Unknown when either side is unprofiled.
    /// </summary>
    internal static List<(string Column, string OtherTable, string OtherColumn, string? Cardinality)> JoinFacts(
        SemanticViewVertex view, List<TableEmbeddingDto>? scopedMetadata)
    {
        var result = new List<(string, string, string, string?)>();
        var me = scopedMetadata?.FirstOrDefault(m => IsTable(m, view.TableId));
        var myName = me?.TableVertex?.Name;
        foreach (var rel in view.Relationships ?? new())
        {
            var m = JoinPair.Matches(rel.JoinExpression ?? "").LastOrDefault();
            if (m == null) continue;
            string lt = Bare(m.Groups[1].Value), lc = Bare(m.Groups[2].Value), rt = Bare(m.Groups[3].Value), rc = Bare(m.Groups[4].Value);
            var leftIsMe = myName != null && string.Equals(lt, myName, StringComparison.OrdinalIgnoreCase);
            var (myCol, otherTable, otherCol) = leftIsMe ? (lc, rt, rc) : (rc, lt, lc);
            var other = scopedMetadata?.FirstOrDefault(x => string.Equals(x.TableVertex?.Name, otherTable, StringComparison.OrdinalIgnoreCase))
                        ?? scopedMetadata?.FirstOrDefault(x => IsTable(x, rel.TargetTableId));
            bool? Unique(TableEmbeddingDto? t, string column)
            {
                var c = (t?.ColumnsWithProfiles?.Select(x => x.Column) ?? Enumerable.Empty<ColumnVertex>())
                        .Concat(t?.ColumnVertices ?? new List<ColumnVertex>())
                        .FirstOrDefault(x => string.Equals(x?.Name, column, StringComparison.OrdinalIgnoreCase));
                var p = c?.DataProfile;
                if (p?.Distinct == null || p.NonNull is null or 0) return c?.IsPrimaryKey == true ? true : null;
                return p.Distinct >= p.NonNull;
            }
            var mine = Unique(me, myCol); var theirs = Unique(other, otherCol);
            string? card = rel.Cardinality;
            if (card == null && mine != null && theirs != null)
                card = (mine.Value, theirs.Value) switch
                {
                    (true, true) => "one_to_one", (true, false) => "one_to_many",
                    (false, true) => "many_to_one", _ => "many_to_many",
                };
            result.Add((myCol, otherTable, otherCol, card));
        }
        return result;
    }

    internal static string PointsToText(string otherTable, string otherColumn, string? card) => card switch
    {
        "one_to_many" => $"one row here → many {otherTable} rows (join {otherTable}.{otherColumn}; aggregate before joining to avoid double counting)",
        "many_to_one" => $"many rows here → one {otherTable} row (join {otherTable}.{otherColumn})",
        "one_to_one" => $"one {otherTable} row (join {otherTable}.{otherColumn})",
        "many_to_many" => $"many-to-many with {otherTable} (join {otherTable}.{otherColumn}; rows multiply)",
        _ => $"{otherTable}.{otherColumn}",
    };

    private static string Clip(string s, int max)
    {
        var t = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return t.Length <= max ? t : t[..max].TrimEnd() + "...";
    }

    public static List<string> ColumnNamesOf(SemanticViewVertex view, List<TableEmbeddingDto>? scopedMetadata = null)
    {
        var names = new List<string>();
        if (view == null) return names;
        if (view.Columns != null) names.AddRange(view.Columns.Where(c => c != null).Select(c => c.Name));
        if (view.TableColumns != null) names.AddRange(view.TableColumns.Select(c => c.Name));
        if (view.Dimensions != null) names.AddRange(view.Dimensions.Where(d => d.DerivationType == "Physical" || string.Equals(d.Name, d.Expression, StringComparison.OrdinalIgnoreCase)).Select(d => d.Name));
        var physical = scopedMetadata?.FirstOrDefault(m => IsTable(m, view.TableId));
        if (physical?.ColumnVertices != null) names.AddRange(physical.ColumnVertices.Select(c => c.Name));
        if (physical?.ColumnsWithProfiles != null) names.AddRange(physical.ColumnsWithProfiles.Where(c => c.Column != null).Select(c => c.Column.Name));
        return names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }


    public static string ToSemanticModel(List<TableEmbeddingDto> tables)
    {
        var sb = new StringBuilder();

        foreach (var dto in tables)
        {
            var table = dto.TableVertex;
            var stats = dto.TableStatsVertex;

            sb.AppendLine("=".PadLeft(80, '='));
            sb.AppendLine($"Table: {table.Name}");
            if (!string.IsNullOrEmpty(table.FullName))
                sb.AppendLine($"FullName: {table.FullName}");
            if (!string.IsNullOrEmpty(table.Summary))
                sb.AppendLine($"Summary: {table.Summary}");
            if (!string.IsNullOrEmpty(table.SourceNote))
                sb.AppendLine($"Source details (say they are From source when you quote them): {table.SourceNote}");

            if (stats != null)
            {
                if (stats.LiveRowCount.HasValue)
                    sb.AppendLine($"RowCount: ~{stats.LiveRowCount.Value:N0}");
                if (stats.LastActivityTimestamp.HasValue)
                    sb.AppendLine($"LastModified: {stats.LastActivityTimestamp.Value:u}");
            }

            sb.AppendLine();
            sb.AppendLine("--- Columns ---");

            // *** THE CORE CHANGE IS HERE: Iterating over ColumnsWithProfiles ***
            foreach (var colWithProfile in dto.ColumnsWithProfiles.OrderBy(c => c.Column.OrdinalPosition))
            {
                var col = colWithProfile.Column;
                var profile = colWithProfile.Profile;

                var roles = new List<string>();
                if (col.IsPrimaryKey) roles.Add("PK");
                if (col.IsForeignKey) roles.Add($"FK -> {col.ReferencedTable}");
                if (!string.IsNullOrEmpty(col.BusinessRole)) roles.Add($"Role: {col.BusinessRole}");
                if (!string.IsNullOrEmpty(col.Sensitivity)) roles.Add($"Sensitivity: {col.Sensitivity}");

                var roleText = roles.Count > 0 ? $" [{string.Join(", ", roles)}]" : "";

                sb.AppendLine($"- {col.Name} ({col.DataType}){roleText}");

                if (!string.IsNullOrEmpty(col.BusinessMeaning))
                    sb.AppendLine($"    Meaning: {col.BusinessMeaning}");


                if (profile != null)
                {
                    sb.AppendLine($"    Profile:");
                    if (profile.NullPercentage.HasValue)
                    {
                        // Phrased semantically for the LLM to understand data quality
                        sb.AppendLine($"      - Completeness: {100 - profile.NullPercentage.Value:F1}% non-null ({profile.NullPercentage.Value:F1}% null)");
                    }
                    if (profile.DistinctCount.HasValue)
                    {
                        sb.AppendLine($"      - Cardinality: {profile.DistinctCount:N0} distinct values");
                    }
                    if (!string.IsNullOrEmpty(profile.MinValue) && !string.IsNullOrEmpty(profile.MaxValue))
                    {
                        sb.AppendLine($"      - Value Range: [{profile.MinValue}] to [{profile.MaxValue}]");
                    }
                    if (profile.AverageValue.HasValue)
                    {
                        sb.AppendLine($"      - Average (numeric): {profile.AverageValue.Value:F2}");
                    }
                }

            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static string ToSemanticModelRich(List<TableEmbeddingDto> tables)
    {
        var sb = new StringBuilder();

        foreach (var dto in tables)
        {
            var table = dto.TableVertex;
            var stats = dto.TableStatsVertex;

            sb.AppendLine(new string('=', 80));
            sb.AppendLine($"Table: {table.Name}");
            sb.AppendLine($"Database: {table.DataBaseName}");
            if (!string.IsNullOrEmpty(table.SchemaName))
                sb.AppendLine($"Schema: {table.SchemaName}");
            if (!string.IsNullOrEmpty(table.FullName))
                sb.AppendLine($"Full Name: {table.FullName}");
            if (!string.IsNullOrEmpty(table.Summary))
                sb.AppendLine($"Summary: {table.Summary}");
            if (!string.IsNullOrEmpty(table.SourceNote))
                sb.AppendLine($"Source details (say they are From source when you quote them): {table.SourceNote}");

            sb.AppendLine($"Row Count: {table.RowCount:N0}");

            if (stats != null)
            {
                if (stats.TableSizeInBytes.HasValue)
                    sb.AppendLine($"Estimated Size: {stats.TableSizeInBytes.Value / 1024.0 / 1024.0:F2} MB");
                if (stats.EstimatedRowCount.HasValue)
                    sb.AppendLine($"Estimated Rows: {stats.EstimatedRowCount.Value:N0}");
                if (stats.LastActivityTimestamp.HasValue)
                    sb.AppendLine($"Last Activity: {stats.LastActivityTimestamp.Value:u} - {stats.LastActivityDescription}");
            }

            sb.AppendLine();
            sb.AppendLine("Columns:");
            foreach (var colWithProfile in dto.ColumnsWithProfiles.OrderBy(c => c.Column.OrdinalPosition))
            {
                var col = colWithProfile.Column;
                var profile = colWithProfile.Profile;

                var roles = new List<string>();
                if (col.IsPrimaryKey) roles.Add("Primary Key");
                if (col.IsForeignKey) roles.Add($"Foreign Key → {col.ReferencedTable}({col.ReferencedColumn})");
                if (!string.IsNullOrEmpty(col.BusinessRole)) roles.Add($"Business Role: {col.BusinessRole}");
                if (!string.IsNullOrEmpty(col.BusinessMeaning)) roles.Add($"Business Meaning: {col.BusinessMeaning}");
                if (!string.IsNullOrEmpty(col.Sensitivity)) roles.Add($"Sensitivity: {col.Sensitivity}");
                if (col.Classification != null)
                    roles.Add($"Classification: {JsonSerializer.Serialize(col.Classification)}");

                var roleText = roles.Count > 0 ? $" [{string.Join(", ", roles)}]" : "";
                sb.AppendLine($"- {col.Name} ({col.DataType}){roleText}");

                if (!string.IsNullOrEmpty(col.BusinessMeaning))
                    sb.AppendLine($"    Meaning: {col.BusinessMeaning}");

                if (!string.IsNullOrEmpty(col.Description))
                    sb.AppendLine($"    Description: {col.Description}");

                // --- Infer column role ---
                var inferredRole = InferColumnRole(col, profile);
                sb.AppendLine($"    Inferred Role: {inferredRole}");

                // --- Add profile info if available ---
                if (profile != null)
                {
                    sb.AppendLine("    Profile:");

                    if (profile.NullCount.HasValue || profile.NullPercentage.HasValue)
                        sb.AppendLine($"      Nulls: {profile.NullCount ?? 0} ({profile.NullPercentage?.ToString("0.##") ?? "0"}%)");

                    if (profile.DistinctCount.HasValue || profile.Cardinality.HasValue)
                        sb.AppendLine($"      Distinct / Cardinality: {profile.DistinctCount ?? 0} ({profile.Cardinality?.ToString("0.##") ?? "0"})");

                    if (!string.IsNullOrEmpty(profile.MinValue) || !string.IsNullOrEmpty(profile.MaxValue) || profile.AverageValue.HasValue)
                        sb.AppendLine($"      Range / Avg: {profile.MinValue ?? "-"} → {profile.MaxValue ?? "-"} (Avg: {profile.AverageValue?.ToString("0.##") ?? "-"})");

                    if (profile.StdDev.HasValue)
                        sb.AppendLine($"      StdDev: {profile.StdDev?.ToString("0.##")}");

                    if (!string.IsNullOrEmpty(profile.P25_Value) || !string.IsNullOrEmpty(profile.P50_Value) || !string.IsNullOrEmpty(profile.P75_Value))
                        sb.AppendLine($"      Percentiles: 25%={profile.P25_Value ?? "-"}, 50%={profile.P50_Value ?? "-"}, 75%={profile.P75_Value ?? "-"}");

                    if (profile.AvgLength.HasValue || profile.MinLength.HasValue || profile.MaxLength.HasValue)
                        sb.AppendLine($"      Text Length: Avg={profile.AvgLength?.ToString("0.##") ?? "-"}, Min={profile.MinLength ?? 0}, Max={profile.MaxLength ?? 0}");

                    if (!string.IsNullOrEmpty(profile.FrequentValuesJson))
                        sb.AppendLine($"      Top Values: {profile.FrequentValuesJson}");

                    // Add qualitative summary
                    var summary = BuildProfileSummary(profile);
                    if (!string.IsNullOrEmpty(summary))
                        sb.AppendLine($"      Summary: {summary}");
                }
            }

            // --- Foreign key relationships ---
            var foreignKeys = dto.ColumnVertices?.Where(c => c.IsForeignKey).ToList() ?? new List<ColumnVertex>();
            if (foreignKeys.Any())
            {
                sb.AppendLine();
                sb.AppendLine("Relationships:");
                foreach (var fk in foreignKeys)
                    sb.AppendLine($"- References: {fk.ReferencedTable} on {table.Name}.{fk.Name} = {fk.ReferencedTable}.{fk.ReferencedColumn}");
            }

            // --- Table profiling summary ---
            var totalNulls = dto.ColumnsWithProfiles.Sum(c => c.Profile?.NullCount ?? 0);
            var avgCardinality = dto.ColumnsWithProfiles.Any()
                ? dto.ColumnsWithProfiles.Average(c => c.Profile?.Cardinality ?? 0)
                : 0;
            sb.AppendLine();
            sb.AppendLine($"Profile Summary: {dto.ColumnsWithProfiles.Count} columns, {totalNulls:N0} nulls total, average cardinality {avgCardinality:0.##}");
            sb.AppendLine();
            sb.AppendLine("Guidance for AI: Use profiling and inferred roles to propose realistic KPIs and charts. Avoid metrics on identifiers or high-text columns. Prefer numeric measures with high variation and dimensions with low cardinality.");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    


    public static string ToSemanticModelYaml(
         List<SemanticViewWithProfilesDto> viewsWithProfiles,
         List<DatasetReference> datasets = null,
         string dialect = null,
         List<TableEmbeddingDto> scopedMetadata = null,
         List<string> primaryConceptTableIds = null,
         ContextLayout? layout = null,
         string? question = null)
    {
        // per task: PulseIQ SQL asks for Lean with the question (only the measures it needs); everything else gets the
        // full Classic layout unless the experiment default says otherwise
        var Layout = layout ?? SemanticModelMapper.Layout;
        var questionTerms = question == null ? null : MeasureMatcher.Terms(question);
        if (viewsWithProfiles == null || !viewsWithProfiles.Any()) return "# No semantic models available.";

        var quotedNameLookup = (dialect != null && scopedMetadata != null)
            ? SqlIdentifierHelper.BuildQuotedNameLookup(scopedMetadata, dialect)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var sb = new StringBuilder();

        var joinPathBlock = BuildRecommendedJoinPath(viewsWithProfiles, primaryConceptTableIds);
        if (!string.IsNullOrWhiteSpace(joinPathBlock))
        {
            sb.AppendLine(joinPathBlock);
            sb.AppendLine();
        }

        sb.AppendLine("semantic_models:");

        foreach (var item in viewsWithProfiles)
        {
            var view = item.View;
            var viewColumns = ColumnNamesOf(view, scopedMetadata);
            var profiles = item.Profiles ?? new List<ColumnProfileSnapshotVertex>();
            var profileLookup = profiles.ToDictionary(p => p.ColumnName, p => p, StringComparer.OrdinalIgnoreCase);

            // --- 1. RESOLVE IDENTITY ---
            string friendlyName = view.Provenance?.SourceTable ?? view.TableId;
            string typeHint = "Table";

            if (datasets != null)
            {
                var refData = datasets.FirstOrDefault(d => d.Id == view.TableId);
                if (refData != null)
                {
                    friendlyName = refData.Name;
                    typeHint = refData.Type == "virtual" ? "Virtual Query" : "Physical Table";
                }
            }

            var rawPhysicalName = view.Provenance?.SourceTable ?? view.TableId;
                var physicalName = ResolveQuotedTableName(rawPhysicalName, view.TableId, typeHint, dialect, quotedNameLookup, scopedMetadata);
            sb.AppendLine($"  - table_name: {physicalName}");
            sb.AppendLine($"    table_id: {view.TableId}");
            sb.AppendLine($"    name: \"{Sanitize(friendlyName)}\"");
            sb.AppendLine($"    type: {typeHint}");
            // what the warehouse catalog says about the table (description, tags), synced as-is: quoted as "From source"
            if (scopedMetadata?.FirstOrDefault(m => IsTable(m, view.TableId))?.TableVertex?.SourceNote is { Length: > 0 } sourceNote)
                sb.AppendLine($"    source_details: \"{Sanitize(sourceNote, 400)}\"  # from the warehouse catalog; say \"From source\" when you quote it");

            // --- 2. GRAIN ---
            if (!string.IsNullOrWhiteSpace(view.RowGranularity))
                sb.AppendLine($"    grain: \"{Sanitize(view.RowGranularity)}\"");

            var msb = new StringBuilder(); var dsb = new StringBuilder(); var psb = new StringBuilder(); var jsb = new StringBuilder();
            // --- 3. MEASURES ---
            if (view.Measures?.Any() == true)
            {
                msb.AppendLine("    measures:");
                foreach (var m in MeasureMatcher.Select(view.Measures.Where(x => x.IsValid), questionTerms))
                {
                    msb.AppendLine($"      - id: {m.Name}");
                    msb.AppendLine($"        expr: \"{SqlValue(QuotedColumnFixer.Fix(m.Expression, viewColumns, dialect))}\"");

                    if (typeHint.Contains("Virtual"))
                        msb.AppendLine($"        source_col: \"{SqlValue(m.Expression)}\"");

                    if (m.Synonyms != null && m.Synonyms.Any())
                        msb.AppendLine($"        synonyms: [{string.Join(", ", m.Synonyms)}]");

                    if (!string.IsNullOrWhiteSpace(m.BusinessSource))
                    {
                        // Defined by the business: the planner should prefer it and keep its name.
                        msb.AppendLine($"        business_metric: true");
                        msb.AppendLine($"        name: \"{Sanitize(m.Label ?? m.Name)}\"");
                        msb.AppendLine($"        defined_in: \"{Sanitize(m.BusinessSource)}\"");
                        if (!string.IsNullOrWhiteSpace(m.Description))
                            msb.AppendLine($"        meaning: \"{Sanitize(m.Description, 120)}\"");
                    }
                    else if (!string.IsNullOrWhiteSpace(m.Description))
                        msb.AppendLine($"        desc: \"{Sanitize(m.Description, 200)}\"");
                }
            }

            // --- 4. DIMENSIONS ---
            if (view.Dimensions?.Any() == true)
            {
                dsb.AppendLine("    dimensions:");
                foreach (var d in view.Dimensions)
                {
                    dsb.AppendLine($"      - id: {d.Name}");

                    bool isCalculated = !string.IsNullOrWhiteSpace(d.Expression) &&
                                        !string.Equals(d.Name, d.Expression, StringComparison.OrdinalIgnoreCase);

                    if (isCalculated)
                    {
                        dsb.AppendLine($"        type: derived");
                        dsb.AppendLine($"        logic: \"{SqlValue(QuotedColumnFixer.Fix(d.Expression, viewColumns, dialect))}\"");
                    }
                    else
                    {
                        dsb.AppendLine($"        type: physical");
                        dsb.AppendLine($"        column: \"{d.Name}\"");
                        var columnInSql = TryResolveColumnInSql(view.TableId, d.Name, scopedMetadata, dialect);
                        if (!string.IsNullOrWhiteSpace(columnInSql))
                            dsb.AppendLine($"        column_in_sql: \"{SqlValue(columnInSql)}\"");
                    }

                    if (d.Synonyms != null && d.Synonyms.Any())
                        dsb.AppendLine($"        synonyms: [{string.Join(", ", d.Synonyms)}]");

                    // Role Inference
                    profileLookup.TryGetValue(d.Name, out var p);
                    string role = InferUsageRole(d.DataType, d.IsTimeHierarchy, p);
                    dsb.AppendLine($"        role: {role}");

                    // Profile Statistics (Context for AI)
                    if (p != null)
                    {
                        string stats = BuildProfileSummary(p);
                        if (!string.IsNullOrWhiteSpace(stats))
                            dsb.AppendLine($"        stats: \"{stats}\"");

                        if (role == "SliceKey" && !string.IsNullOrEmpty(p.FrequentValuesJson))
                            dsb.AppendLine($"        samples: {ExtractTopValues(p.FrequentValuesJson)}");
                    }
                    else if (typeHint.Contains("Virtual"))
                    {
                        dsb.AppendLine($"        stats: \"pre-calculated\"");
                    }
                }
            }

            // --- 5. PHYSICAL COLUMNS ---
            if (view.Columns != null && view.Columns.Any())
            {
                psb.AppendLine(Layout == ContextLayout.Classic ? "    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)" : "    profile: # what each column holds (STRICT ALLOW-LIST of columns)");
                var live = LiveColumns(view, scopedMetadata);
                var joinFacts = StructuredColumns ? JoinFacts(view, scopedMetadata) : new();
                foreach (var col in view.Columns.OrderBy(c => c.Name))
                    AppendPhysicalColumn(psb, live.TryGetValue(col.Name ?? "", out var lc) ? lc : col,
                        joinFacts.Where(j => string.Equals(j.Column, col.Name, StringComparison.OrdinalIgnoreCase))
                                 .Select(j => PointsToText(j.OtherTable, j.OtherColumn, j.Cardinality)).ToList());
            }

            // --- 6. JOINS ---
            if (view.Relationships?.Any() == true)
            {
                jsb.AppendLine("    joins:");
                //foreach (var rel in view.Relationships)
                //{
                //    string strength = rel.OverlapScore > 0.9 ? "High" : "Weak";
                //    jsb.AppendLine($"      - target: {rel.TargetTableId} | on: \"{Sanitize(rel.JoinExpression)}\" | strength: {strength} | cardinality: {rel.Cardinality}");
                //}

                foreach (var rel in view.Relationships)
                {
                    jsb.AppendLine($"      - target_table: {rel.TargetTableId}");

                    // 1. Explicit Condition (Easier to copy-paste)
                    jsb.AppendLine($"        condition: \"{SqlValue(rel.JoinExpression)}\"");

                    // 2. Integrity Hint (Helps LLM decide INNER vs LEFT JOIN)
                    // High overlap (>90%) implies a Safe Join (INNER). Low overlap implies strict LEFT JOIN needed.
                    //string integrity = rel.OverlapScore > 0.95 ? "enforced" : "loose";
                    //jsb.AppendLine($"        integrity: {integrity}");

                    // 3. Cardinality (CRITICAL for Fan-Out checks)
                    // If your 'Relationship' object has this, USE IT. 
                    // If not, try to infer or default to "many_to_one" for standard dim lookups.
                    // stored cardinality, else derived from observed keys, else unknown (never assume many_to_one)
                    string card = rel.Cardinality
                                  ?? JoinFacts(new SemanticViewVertex { TableId = view.TableId, Relationships = new() { rel } }, scopedMetadata)
                                      .FirstOrDefault().Cardinality
                                  ?? "unknown";
                    jsb.AppendLine($"        cardinality: {card}");
                }
            }
            // layout: classic = measures, dimensions, columns, joins; profile-first = profile, measures, dimensions, joins;
            // lean = profile, joins, measures (derived dimensions are left out)
            switch (Layout)
            {
                case ContextLayout.ProfileFirst: sb.Append(psb).Append(msb).Append(dsb).Append(jsb); break;
                case ContextLayout.Lean: sb.Append(psb).Append(jsb).Append(msb); break;
                // certified descriptions + profile, then dimensions, measures (facts) and joins
                case ContextLayout.ProfileDimensionsMeasures: sb.Append(psb).Append(dsb).Append(msb).Append(jsb); break;
                default: sb.Append(msb).Append(dsb).Append(psb).Append(jsb); break;
            }
        }
        return sb.ToString();
    }

    private static string BuildRecommendedJoinPath(
        List<SemanticViewWithProfilesDto> viewsWithProfiles,
        List<string> primaryConceptTableIds)
    {
        if (primaryConceptTableIds == null || primaryConceptTableIds.Count < 2)
            return string.Empty;

        var primaries = primaryConceptTableIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (primaries.Count < 2) return string.Empty;

        var adjacency = new Dictionary<string, List<(string Target, string JoinExpr)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in viewsWithProfiles)
        {
            var view = item?.View;
            if (view?.TableId == null || view.Relationships == null) continue;

            if (!adjacency.ContainsKey(view.TableId))
                adjacency[view.TableId] = new List<(string, string)>();

            foreach (var rel in view.Relationships)
            {
                if (string.IsNullOrWhiteSpace(rel?.TargetTableId) || string.IsNullOrWhiteSpace(rel.JoinExpression))
                    continue;
                adjacency[view.TableId].Add((rel.TargetTableId, rel.JoinExpression));
            }
        }

        var edgeSet = new Dictionary<string, (string From, string To, string JoinExpr)>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < primaries.Count; i++)
        {
            for (int j = i + 1; j < primaries.Count; j++)
            {
                var path = BfsJoinPath(primaries[i], primaries[j], adjacency);
                if (path == null || path.Count == 0) continue;

                for (int k = 0; k < path.Count; k++)
                {
                    var (from, to, joinExpr) = path[k];
                    var key = $"{from}|{to}";
                    var reverseKey = $"{to}|{from}";
                    if (!edgeSet.ContainsKey(key) && !edgeSet.ContainsKey(reverseKey))
                        edgeSet[key] = (from, to, joinExpr);
                }
            }
        }

        if (edgeSet.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine("recommended_join_path:");
        foreach (var kvp in edgeSet)
        {
            sb.AppendLine($"  - \"{Sanitize(kvp.Value.JoinExpr)}\"");
        }
        return sb.ToString();
    }

    private static List<(string From, string To, string JoinExpr)> BfsJoinPath(
        string source,
        string target,
        Dictionary<string, List<(string Target, string JoinExpr)>> adjacency)
    {
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            return new List<(string, string, string)>();

        var queue = new Queue<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parent = new Dictionary<string, (string From, string JoinExpr)>(StringComparer.OrdinalIgnoreCase);

        queue.Enqueue(source);
        visited.Add(source);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (string.Equals(current, target, StringComparison.OrdinalIgnoreCase))
                return ReconstructPath(source, target, parent);

            if (!adjacency.TryGetValue(current, out var neighbors)) continue;

            foreach (var (next, joinExpr) in neighbors)
            {
                if (visited.Contains(next)) continue;
                visited.Add(next);
                parent[next] = (current, joinExpr);
                queue.Enqueue(next);
            }
        }

        return null;
    }

    private static List<(string From, string To, string JoinExpr)> ReconstructPath(
        string source,
        string target,
        Dictionary<string, (string From, string JoinExpr)> parent)
    {
        var path = new List<(string From, string To, string JoinExpr)>();
        var current = target;
        while (!string.Equals(current, source, StringComparison.OrdinalIgnoreCase))
        {
            if (!parent.TryGetValue(current, out var edge)) return new List<(string, string, string)>();
            path.Add((edge.From, current, edge.JoinExpr));
            current = edge.From;
        }
        path.Reverse();
        return path;
    }

    private static string InferUsageRole(string dataType, bool isTime, ColumnProfileSnapshotVertex p)
    {
        if (isTime || (dataType?.Contains("date", StringComparison.OrdinalIgnoreCase) ?? false)) return "TimeIndex";

        if (p == null)
        {
            if (dataType != null)
            {
                var dt = dataType.ToLowerInvariant();
                if (dt.Contains("string") || dt.Contains("text") || dt.Contains("char")) return "SliceKey";
                if (dt.Contains("int") || dt.Contains("decimal") || dt.Contains("float")) return "MeasureCandidate";
            }
            return "Dimension";
        }

        if (p.Cardinality > 0.95 && p.DistinctCount > 1000) return "Identifier";
        if (p.DistinctCount > 50) return "RichDimension";
        return "SliceKey";
    }
    /// <summary>
    /// Resolves a table name to its properly quoted form. For physical tables, prefers
    /// the lookup built from <see cref="TableEmbeddingDto"/> metadata, then
    /// <see cref="TableNameQuoter.Quote"/> (same as <c>SchemaScopingAgent.BuildScopedYaml</c>).
    /// For virtual/CTE tables, returns as-is.
    /// </summary>
    private static string ResolveQuotedTableName(
        string rawPhysicalName, string tableId, string typeHint,
        string? dialect, Dictionary<string, string> quotedNameLookup,
        List<TableEmbeddingDto>? scopedMetadata)
    {
        if (typeHint.Contains("Virtual") || string.IsNullOrWhiteSpace(dialect))
            return rawPhysicalName;

        string candidate;

        if (quotedNameLookup.TryGetValue(tableId, out var quoted))
            candidate = quoted;
        else if (quotedNameLookup.TryGetValue(rawPhysicalName, out quoted))
            candidate = quoted;
        else
            candidate = TableNameQuoter.Quote(rawPhysicalName, dialect!);

        // Oracle: never emit a bare, single-segment table name. If the resolved name lacks
        // an owner/schema prefix, look up the owning schema in the metadata and re-qualify it.
        if (string.Equals(dialect, "oracle", StringComparison.OrdinalIgnoreCase)
            && !candidate.Contains('.'))
        {
            var dto = scopedMetadata?.FirstOrDefault(t =>
                t.TableVertex != null && (
                    string.Equals(t.TableVertex.Key, tableId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.TableVertex.Id, tableId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.TableVertex.Name, tableId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.TableVertex.FullName, tableId, StringComparison.OrdinalIgnoreCase)));

            if (dto?.TableVertex != null && !string.IsNullOrWhiteSpace(dto.TableVertex.SchemaName))
                candidate = TableNameQuoter.Quote($"{dto.TableVertex.SchemaName}.{rawPhysicalName}", dialect!);
        }

        return candidate;
    }

    /// <summary>
    /// When scoped graph metadata includes physical columns, emit the exact SQL column token for the dialect
    /// (e.g. Snowflake uppercase unquoted vs quoted mixed-case).
    /// </summary>
    private static string TryResolveColumnInSql(
        string tableId,
        string dimensionName,
        List<TableEmbeddingDto> scopedMetadata,
        string dialect)
    {
        if (scopedMetadata == null || string.IsNullOrWhiteSpace(dialect) || string.IsNullOrWhiteSpace(dimensionName))
            return null;

        var dto = scopedMetadata.FirstOrDefault(t =>
            t.TableVertex != null && (
                string.Equals(t.TableVertex.Key, tableId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.TableVertex.Id, tableId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.TableVertex.Name, tableId, StringComparison.OrdinalIgnoreCase)));

        if (dto == null) return null;

        var col = dto.ColumnVertices?.FirstOrDefault(c =>
                      string.Equals(c.Name, dimensionName, StringComparison.OrdinalIgnoreCase))
                  ?? dto.ColumnsWithProfiles?
                      .Where(cwp => cwp.Column != null)
                      .Select(cwp => cwp.Column)
                      .FirstOrDefault(c => string.Equals(c.Name, dimensionName, StringComparison.OrdinalIgnoreCase));

        if (col == null) return null;

        return SqlIdentifierHelper.FormatColumnIdentifier(col.Name, dialect);
    }

    /// <summary>SQL text inside a double-quoted YAML value: escape backslashes and double quotes. Never swap " for ',
    /// which turns a quoted column ("Enrollment (K-12)") into a text literal, and never truncate.</summary>
    private static string SqlValue(string? sql) =>
        string.IsNullOrWhiteSpace(sql) ? "" : sql.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ").Trim();

    private static string Sanitize(string input, int maxLength = -1)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        string clean = input.Replace("\"", "'").Replace("\r", "").Replace("\n", " ").Trim();
        if (maxLength > 0 && clean.Length > maxLength) return clean.Substring(0, maxLength) + "...";
        return clean;
    }

    private static string ExtractTopValues(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var vals = doc.RootElement.EnumerateArray()
                                .Take(4)
                                .Select(x => x.TryGetProperty("Value", out var v) ? $"'{v}'" : "")
                                .Where(x => !string.IsNullOrWhiteSpace(x) && x != "''");
                return $"[{string.Join(", ", vals)}]";
            }
        }
        catch { }
        return "[]";
    }

    private static string BuildProfileSummary(ColumnProfileSnapshotVertex profile)
    {
        var parts = new List<string>();

        if (profile.NullPercentage.HasValue)
        {
            if (profile.NullPercentage > 50) parts.Add("mostly null");
            else if (profile.NullPercentage > 0) parts.Add("partially null");
            else parts.Add("fully populated");
        }

        if (profile.Cardinality.HasValue)
        {
            if (profile.Cardinality > 0.9) parts.Add("unique identifiers");
            else if (profile.Cardinality < 0.2) parts.Add("low cardinality");
            else parts.Add("moderate cardinality");
        }

        if (profile.DistinctCount > 0)
            parts.Add($"{profile.DistinctCount} distinct values");

        return string.Join(", ", parts);
    } 

    private static string InferColumnRole(ColumnVertex col, ColumnProfileSnapshotVertex? profile)
    {
        var dt = col.DataType?.ToLowerInvariant() ?? "";
        if (col.IsPrimaryKey || dt.Contains("id")) return "identifier";
        if (dt.Contains("date") || dt.Contains("time")) return "time";
        if (dt.Contains("int") || dt.Contains("decimal") || dt.Contains("numeric") || dt.Contains("float") || dt.Contains("double"))
        {
            if (profile?.Cardinality >= 0.5)
                return "measure";
        }
        if (dt.Contains("char") || dt.Contains("text") || dt.Contains("string"))
            return "dimension";

        return "unknown";
    }


    public static string ToSemanticModelYamlForQueryAssistant(
    List<SemanticViewWithProfilesDto> viewsWithProfiles,
    List<DatasetReference> datasets = null,
    string dialect = null,
    List<TableEmbeddingDto> scopedMetadata = null)
    {
        if (viewsWithProfiles == null || viewsWithProfiles.Count == 0)
            return "# No semantic models available";

        var quotedNameLookup = (dialect != null && scopedMetadata != null)
            ? SqlIdentifierHelper.BuildQuotedNameLookup(scopedMetadata, dialect)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var sb = new StringBuilder(4096);
        sb.AppendLine("semantic_models:");

        // ---- LOOKUPS (O(1)) ----
        var datasetLookup = datasets?
            .GroupBy(d => d.Id)
            .ToDictionary(g => g.Key, g => g.First())
            ?? new Dictionary<string, DatasetReference>();

        // ---- DEDUPE TABLES ----
        foreach (var group in viewsWithProfiles
            .Where(v => v?.View != null)
            .GroupBy(v => v.View.TableId)
            .OrderBy(g => g.Key))
        {
            var item = group.First();
            var view = item.View;
            var viewColumns = ColumnNamesOf(view, scopedMetadata);

            var profileLookup = (item.Profiles ?? Enumerable.Empty<ColumnProfileSnapshotVertex>())
                .GroupBy(p => p.ColumnName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // ---- IDENTITY ----
            var rawPhysicalName = view.Provenance?.SourceTable ?? view.TableId;
            var friendlyName = rawPhysicalName;
            var typeHint = "Physical Table";

            if (datasetLookup.TryGetValue(view.TableId, out var ds))
            {
                friendlyName = ds.Name;
                typeHint = ds.Type == "virtual" ? "Virtual View" : "Physical Table";
            }

                var physicalName = ResolveQuotedTableName(rawPhysicalName, view.TableId, typeHint, dialect, quotedNameLookup, scopedMetadata);
            sb.AppendLine($"  - table_name: {physicalName}");
            sb.AppendLine($"    table_id: {view.TableId}");
            sb.AppendLine($"    name: \"{Sanitize(friendlyName)}\"");
            sb.AppendLine($"    type: {typeHint}");

            if (!string.IsNullOrWhiteSpace(view.RowGranularity))
                sb.AppendLine($"    grain: \"{Sanitize(view.RowGranularity)}\"");

            // ---- MEASURES ----
            if (view.Measures?.Any(m => m.IsValid) == true)
            {
                sb.AppendLine("    measures:");
                foreach (var m in view.Measures.Where(m => m.IsValid).OrderBy(m => m.Name))
                {
                    sb.AppendLine($"      - id: {m.Name}");
                    sb.AppendLine($"        expr: \"{SqlValue(QuotedColumnFixer.Fix(m.Expression, viewColumns, dialect))}\"");

                    if (!string.IsNullOrWhiteSpace(m.Description))
                        sb.AppendLine($"        desc: \"{Sanitize(m.Description, 200)}\"");
                }
            }

            // ---- DIMENSIONS ----
            if (view.Dimensions?.Any() == true)
            {
                sb.AppendLine("    dimensions:");
                foreach (var d in view.Dimensions.OrderBy(d => d.Name))
                {
                    sb.AppendLine($"      - id: {d.Name}");

                    bool derived =
                        !string.IsNullOrWhiteSpace(d.Expression) &&
                        !string.Equals(d.Expression, d.Name, StringComparison.OrdinalIgnoreCase);

                    if (derived)
                    {
                        sb.AppendLine("        type: derived");
                        sb.AppendLine($"        logic: \"{SqlValue(QuotedColumnFixer.Fix(d.Expression, viewColumns, dialect))}\"");
                    }
                    else
                    {
                        sb.AppendLine("        type: physical");
                        sb.AppendLine($"        column: \"{d.Name}\"");
                        var columnInSql = TryResolveColumnInSql(view.TableId, d.Name, scopedMetadata, dialect);
                        if (!string.IsNullOrWhiteSpace(columnInSql))
                            sb.AppendLine($"        column_in_sql: \"{SqlValue(columnInSql)}\"");
                    }

                    profileLookup.TryGetValue(d.Name, out var profile);
                    var role = InferUsageRole(d.DataType, d.IsTimeHierarchy, profile);
                    sb.AppendLine($"        role: {role}");

                    if (profile != null && role == "SliceKey")
                    {
                        var stats = BuildProfileSummary(profile);
                        if (!string.IsNullOrWhiteSpace(stats))
                            sb.AppendLine($"        stats: \"{stats}\"");
                    }
                }
            }

            // ---- PHYSICAL COLUMNS ----
            if (view.Columns?.Any() == true)
            {
                sb.AppendLine("    physical_columns:");
                var live = LiveColumns(view, scopedMetadata);
                foreach (var col in view.Columns.OrderBy(c => c.Name))
                    AppendPhysicalColumn(sb, live.TryGetValue(col.Name ?? "", out var lc) ? lc : col);
            }

            // ---- JOINS ----
            if (view.Relationships?.Any() == true)
            {
                sb.AppendLine("    joins:");
                foreach (var rel in view.Relationships)
                {
                    sb.AppendLine($"      - target_table: {rel.TargetTableId}");
                    sb.AppendLine($"        condition: \"{SqlValue(rel.JoinExpression)}\"");
                    sb.AppendLine($"        cardinality: {rel.Cardinality ?? "many_to_one"}");
                }
            }
        }

        return sb.ToString();
    }



    private static string GetShortStats(ColumnProfileSnapshotVertex p, bool isMeasure)
    {
        var parts = new List<string>();
        if (p.NullPercentage.HasValue && p.NullPercentage > 5)
            parts.Add($"nulls={p.NullPercentage:F0}%");

        if (isMeasure)
        {
            if (!string.IsNullOrWhiteSpace(p.MinValue) && !string.IsNullOrWhiteSpace(p.MaxValue))
                parts.Add($"range=[{p.MinValue}..{p.MaxValue}]");
        }
        else
        {
            if (p.DistinctCount.HasValue)
                parts.Add($"distinct={p.DistinctCount}");
        }
        return string.Join(", ", parts);
    }



    private static bool IsSystemColumn(string name)
    {
        var lower = name.ToLowerInvariant();
        return lower == "id" || lower.StartsWith("_") || lower.Contains("password")
               || lower.Contains("tenant") || lower.EndsWith("checksum");
    }

}

/// <summary>
/// Picks the measures a question needs: business metrics (saved KPIs, glossary, certified) always; generated measures
/// only when their name, label or synonyms share a meaningful word with the question (best matches first, capped).
/// Without a question every measure is kept.
/// </summary>
public static class MeasureMatcher
{
    public const int MaxGenerated = 6;

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","and","for","with","from","that","this","what","which","who","whom","whose","how","many","much","are","was","were",
        "is","of","in","on","at","by","to","as","or","be","been","per","all","any","each","list","show","give","find","number",
        "count","total","their","there","than","then","them","they","its","his","her","has","have","had","does","did","not",
        "among","between","into","over","under","about","most","least","more","less","only","also","please","year","years",
        "value","values","name","names","data","record","records","table","step","deeper","analysis","answer","part",
    };

    public static HashSet<string> Terms(string text)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in System.Text.RegularExpressions.Regex.Split(text ?? "", @"[^A-Za-z0-9]+"))
        {
            var w = raw.ToLowerInvariant();
            if (w.Length < 3 || Stop.Contains(w)) continue;
            set.Add(Stem(w));
        }
        return set;
    }

    private static string Stem(string w) =>
        w.EndsWith("ies") && w.Length > 4 ? w[..^3] + "y" : w.EndsWith("es") && w.Length > 4 ? w[..^2] : w.EndsWith("s") && w.Length > 3 ? w[..^1] : w;

    private static HashSet<string> MeasureTerms(ValuePulse.Backend.Models.Graph.Semantic.Measure m)
    {
        var words = new List<string> { System.Text.RegularExpressions.Regex.Replace(m.Name ?? "", "([a-z])([A-Z])", "$1 $2").Replace('_', ' '), m.Label ?? "" };
        words.AddRange(m.Synonyms ?? new List<string>());
        return Terms(string.Join(" ", words));
    }

    public static IEnumerable<ValuePulse.Backend.Models.Graph.Semantic.Measure> Select(IEnumerable<ValuePulse.Backend.Models.Graph.Semantic.Measure> measures, HashSet<string>? questionTerms)
    {
        var list = measures.ToList();
        if (questionTerms == null || questionTerms.Count == 0) return list;
        var business = list.Where(m => !string.IsNullOrWhiteSpace(m.BusinessSource)).ToList();
        var matched = list.Where(m => string.IsNullOrWhiteSpace(m.BusinessSource))
            .Select(m => (m, score: MeasureTerms(m).Count(questionTerms.Contains)))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .Take(MaxGenerated)
            .Select(x => x.m);
        return business.Concat(matched);
    }
}
