using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph.DTO;

namespace Valuepulse.Backend.Agents.Tools
{
    public class DashboardSqlGenerationTool : ITool
    {
        public string Name => "dashboard_sql_generation_tool";
        public string Description => "Generates executable SQL. Routes requests to Physical or Virtual generation pipelines automatically.";
        public string GetParametersSchema() => @"{ ""suggestions"": ""List of DashboardSuggestion objects."" }";

        private readonly OpenAIService _openAIService;
        private readonly SqlValidationHelper _validationHelper;

        private const int BATCH_SIZE = 3;

        // Concurrent LLM calls per dashboard request. Was a static semaphore shared by every user on the server.
        private const int MAX_PARALLEL_BATCHES = 4;

        public DashboardSqlGenerationTool(OpenAIService openAIService, SqlValidationHelper validationHelper = null)
        {
            _openAIService = openAIService;
            _validationHelper = validationHelper;
        }

        private class SuggestionContext
        {
            public string RefId { get; set; }
            public DashboardSuggestion Suggestion { get; set; }
        }

        private class LlmSqlResponse
        {
            public string RefId { get; set; }
            public string Sql { get; set; }
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            // 1. DESERIALIZE INPUT
            if (!parameters.TryGetValue("suggestions", out var suggestionsObj))
            {
                //_logger.LogWarning("DashboardSqlGenerationTool was called without 'suggestions' parameter.");
                return new List<SqlGenerationPayload>();
            }

            var suggestions = DeserializeSuggestions(suggestionsObj);
            if (suggestions == null || !suggestions.Any())
            {
                //_logger.LogInformation("DashboardSqlGenerationTool received an empty list of suggestions.");
                return new List<SqlGenerationPayload>();
            }

            // 2. EXTRACT GLOBAL FILTER DEFINITIONS FROM THE SUGGESTION PLAN
            // The suggestion tool should have attached the candidate list to the suggestions.
            // We extract them here, deduplicate them, and store them for the entire pipeline.
            var globalFilters = suggestions
                .Where(s => s.GlobalFilterCandidates != null && s.GlobalFilterCandidates.Any())
                .SelectMany(s => s.GlobalFilterCandidates)
                .GroupBy(f => f.Id) // Deduplicate by the unique filter ID (e.g., "GF_Region")
                .Select(g => g.First())
                .ToList();

            // Store definitions in the context so the ParallelSqlExecutionTool can access them later for token replacement.
            if (context != null)
            {
                context.GlobalFilterDefinitions = globalFilters;
            }

            // 3. DISPATCH SUGGESTIONS TO PHYSICAL OR VIRTUAL PIPELINES
            var physicalItems = new List<SuggestionContext>();
            var virtualItems = new List<SuggestionContext>();
            int counter = 1;

            foreach (var suggestion in suggestions)
            {
                if (suggestion == null) continue;

                var wrapper = new SuggestionContext
                {
                    RefId = $"Q{counter++}",
                    Suggestion = suggestion
                };

                var usedSourceIds = GetSourceIds(suggestion);

                // A suggestion is "Virtual" if any of its source tables are defined as CTEs in the context.
                bool requiresCte = usedSourceIds.Any(id =>
                    context.VirtualQueryDefinitions != null &&
                    context.VirtualQueryDefinitions.ContainsKey(id));

                if (requiresCte)
                {
                    virtualItems.Add(wrapper);
                }
                else
                {
                    physicalItems.Add(wrapper);
                }
            }

            // 4. EXECUTE GENERATION TASKS IN PARALLEL WITH STAGGERED LAUNCH
            // All batches launch concurrently but with a small delay between each
            // to prevent OpenAI rate limit spikes while still running in parallel.
            var results = new List<SqlGenerationPayload>();
            var tasks = new List<Task<List<SqlGenerationPayload>>>();
            using var gate = new SemaphoreSlim(MAX_PARALLEL_BATCHES);

            foreach (var batch in physicalItems.Chunk(BATCH_SIZE))
            {
                var captured = batch.ToList();
                tasks.Add(Gated(gate, () => GeneratePhysicalSql(captured, context, globalFilters)));
            }

            foreach (var batch in virtualItems.Chunk(BATCH_SIZE))
            {
                var captured = batch.ToList();
                tasks.Add(Gated(gate, () => GenerateVirtualSql(captured, context, globalFilters)));
            }

            // 5. AGGREGATE & VALIDATE RESULTS
            var batchResults = await Task.WhenAll(tasks);
            foreach (var batchResult in batchResults)
            {
                if (batchResult != null)
                    results.AddRange(batchResult);
            }

            // 6. POST-GENERATION SQL VALIDATION (non-blocking, logs warnings)
            if (_validationHelper != null)
            {
                var dialect = DialectNormalizer.NormalizeForRules(
                    SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks")
                    ?? "databricks");
                var schema = SqlValidationHelper.BuildSchemaFromContext(context);

                await ValidateGeneratedSql(results, dialect, schema);
            }

            return results;
        }

        // -----------------------------------------------------------------------
        // PIPELINE A: PHYSICAL FLOW
        // -----------------------------------------------------------------------
        /// <summary>Glossary business rules for the tables a batch reads (plus cross-dataset rules).</summary>
        private static string BusinessRulesBlock(IEnumerable<string> tableIds, OrchestrationContext context)
        {
            if (context?.BusinessRulesByTable == null || context.BusinessRulesByTable.Count == 0) return "";
            static string Key(string id) => string.IsNullOrEmpty(id) ? "" : (id.Contains('/') ? id[(id.LastIndexOf('/') + 1)..] : id);
            var parts = tableIds.Select(Key).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(k => context.BusinessRulesByTable.ContainsKey(k))
                .Select(k => $"table_id {k}:\n{context.BusinessRulesByTable[k]}")
                .ToList();
            if (context.BusinessRulesByTable.TryGetValue("*", out var cross)) parts.Add("Across datasets:\n" + cross);
            if (parts.Count == 0) return "";
            return "# BUSINESS RULES (from the data product glossary). Use them for definitions, null handling, units and CASE logic. Do NOT add WHERE filters from them that the query specification does not ask for.\n"
                   + string.Join("\n", parts)
                   + "\nFields marked `business_metric: true` are defined by the business: use their `expr` verbatim.\n";
        }

        /// <summary>Schema YAML for just the tables these widgets read (or the scoped YAML when one was built).</summary>
        private static string BuildPhysicalSchema(IEnumerable<string> relevantTableIds, OrchestrationContext context, string dialect)
        {
                if (!string.IsNullOrWhiteSpace(context.ScopedYaml))
                {
                    return context.ScopedYaml;
                }
                else
                {
                    var viewsWithProfiles = context.SemanticViews
                        .Where(v => relevantTableIds.Any(id =>
                            string.Equals(id, v.TableId, StringComparison.OrdinalIgnoreCase) ||
                            (v.Provenance?.SourceTable != null &&
                             string.Equals(id, v.Provenance.SourceTable, StringComparison.OrdinalIgnoreCase))))
                        .Select(view => new SemanticViewWithProfilesDto
                        {
                            View = view,
                            Profiles = context.ScopedMetadata?
                                .FirstOrDefault(t => t.TableVertex.Key == view.TableId)?
                                .ColumnsWithProfiles?
                                .Where(c => c?.Profile != null)
                                .Select(c => c.Profile)
                                .ToList()
                                ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
                        })
                        .ToList();

                    return SemanticModelMapper.ToSemanticModelYaml(
                        viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata);
                }
        }

        private async Task<List<SqlGenerationPayload>> GeneratePhysicalSql(
    List<SuggestionContext> batch,
    OrchestrationContext context,
    List<GlobalFilterDefinition> globalFilters)
        {
            try
            {
                var rawSuggestions = batch.Select(b => b.Suggestion).ToList();
                var relevantTableIds = rawSuggestions.SelectMany(GetSourceIds).Distinct();

                var dialect = DialectNormalizer.NormalizeForRules(
                    SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks")
                    ?? "databricks");
                var analyticsRules = SqlDialectRules.GetAnalyticsRulesForDialect(dialect);

                
                var semanticModel = BuildPhysicalSchema(relevantTableIds, context, dialect);

                var specs = BuildRobustQuerySpecs(batch, dialect, globalFilters, context);

                var prompt = $@"
You are an Expert SQL Engineer for '{dialect}'.
Your output MUST BE a single, valid JSON object.

# SCHEMA (Tables and columns you are allowed to use)
{semanticModel}

# DIALECT RULES & EXAMPLES
{analyticsRules}

{BusinessRulesBlock(relevantTableIds, context)}
# QUERY SPECIFICATIONS
{specs}

# SEMANTIC FIELD SAFETY RULES (CRITICAL)

1. Schema-Bound Columns:
   For fields with type 'physical', use the column name exactly as listed under 'column'.
   For fields with type 'derived', you MUST use the expression under 'logic' or 'expr' verbatim.
   Do NOT mix these up. A derived field's id is a logical name, not a physical column.

2. Alias Requirement:
   When expanding a derived expression, assign the semantic field id as the SQL alias.

3. CTE Propagation:
   If a derived field is referenced in a later CTE or final SELECT, it MUST be
   explicitly selected and aliased in the immediately preceding CTE.

4. No Invented Names:
   Every table and column reference MUST exist in the schema above.
   Do NOT invent, abbreviate, or re-quote any identifier.

# OUTPUT INSTRUCTIONS
1. Return ONLY valid JSON: {{ ""results"": [ {{ ""refId"": ""Q1"", ""sql"": ""..."" }} ] }} 
2. In any query with JOINs, qualify ALL columns with the table alias.
3. Implement the Boolean Short-Circuit filter logic exactly as specified in the query specs.
4. Return the exact 'refId' for each result as provided in the specifications.";

                return await CallLlmAndParse(prompt, batch, globalFilters, context);
            }
            finally
            {
            }
        }

        // -----------------------------------------------------------------------
        // PIPELINE B: VIRTUAL FLOW
        // -----------------------------------------------------------------------
        private async Task<List<SqlGenerationPayload>> GenerateVirtualSql(List<SuggestionContext> batch,OrchestrationContext context,List<GlobalFilterDefinition> globalFilters) // <-- Updated Signature
        {
            try
            {
                var rawSuggestions = batch.Select(b => b.Suggestion).ToList();
                var relevantSourceIds = rawSuggestions.SelectMany(GetSourceIds).Distinct().ToList();
                var dialect = DialectNormalizer.NormalizeForRules(
                    SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks")
                    ?? "databricks");
                var analyticsRules = SqlDialectRules.GetAnalyticsRulesForDialect(dialect);
                bool isSnowflake = dialect.Contains("snowflake", StringComparison.OrdinalIgnoreCase);

                // 1. Build the CTE prefix (the "WITH" clause)
                var cteBuilder = new StringBuilder();
                var cteNamesForPrompt = new List<string>();
                bool hasCtes = false;

                foreach (var id in relevantSourceIds)
                {
                    if (context.VirtualQueryDefinitions.TryGetValue(id, out var rawSql))
                    {
                        var cleanSql = rawSql?.Trim().TrimEnd(';').Trim();
                        // Ensure CTE names are quoted for dialects like Snowflake to preserve casing
                        string cteName = isSnowflake ? $"\"{id}\"" : id;

                        cteBuilder.AppendLine($"{cteName} AS (");
                        cteBuilder.AppendLine($"    {cleanSql}");
                        cteBuilder.AppendLine($"),");

                        cteNamesForPrompt.Add(cteName);
                        hasCtes = true;
                    }
                }

                string sqlPrefix = "";
                if (hasCtes)
                {
                    string cteBody = cteBuilder.ToString().TrimEnd(',', '\r', '\n');
                    sqlPrefix = $"WITH \n{cteBody}\n";
                }

                // 2. Prepare the schema of the available CTEs
                var virtualViews = context.SemanticViews
                    .Where(v => relevantSourceIds.Contains(v.TableId))
                    .Select(v => new SemanticViewWithProfilesDto { View = v })
                    .ToList();

                var virtualSchema = SemanticModelMapper.ToSemanticModelYaml(virtualViews, context.Datasets, dialect, context.ScopedMetadata);
                var cteIdentifierList = string.Join(", ", cteNamesForPrompt);

                var physicalToCteNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (context.VirtualToPhysicalTableMap != null)
                {
                    foreach (var id in relevantSourceIds)
                    {
                        if (context.VirtualToPhysicalTableMap.TryGetValue(id, out var physicalId))
                        {
                            string cteName = isSnowflake ? $"\"{id}\"" : id;
                            physicalToCteNameMap[physicalId] = cteName;
                        }
                    }
                }

                var specs = BuildRobustQuerySpecs(batch, dialect, globalFilters, context, physicalToCteNameMap);

                var prompt = $@"
                                You are an Expert SQL Engineer for '{dialect}'.
                                Your output MUST BE a single, valid JSON object.

                                # CONTEXT: PRE-DEFINED DATASETS (CTEs)
                                The following datasets are available for you to query.
                                **You MUST query these exact identifiers (preserve quotes):**
                                {cteIdentifierList}

                                # DIALECT RULES & EXAMPLES
                                {analyticsRules}

                                # VIRTUAL SCHEMA (Columns available in the CTEs)
                                {virtualSchema}

                                # QUERY SPECIFICATIONS
                                {specs}

                               # SEMANTIC FIELD SAFETY RULES (CRITICAL)

1. Schema-Bound Columns:
   For fields with type 'physical', use the column name exactly as listed under 'column'.
   For fields with type 'derived', you MUST use the expression under 'logic' or 'expr' verbatim.
   Do NOT mix these up. A derived field's id is a logical name, not a physical column.

2. Alias Requirement:
   When expanding a derived expression, assign the semantic field id as the SQL alias.

3. CTE Propagation:
   If a derived field is referenced in a later CTE or final SELECT, it MUST be
   explicitly selected and aliased in the immediately preceding CTE.

4. No Invented Names:
   Every table and column reference MUST exist in the schema above.
   Do NOT invent, abbreviate, or re-quote any identifier.

                                # SYSTEM INSTRUCTIONS
                                1. **JSON Output Only:** Return valid JSON format: {{ ""results"": [ {{ ""refId"": ""Q1"", ""sql"": ""..."" }} ] }}
                                2. **Partial Generation:** Write ONLY the `SELECT` statement.
                                   - Start directly with: `SELECT ... FROM {cteNamesForPrompt.FirstOrDefault()} ...`
                                   - Do NOT write the `WITH` clause.
                                3. **Identifier Consistency (CRITICAL):** You MUST reference the CTEs exactly as shown above.
                                4. **Filter Logic:** You MUST implement the Boolean Short-Circuit logic for global filters as requested in the specs.
                                5. **Critical:** You must return the exact 'RefId' for each result.
                                ";
                var partialPayloads = await CallLlmAndParse(prompt, batch, globalFilters, context);

                // 3. Stitch the saved queries' definitions onto each statement (and the template a filter re-runs),
                //    merging into the model's own WITH chain when it wrote one.
                foreach (var p in partialPayloads)
                {
                    p.Sql = WithVirtualCtes(p.Sql, context);
                    p.SqlTemplate = WithVirtualCtes(p.SqlTemplate, context);
                }

                return partialPayloads;
            }
            finally
            {
            }
        }
        // -----------------------------------------------------------------------
        // SHARED LOGIC (Fully Null-Safe)
        // -----------------------------------------------------------------------
        /// <summary>
        /// A query over saved queries (virtual sources, "cte_source_{id}") with the WITH clause that defines them.
        /// Boards saved before templates carried the prefix store only the SELECT; re-running that (a filter) fails.
        /// SQL that already starts with WITH, or uses no saved query, is returned unchanged.
        /// </summary>
        public static string WithVirtualCtes(string sql, OrchestrationContext context)
        {
            if (string.IsNullOrWhiteSpace(sql) || context?.VirtualQueryDefinitions == null || context.VirtualQueryDefinitions.Count == 0)
                return sql;
            bool isSnowflake = (context.Connection?.PlatformName ?? "").Contains("snowflake", StringComparison.OrdinalIgnoreCase);
            // saved queries the SQL reads but doesn't define (the model may write its own WITH chain around them)
            var missing = context.VirtualQueryDefinitions
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Value)
                             && System.Text.RegularExpressions.Regex.IsMatch(sql, $@"(?<![A-Za-z0-9_]){System.Text.RegularExpressions.Regex.Escape(kv.Key)}(?![A-Za-z0-9_])", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                             && !System.Text.RegularExpressions.Regex.IsMatch(sql, $@"(?<![A-Za-z0-9_])""?{System.Text.RegularExpressions.Regex.Escape(kv.Key)}""?\s+AS\s*\(", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                .Select(kv => $"{(isSnowflake ? $"\"{kv.Key}\"" : kv.Key)} AS (\n    {kv.Value.Trim().TrimEnd(';').Trim()}\n)")
                .ToList();
            if (missing.Count == 0) return sql;
            var definitions = string.Join(",\n", missing);
            var trimmed = sql.TrimStart();
            var with = System.Text.RegularExpressions.Regex.Match(trimmed, @"^WITH(\s+RECURSIVE)?\s+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // an existing WITH: ours go first, so its own CTEs can read them
            return with.Success
                ? $"{with.Value}{definitions},\n{trimmed[with.Length..]}"
                : $"WITH \n{definitions}\n{sql}";
        }

        /// <summary>Filters a widget's query carries: every all-pages filter, plus its own page's filters.</summary>
        public static List<GlobalFilterDefinition> FiltersForSuggestion(List<GlobalFilterDefinition> filters, DashboardSuggestion s) =>
            (filters ?? new List<GlobalFilterDefinition>())
                .Where(f => string.IsNullOrWhiteSpace(f.Page)
                            || string.Equals(f.Page.Trim(), s?.Page?.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();

        private string BuildRobustQuerySpecs(
     List<SuggestionContext> batch,
     string dialect,
     List<GlobalFilterDefinition> globalFilters,
     OrchestrationContext context,
     Dictionary<string, string> physicalToCteNameMap = null)
        {
            dialect = DialectNormalizer.NormalizeForRules(dialect ?? "databricks");
            var specs = new StringBuilder();
            bool isSnowflake = dialect.Contains("snowflake", StringComparison.OrdinalIgnoreCase);
            var quotedNameLookup = SqlIdentifierHelper.BuildQuotedNameLookup(context.ScopedMetadata, dialect);

            // ── Section 1: Global filter preamble (emitted ONCE, before all query specs) ──
            if (globalFilters != null && globalFilters.Any())
            {
                specs.AppendLine("# GLOBAL FILTER RULES (apply to ALL queries below)");
                specs.AppendLine("  For each query, inject the conditions of the filters listed on that query's `Filters` line (and only those) into the WHERE clause.");
                specs.AppendLine("  The pattern is a boolean short-circuit: when ACTIVE=0 the filter is inactive and the");
                specs.AppendLine("  entire condition evaluates TRUE, so all rows pass. When ACTIVE=1 only matching rows pass.");
                specs.AppendLine();

                foreach (var gf in globalFilters)
                {
                    string activeToken = $"{{{{{gf.Id}_ACTIVE}}}}";
                    string valuesToken = $"{{{{{gf.Id}_VALUES}}}}";

                    bool isExpression = gf.SemanticTarget.ColumnName.Contains("(") ||
                                         gf.SemanticTarget.ColumnName.Contains(" ");
                    bool isWindowFunction = isExpression &&
                                            gf.SemanticTarget.ColumnName.Contains("OVER",
                                                StringComparison.OrdinalIgnoreCase);

                    var rawTableName = gf.SemanticTarget.TableName;
                    string quotedTableRef;
                    if (physicalToCteNameMap != null &&
                        physicalToCteNameMap.TryGetValue(gf.SemanticTarget.TableId, out var mappedCteName))
                    {
                        quotedTableRef = mappedCteName;
                    }
                    else
                    {
                        quotedTableRef = quotedNameLookup.TryGetValue(rawTableName, out var qt)
                            ? qt
                            : (rawTableName.Contains('.')
                                ? SqlIdentifierHelper.QuoteFullNameFromDottedString(rawTableName, dialect)
                                : rawTableName);
                    }

                    var quotedColName = SqlIdentifierHelper.FormatColumnIdentifier(
                        gf.SemanticTarget.ColumnName, dialect);

                    string colRef = isExpression
                        ? gf.SemanticTarget.ColumnName
                        : $"{quotedTableRef}.{quotedColName}";

                    string targetClause = isWindowFunction
                        ? "QUALIFY clause (Databricks/Snowflake) or an outer WHERE on a subquery (other dialects)"
                        : "WHERE clause";

                    specs.AppendLine($"  Filter '{gf.Label}' (id: {gf.Id}):");
                    specs.AppendLine($"    - Target table: {quotedTableRef}");
                    specs.AppendLine($"    - If that table is not already in your FROM clause, JOIN it using the joins defined in the schema. Do NOT invent foreign keys.");
                    specs.AppendLine($"    - Add to {targetClause}: AND ({activeToken} = 0 OR {colRef} IN ({valuesToken}))");

                    if (isWindowFunction)
                        specs.AppendLine($"    - CRITICAL: This is a window function expression. It MUST NOT go in a standard WHERE clause.");
                    if (isExpression && !isWindowFunction)
                        specs.AppendLine($"    - This is a verbatim SQL expression. Use it exactly as written.");

                    specs.AppendLine();
                }
            }

            // ── Section 2: Per-query specifications ──────────────────────────────────────
            specs.AppendLine("# QUERY SPECIFICATIONS");
            foreach (var item in batch)
            {
                var s = item.Suggestion;
                if (s == null) continue;

                var validMetrics = s.Metrics?.Where(m => m != null).ToList() ?? new List<MetricInfo>();
                var validDimensions = s.Dimensions?.Where(d => d != null).ToList() ?? new List<DimensionInfo>();

                specs.AppendLine($"  - RefId: \"{item.RefId}\"");
                specs.AppendLine($"    Title: \"{s.Title ?? "Untitled"}\"");
                specs.AppendLine($"    Pattern: {s.VisualPattern ?? "General"}");
                specs.AppendLine($"    Intent: {s.Description ?? ""}");
                if (!string.IsNullOrWhiteSpace(s.SqlHint)) specs.AppendLine($"    Result shape (required): {s.SqlHint}");

                // Fields read through a metric view's lookups: start from the fact table and add exactly these joins
                // (each lookup key is unique in its table, so the measures keep their value).
                var joined = validDimensions.Where(d => !string.IsNullOrWhiteSpace(d.Join)).ToList();
                if (joined.Any())
                {
                    specs.AppendLine($"    From: {joined[0].JoinBase} (no alias; qualify its columns as {joined[0].JoinBase}.column)");
                    foreach (var j in joined.Select(d => d.Join).Distinct())
                        specs.AppendLine($"    Join (required, exactly as written): {j}");
                }

                // Reference filters by id only — rules already defined above. A page filter only applies to the
                // queries of widgets on its page (no join to its table elsewhere).
                var forQuery = FiltersForSuggestion(globalFilters, s);
                if (forQuery.Any())
                {
                    var filterIds = string.Join(", ", forQuery.Select(f => f.Id));
                    specs.AppendLine($"    Filters: apply global filters [{filterIds}] as defined above.");
                }
                else if (globalFilters != null && globalFilters.Any())
                    specs.AppendLine("    Filters: none (do not add any global filter condition to this query).");

                // Local (widget-level) filters
                if (s.Filters != null && s.Filters.Any())
                {
                    var filterParts = new List<string>();
                    foreach (var f in s.Filters.Where(f => f != null))
                    {
                        string val = f.Value ?? "";
                        bool isNumber = decimal.TryParse(val, out _);
                        bool isBool = bool.TryParse(val, out _);
                        if (!isNumber && !isBool)
                        {
                            if (isSnowflake && (val.Contains("-") || val.Contains("/")))
                                val = $"'{val}'::DATE";
                            else
                                val = $"'{val}'";
                        }
                        filterParts.Add($"{f.Dimension} {f.Operator} {val}");
                    }
                    if (filterParts.Any())
                        specs.AppendLine($"    Local constraints: {string.Join(" AND ", filterParts)}");
                }

                // Shape / SELECT / GROUP BY (your existing pattern blocks unchanged)
                if (string.Equals(s.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase))
                {
                    specs.AppendLine("    Shape: SCALAR SNAPSHOT (single row, no GROUP BY, no time dimension).");
                    var mExprs = validMetrics.Select(m => $"{m.Expression} AS {m.SqlAlias}");
                    specs.AppendLine($"    Select: {string.Join(", ", mExprs)}");
                }
                else if (s.VisualPattern == "Correlation" && s.DataContract?.EntityDimension != null
                         && s.DataContract.XAxisMetric != null && s.DataContract.YAxisMetric != null)
                {
                    var dc = s.DataContract;
                    var selectParts = new List<string>
            {
                $"{dc.EntityDimension.Expression} AS {dc.EntityDimension.SqlAlias}",
                $"{dc.XAxisMetric.Expression} AS {dc.XAxisMetric.SqlAlias}",
                $"{dc.YAxisMetric.Expression} AS {dc.YAxisMetric.SqlAlias}"
            };
                    if (dc.SizeMetric != null)
                        selectParts.Add($"{dc.SizeMetric.Expression} AS {dc.SizeMetric.SqlAlias}");
                    specs.AppendLine("    Shape: Correlation.");
                    specs.AppendLine($"    Select: {string.Join(", ", selectParts)}");
                    specs.AppendLine($"    Group By: {dc.EntityDimension.Expression}");
                }
                else if (s.VisualPattern == "Flow" && s.DataContract?.SourceDimension != null
                         && s.DataContract.TargetDimension != null && s.DataContract.WeightMetric != null)
                {
                    var dc = s.DataContract;
                    specs.AppendLine("    Shape: Flow (Sankey/Chord).");
                    specs.AppendLine($"    Select: {dc.SourceDimension.Expression} AS {dc.SourceDimension.SqlAlias}, " +
                                     $"{dc.TargetDimension.Expression} AS {dc.TargetDimension.SqlAlias}, " +
                                     $"{dc.WeightMetric.Expression} AS {dc.WeightMetric.SqlAlias}");
                    specs.AppendLine("    Group By: 1, 2");
                    specs.AppendLine("    Ordering: 3 DESC");
                    specs.AppendLine("    Limit: 50");
                }
                else if (s.VisualPattern == "Hierarchy" && s.DataContract?.HierarchyDimensions != null
                         && s.DataContract.HierarchyDimensions.Any(d => d != null) && validMetrics.Any())
                {
                    var dc = s.DataContract;
                    var hierDims = dc.HierarchyDimensions.Where(d => d != null).ToList();
                    specs.AppendLine("    Shape: Hierarchy (Sunburst/Treemap).");
                    specs.AppendLine($"    Select: {string.Join(", ", hierDims.Select(d => $"{d.Expression} AS {d.SqlAlias}"))}, " +
                                     $"{validMetrics[0].Expression} AS {validMetrics[0].SqlAlias}");
                    specs.AppendLine($"    Group By: {string.Join(", ", hierDims.Select(d => d.Expression))}");
                }
                else
                {
                    var mExprs = validMetrics.Select(m => $"{m.Expression} AS {m.SqlAlias}");
                    var dExprs = validDimensions.Select(d => $"{d.Expression} AS {d.SqlAlias}");
                    specs.AppendLine($"    Select: {string.Join(", ", dExprs.Concat(mExprs))}");

                    var dRawExprs = validDimensions
                        .Select(d => d.Expression)
                        .Where(e => !string.IsNullOrWhiteSpace(e))
                        .ToList();
                    if (dRawExprs.Any())
                        specs.AppendLine($"    Group By: {string.Join(", ", dRawExprs)}");

                    // a breakdown over time is a trend whatever pattern the planner named: ordered by time, never cut to a top N
                    bool overTime = validDimensions.Any(d =>
                        string.Equals(d.Type, "date", StringComparison.OrdinalIgnoreCase) ||
                        System.Text.RegularExpressions.Regex.IsMatch($"{d.Id} {d.SqlAlias} {d.Expression}", @"(^|[_\s`.(])(date|day|week|month|quarter|year)([_\s`)]|$)|date_trunc", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                    if (s.VisualPattern == "Trend" || overTime)
                    {
                        var timeDim = validDimensions.FirstOrDefault(d =>
                            d.Name != null && (
                                d.Name.Contains("date", StringComparison.OrdinalIgnoreCase) ||
                                d.Name.Contains("time", StringComparison.OrdinalIgnoreCase) ||
                                d.Name.Contains("month", StringComparison.OrdinalIgnoreCase) ||
                                d.Name.Contains("year", StringComparison.OrdinalIgnoreCase) ||
                                d.Name.Contains("quarter", StringComparison.OrdinalIgnoreCase)));
                        var orderAlias = timeDim?.SqlAlias ?? validDimensions.FirstOrDefault()?.SqlAlias ?? "1";
                        specs.AppendLine($"    Ordering: {orderAlias} ASC");
                    }
                    else if (s.VisualPattern == "Ranking" && validMetrics.Any())
                    {
                        specs.AppendLine($"    Ordering: {validMetrics[0].SqlAlias} DESC");
                        specs.AppendLine("    Limit: 25");
                    }
                }

                specs.AppendLine();
            }

            if (isSnowflake)
                specs.AppendLine("Reminder: do NOT quote column aliases. Unquoted aliases resolve case-insensitively in Snowflake.");

            return specs.ToString();
        }

        //private string BuildRobustQuerySpecs(List<SuggestionContext> batch, string dialect)
        //{
        //    var specs = new StringBuilder();
        //    bool isSnowflake = dialect.Contains("snowflake", StringComparison.OrdinalIgnoreCase);

        //    foreach (var item in batch)
        //    {
        //        var s = item.Suggestion;
        //        if (s == null) continue;

        //        var validMetrics = s.Metrics?.Where(m => m != null).ToList() ?? new List<MetricInfo>();
        //        var validDimensions = s.Dimensions?.Where(d => d != null).ToList() ?? new List<DimensionInfo>();

        //        specs.AppendLine($"    - RefId: \"{item.RefId}\"");
        //        specs.AppendLine($"      Suggestion Title: \"{s.Title ?? "Untitled"}\"");
        //        specs.AppendLine($"      Pattern: {s.VisualPattern ?? "General"}");
        //        specs.AppendLine($"      Intent: {s.Description ?? ""}");

        //        if (s.Filters != null)
        //        {
        //            var filterParts = new List<string>();
        //            foreach (var f in s.Filters.Where(f => f != null))
        //            {
        //                string val = f.Value ?? "";
        //                bool isNumber = decimal.TryParse(val, out _);
        //                bool isBool = bool.TryParse(val, out _);
        //                if (!isNumber && !isBool)
        //                {
        //                    if (isSnowflake && (val.Contains("-") || val.Contains("/"))) val = $"'{val}'::DATE";
        //                    else val = $"'{val}'";
        //                }
        //                filterParts.Add($"{f.Dimension} {f.Operator} {val}");
        //            }
        //            if (filterParts.Any())
        //                specs.AppendLine($"      CRITICAL CONSTRAINT: Apply WHERE clause: {string.Join(" AND ", filterParts)}");
        //        }

        //        if (string.Equals(s.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase))
        //        {
        //            specs.AppendLine("      Shape: SCALAR SNAPSHOT (Single Row).");
        //            specs.AppendLine("      Instruction: Do NOT include a time dimension. Do NOT Group By. Return one aggregated row.");
        //            var mExprs = validMetrics.Select(m => $"{m.Expression} AS {m.SqlAlias}").ToList();
        //            specs.AppendLine($"      Select: {string.Join(", ", mExprs)}");
        //        }
        //        else if (s.VisualPattern == "Correlation" && s.DataContract != null)
        //        {
        //            specs.AppendLine($"      Shape: Correlation Query.");
        //            var dc = s.DataContract;
        //            if (dc.EntityDimension != null && dc.XAxisMetric != null && dc.YAxisMetric != null)
        //            {
        //                var selectParts = new List<string>
        //                {
        //                    $"{dc.EntityDimension.Expression} AS {dc.EntityDimension.SqlAlias}",
        //                    $"{dc.XAxisMetric.Expression} AS {dc.XAxisMetric.SqlAlias}",
        //                    $"{dc.YAxisMetric.Expression} AS {dc.YAxisMetric.SqlAlias}"
        //                };
        //                if (dc.SizeMetric != null)
        //                    selectParts.Add($"{dc.SizeMetric.Expression} AS {dc.SizeMetric.SqlAlias}");

        //                specs.AppendLine($"      Select: {string.Join(", ", selectParts)}");
        //                specs.AppendLine($"      Group By: {dc.EntityDimension.SqlAlias}");
        //            }
        //        }
        //        else if (s.VisualPattern == "Flow" && s.DataContract != null)
        //        {
        //            specs.AppendLine($"      Shape: Flow Query.");
        //            var dc = s.DataContract;
        //            if (dc.SourceDimension != null && dc.TargetDimension != null && dc.WeightMetric != null)
        //            {
        //                specs.AppendLine($"      Select: {dc.SourceDimension.Expression} AS {dc.SourceDimension.SqlAlias}, " +
        //                                 $"{dc.TargetDimension.Expression} AS {dc.TargetDimension.SqlAlias}, " +
        //                                 $"{dc.WeightMetric.Expression} AS {dc.WeightMetric.SqlAlias}");
        //                specs.AppendLine($"      Group By: 1, 2");
        //                specs.AppendLine($"      Ordering: Order by 3 DESC (Limit 50 links).");
        //            }
        //        }
        //        else if (s.VisualPattern == "Hierarchy" && s.DataContract != null)
        //        {
        //            var dc = s.DataContract;
        //            if (dc.HierarchyDimensions != null && validMetrics.Any())
        //            {
        //                var dimSelects = dc.HierarchyDimensions.Where(d => d != null).Select(d => $"{d.Expression} AS {d.SqlAlias}");
        //                var metSelect = $"{validMetrics[0].Expression} AS {validMetrics[0].SqlAlias}";
        //                specs.AppendLine($"      Shape: Hierarchy Query.");
        //                specs.AppendLine($"      Select: {string.Join(", ", dimSelects)}, {metSelect}");
        //                specs.AppendLine($"      Group By: {string.Join(", ", dc.HierarchyDimensions.Where(d => d != null).Select(d => d.Expression))} (in that exact order).");
        //            }
        //        }
        //        else
        //        {
        //            var mExprs = validMetrics.Select(m => $"{m.Expression} AS {m.SqlAlias}").ToList();
        //            var dExprs = validDimensions.Select(d => $"{d.Expression} AS {d.SqlAlias}").ToList();
        //            specs.AppendLine($"      Select: {string.Join(", ", dExprs.Concat(mExprs))}");

        //            var dRawExprs = validDimensions.Select(d => d.Expression).ToList();
        //            if (dRawExprs.Any())
        //                specs.AppendLine($"      Group By: You MUST group by: {string.Join(", ", dRawExprs)}");

        //            if (s.VisualPattern == "Trend")
        //            {
        //                specs.AppendLine("      Ordering: MUST Order by the Date dimension ASCENDING.");
        //            }
        //            else if (s.VisualPattern == "Ranking")
        //            {
        //                if (validMetrics.Any())
        //                {
        //                    specs.AppendLine($"      Ordering: Order by {validMetrics[0].SqlAlias} DESCENDING.");
        //                }
        //            }
        //        }

        //        specs.AppendLine("");
        //    }

        //    if (isSnowflake) specs.AppendLine("6. **Snowflake Strictness:** Double Quote `\"` ALL identifiers.");

        //    return specs.ToString();
        //}

        private IEnumerable<string> GetSourceIds(DashboardSuggestion s)
        {
            var ids = new List<string>();
            if (s.Metrics != null) ids.AddRange(s.Metrics.Where(m => m != null).Select(m => m.SourceTableId));
            if (s.Dimensions != null) ids.AddRange(s.Dimensions.Where(d => d != null).Select(d => d.SourceTableId));
            return ids.Where(x => !string.IsNullOrEmpty(x));
        }

        // You must update the signature to accept 'globalFilters'
        private async Task<List<SqlGenerationPayload>> CallLlmAndParse(
    string prompt,
    List<SuggestionContext> originalBatch,
    List<GlobalFilterDefinition> globalFilters,
    OrchestrationContext context,
    string componentId = "dashboard-sql-generation-tool",
    string componentName = "Dashboard Sql Generation Tool")
{
    var response = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
    {
        CompanyId = context.TenantId,
        UserId = context.UserId,
        SessionId = context.SessionId,
        ThreadId = context.ThreadId,
        ComponentId = componentId,
        ComponentName = componentName,
        TierKey = "tier1"
    });
    var jsonContent = LlmJsonHelper.DashboardExtractJsonBlock(response);

    // Build safe filter defaults once
    var safeDefaults = new Dictionary<string, List<string>>();
    if (globalFilters != null)
    {
        foreach (var gf in globalFilters)
        {
            safeDefaults[$"{gf.Id}_ACTIVE"]  = new List<string> { "0" };
            safeDefaults[$"{gf.Id}_VALUES"]  = new List<string> { BuildSafeFilterSentinel(gf) };
        }
    }

    // Parse the top-level results array
    List<LlmSqlResponse> sqlResults;
    try
    {
        var jsonDoc  = JsonDocument.Parse(jsonContent);
        var rawArray = jsonDoc.RootElement.GetProperty("results").GetRawText();
        sqlResults   = JsonSerializer.Deserialize<List<LlmSqlResponse>>(
            rawArray,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? new List<LlmSqlResponse>();
    }
    catch (Exception ex)
    {
        // Total parse failure — log and return empty so the batch doesn't crash the pipeline
        Console.WriteLine($"[SQL GEN] Batch parse failed: {ex.Message}. Returning empty for batch [{string.Join(", ", originalBatch.Select(b => b.RefId))}]");
        return new List<SqlGenerationPayload>();
    }

    // ── Per-item resolution (isolates one bad entry from killing the whole batch) ──
    var results = new List<SqlGenerationPayload>();

    foreach (var item in originalBatch)
    {
        var sqlResult = sqlResults.FirstOrDefault(r =>
            string.Equals(r.RefId, item.RefId, StringComparison.OrdinalIgnoreCase));

        if (sqlResult == null || string.IsNullOrWhiteSpace(sqlResult.Sql))
        {
            Console.WriteLine($"[SQL GEN] No SQL returned for refId={item.RefId} ('{item.Suggestion.Title}'). Skipping.");
            continue;
        }

        try
        {
            results.Add(new SqlGenerationPayload
            {
                SuggestionTitle = item.Suggestion.Title,
                SqlTemplate     = sqlResult.Sql,
                Sql             = TokenReplacementService.HydrateTokens(
                                      sqlResult.Sql,
                                      globalFilters,
                                      safeDefaults),
                Description     = item.Suggestion.Description,
                LayoutRole      = item.Suggestion.LayoutRole,
                VisualPattern   = item.Suggestion.VisualPattern,
                DataContract    = item.Suggestion.DataContract,
                Metrics         = item.Suggestion.Metrics,
                Dimensions      = item.Suggestion.Dimensions
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SQL GEN] Token hydration failed for refId={item.RefId}: {ex.Message}. Skipping.");
        }
    }

    return results;
}

        /// <summary>
        /// One repair pass for widgets whose SQL failed to run or was never produced. All failures go in one LLM
        /// call with the database error, so a typo'd column or a dialect slip costs seconds instead of a missing
        /// widget. Saved-query (virtual) widgets are not repaired. Returns payloads for the widgets it could fix.
        /// </summary>
        public async Task<List<SqlGenerationPayload>> RepairAsync(
            IReadOnlyList<(DashboardSuggestion Suggestion, string FailedSql, string Error)> failures,
            OrchestrationContext context)
        {
            var physical = failures
                .Where(f => f.Suggestion != null && !GetSourceIds(f.Suggestion).Any(id =>
                    context.VirtualQueryDefinitions != null && context.VirtualQueryDefinitions.ContainsKey(id)))
                .ToList();
            if (physical.Count == 0) return new List<SqlGenerationPayload>();

            var batch = physical.Select((f, i) => new SuggestionContext { RefId = $"R{i + 1}", Suggestion = f.Suggestion }).ToList();
            var globalFilters = context.GlobalFilterDefinitions ?? new List<GlobalFilterDefinition>();
            var dialect = DialectNormalizer.NormalizeForRules(
                SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection?.PlatformName ?? "databricks")
                ?? "databricks");
            var schema = BuildPhysicalSchema(batch.SelectMany(b => GetSourceIds(b.Suggestion)).Distinct(), context, dialect);
            var specs = BuildRobustQuerySpecs(batch, dialect, globalFilters, context);

            var failuresText = string.Join("\n\n", batch.Select((b, i) =>
            {
                var f = physical[i];
                var error = (f.Error ?? "").Trim();
                if (error.Length > 800) error = error[..800] + "…";
                return string.IsNullOrWhiteSpace(f.FailedSql)
                    ? $"## {b.RefId} — {b.Suggestion.Title}\nNo SQL was produced for this widget. Write it from the specification."
                    : $"## {b.RefId} — {b.Suggestion.Title}\nFailed SQL:\n```sql\n{f.FailedSql}\n```\nDatabase error: {error}";
            }));

            var prompt = $@"
You are an Expert SQL Engineer for '{dialect}'. The queries below failed. Return a corrected query for each.
Your output MUST BE a single, valid JSON object.

# SCHEMA (the only tables and columns you may use)
{schema}

# DIALECT RULES & EXAMPLES
{SqlDialectRules.GetAnalyticsRulesForDialect(dialect)}

{BusinessRulesBlock(batch.SelectMany(b => GetSourceIds(b.Suggestion)), context)}
# QUERY SPECIFICATIONS (what each query must return)
{specs}

# FAILURES
{failuresText}

# REPAIR RULES
1. Fix the cause named in the database error. Do not change what the query measures.
2. Keep the output column aliases from the specification.
3. Keep every filter placeholder token and the Boolean Short-Circuit filter logic exactly as written.
4. Every table and column must exist in the schema above. Qualify columns with table aliases in joins.

# OUTPUT
Return ONLY valid JSON: {{ ""results"": [ {{ ""refId"": ""R1"", ""sql"": ""..."" }} ] }}";

            try
            {
                return await CallLlmAndParse(prompt, batch, globalFilters, context, "dashboard-sql-repair", "Dashboard Sql Repair");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQL REPAIR] failed: {ex.Message}");
                return new List<SqlGenerationPayload>();
            }
        }

        private static async Task<List<SqlGenerationPayload>> Gated(
            SemaphoreSlim gate, Func<Task<List<SqlGenerationPayload>>> work)
        {
            await gate.WaitAsync();
            try { return await work(); }
            finally { gate.Release(); }
        }

        private async Task ValidateGeneratedSql(
            List<SqlGenerationPayload> results, string dialect, Dictionary<string, List<string>> schema)
        {
            if (results == null || !results.Any()) return;

            var validationTasks = results.Select(async payload =>
            {
                try
                {
                    var validation = await _validationHelper.ValidateAsync(payload.Sql, dialect, schema);
                    if (!validation.IsValid)
                    {
                        Console.WriteLine($"[SQL VALIDATION WARNING] {payload.SuggestionTitle}: {string.Join("; ", validation.Errors)}");
                    }
                    else if (!string.IsNullOrWhiteSpace(validation.ValidatedSql) && validation.ValidatedSql != payload.Sql)
                    {
                        payload.Sql = validation.ValidatedSql;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[SQL VALIDATION SKIP] {payload.SuggestionTitle}: {ex.Message}");
                }
            });

            await Task.WhenAll(validationTasks);
        }

        private List<DashboardSuggestion> DeserializeSuggestions(object suggestionsObj)
        {
            if (suggestionsObj is List<DashboardSuggestion> list) return list;
            if (suggestionsObj is JsonElement json) return JsonSerializer.Deserialize<List<DashboardSuggestion>>(json.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new List<DashboardSuggestion>();
        }

        /// <summary>
        /// Returns a syntactically valid, semantically harmless sentinel for the filter VALUES token.
        /// Because the ACTIVE = 0 short-circuit fires first, this value is never evaluated at runtime.
        /// We still need it to parse correctly for the dialect, so we pick by declared data type.
        /// </summary>
        private static string BuildSafeFilterSentinel(GlobalFilterDefinition gf)
        {
            var dataType = gf.SemanticTarget?.DataType?.ToLowerInvariant() ?? "string";

            // Numeric types: use -999999 — never a real ID or measure value
            if (dataType.Contains("int") ||
                dataType.Contains("float") ||
                dataType.Contains("double") ||
                dataType.Contains("decimal") ||
                dataType.Contains("numeric") ||
                dataType.Contains("number") ||
                dataType.Contains("bigint") ||
                dataType.Contains("real"))
                return "-999999";

            // Date / timestamp types: use a past anchor date
            if (dataType.Contains("date") || dataType.Contains("time") || dataType.Contains("timestamp"))
                return "'1900-01-01'";

            // Boolean: 0 is safe and never misread as a real filter value
            if (dataType.Contains("bool"))
                return "0";

            // Default: string sentinel — deliberately not a real business value
            return "'__FILTER_INACTIVE__'";
        }
    }
}