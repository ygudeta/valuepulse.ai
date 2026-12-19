using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Connectors.AI
{
    public class KpiGeneratorAgent
    {
        private readonly OpenAIService _openAIService;
        private readonly DialectProviderFactory _dialectFactory;
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly ILogger<KpiGeneratorAgent> _logger;

        public KpiGeneratorAgent(
            OpenAIService openAIService,
            DialectProviderFactory dialectFactory,
            SqlGlotClient sqlGlotClient,
            ILogger<KpiGeneratorAgent> logger)
        {
            _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
            _dialectFactory = dialectFactory ?? throw new ArgumentNullException(nameof(dialectFactory));
            _sqlGlotClient = sqlGlotClient ?? throw new ArgumentNullException(nameof(sqlGlotClient));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <param name="sampleRowsJson">Optional JSON from a live sample query.</param>
        /// <param name="sampleAttempted">Null = normal pipeline (ignore sample). Non-null = regeneration path; pair with <paramref name="sampleRowsJson"/> or a "unavailable" notice.</param>
        /// <param name="systemDialect">The strict SqlGlot-compatible dialect string (e.g. 'databricks')</param>
        /// <param name="promptDialectHints">The explicit human-readable quoting rules for the LLM</param>
        public async Task<List<KPIVertex>> GenerateKpisAsync(
            UnifiedTable table,
            string tableKey,
            List<UnifiedColumn> columns,
            string systemDialect,
            string promptDialectHints,
            string? sampleRowsJson = null,
            bool? sampleAttempted = null,
            IReadOnlyDictionary<string, string>? observed = null)
        {
            if (columns == null || !columns.Any())
            {
                _logger.LogWarning("No columns provided for KPI generation on table {TableName}", table.Name);
                return new List<KPIVertex>();
            }

            // Normalize the incoming dialect to a canonical SqlGlot name. Callers pass a platform
            // label ('postgresql'/'mssql'/'oracledb') or a SqlGlot name ('postgres'/'tsql'/'oracle');
            // we store + use one canonical form so downstream jobs (validation/query-test) can trust kpi.Dialect.
            var rawDialect = systemDialect?.Trim().ToLowerInvariant();
            var sqlDialectEnum = SqlDialectMapper.FromSqlGlotString(rawDialect)
                            ?? SqlDialectMapper.MapPlatformToSqlDialect(rawDialect);
            if (sqlDialectEnum == null)
            {
                _logger.LogWarning("Unsupported dialect '{Dialect}' for KPI generation on table {TableName}", systemDialect, table.Name);
                return new List<KPIVertex>();
            }
            string canonicalDialect = sqlDialectEnum.Value.ToSqlGlotString();

            // 1. Build Hardened Prompt
            var prompt = BuildFrontierPrompt(table, columns, canonicalDialect, promptDialectHints, sampleRowsJson, sampleAttempted, observed);

            // 2. Execute AI
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "kpi-generator", ComponentName = "KPI Generator", TierKey = "tier2" });

            try
            {
                var cleanJson = SanitizeJsonRobust(rawResponse);

                var aiResults = JsonSerializer.Deserialize<List<AiKpiResult>>(cleanJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });

                var allowedColumnNames = new HashSet<string>(
                    columns.Where(c => !string.IsNullOrEmpty(c.Name)).Select(c => c.Name),
                    StringComparer.OrdinalIgnoreCase); // Case-insensitive matching is safer for usedColumns

                var kpiVertices = aiResults?.Select(kpi => new KPIVertex
                {
                    Key = Guid.NewGuid().ToString("N"),
                    TableId = tableKey.Split('/')[1],
                    Title = kpi.Title,
                    Dialect = canonicalDialect, // Canonical SqlGlot dialect (e.g. 'postgres'/'tsql'/'databricks')
                    Description = kpi.Description,

                    Sql = CleanSql(kpi.Sql ?? kpi.Expression),
                    Expression = CleanSql(ExtractExpression(kpi.Expression, kpi.Sql)),

                    UsedColumns = kpi.UsedColumns ?? new List<string>(),
                    GeneratedBy = "KpiGeneratorAgent",
                    CreatedAt = DateTime.UtcNow,
                    IsTested = false
                }).ToList() ?? new List<KPIVertex>();

                var schemaFiltered = FilterKpisToSchemaColumns(kpiVertices, allowedColumnNames);
                return await ValidateAndFilterKpisAsync(schemaFiltered, table, canonicalDialect);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse KPI JSON. Raw Length: {Length}", rawResponse.Length);
                return new List<KPIVertex>();
            }
        }

        /// <summary>
        /// Hardened Frontier Prompt Strategy: 
        /// Defeats Hallucinated Columns, Inline Comments, and Dialect Leakage.
        /// </summary>
        private string BuildFrontierPrompt(
            UnifiedTable table,
            List<UnifiedColumn> columns,
            string systemDialect,
            string promptDialectHints,
            string? sampleRowsJson,
            bool? sampleAttempted,
            IReadOnlyDictionary<string, string>? observed = null)
        {
            var simplifiedColumns = columns.Select(c => new
            {
                c.Name,
                DataType = c.DataType?.ToUpper(),
                Role = c.BusinessRole,
                Meaning = c.BusinessMeaning
            }).ToList();

            // Note: If ResolveQualifiedTableName adds quotes, the promptDialectHints must tell the LLM how to quote columns.
            var fqn = ResolveQualifiedTableName(table, systemDialect);

            var sb = new StringBuilder();
            sb.AppendLine("You are a Lead Analytics Engineer creating robust, production-ready SQL KPIs.");
            sb.AppendLine($"Target Table FQN: {fqn}");
            sb.AppendLine();

            // THE DIALECT RULES
            sb.AppendLine("### 1. TARGET SQL ENGINE & QUOTING RULES (CRITICAL)");
            sb.AppendLine($"You are writing for: {promptDialectHints}");
            sb.AppendLine("FAILURE TO FOLLOW THESE QUOTING RULES WILL CRASH THE SYSTEM. Do not mix dialects.");

            sb.AppendLine();
            sb.AppendLine("### 2. SCHEMA CONTEXT (STRICT)");
            sb.AppendLine(JsonSerializer.Serialize(simplifiedColumns, new JsonSerializerOptions { WriteIndented = true }));
            sb.AppendLine("RULE: You may ONLY use the exact column names listed above. Do not hallucinate columns.");
            if (observed is { Count: > 0 })
            {
                sb.AppendLine();
                sb.AppendLine("### 2b. OBSERVED DATA (measured on the full table)");
                foreach (var c in columns.Where(c => c.Name != null && observed.ContainsKey(c.Name)))
                    sb.AppendLine($"- {c.Name}: {observed[c.Name]}");
                sb.AppendLine("RULE: filter codes and categories only with the listed values (use their meanings; meanings confirmed by a person are authoritative) and parse dates only in the observed format. Never assume a coding scheme or date format that is not shown.");
            }

            if (sampleAttempted == true)
            {
                sb.AppendLine();
                if (!string.IsNullOrWhiteSpace(sampleRowsJson))
                {
                    sb.AppendLine("### 3. SAMPLE DATA (Up to 10 rows)");
                    sb.AppendLine(sampleRowsJson);
                    sb.AppendLine("Use this sample to verify column values. Do not write KPIs for columns that are entirely null.");
                }
                else
                {
                    sb.AppendLine("### 3. SAMPLE DATA");
                    sb.AppendLine("Unavailable. Produce safe, conservative aggregates based on the schema.");
                }
            }

            sb.AppendLine();
            sb.AppendLine("### 4. ENGINEERING GUIDELINES (ROBUSTNESS)");
            sb.AppendLine("1. **Safe Division**: NEVER divide directly. Use `NULLIF` (e.g., `SUM(a) / NULLIF(SUM(b), 0)`).");
            sb.AppendLine("2. **No Inline Comments**: NEVER use `--` or `/* */` in your SQL. It breaks downstream minifiers.");
            sb.AppendLine("3. **Null Handling**: Use `COALESCE` for nullable math fields.");
            sb.AppendLine($"4. **Table Reference**: Use EXACTLY `{fqn}` in the FROM clause.");
            sb.AppendLine("5. **Identifier Quoting**: Quote every column reference using the SAME identifier style as the Target Table FQN.");
            sb.AppendLine("   - If the FQN uses square brackets (e.g., [db].[schema].[table]), use [column].");
            sb.AppendLine("   - If the FQN uses backticks (e.g., `db`.`schema`.`table`), use `column`.");
            sb.AppendLine("   - If the FQN uses double quotes (e.g., \"db\".\"schema\".\"table\"), use \"column\" only when escaping is required.");
            sb.AppendLine("   - NEVER mix quoting styles.");

            sb.AppendLine();
            sb.AppendLine("### 5. OUTPUT FORMAT (STRICT JSON ARRAY)");
            sb.AppendLine("Return a single JSON array with 3-5 high-value KPIs. Do NOT wrap it in markdown block quotes (```json). Just the array.");
            sb.AppendLine($@"[
  {{
    ""title"": ""Average Order Value"",
    ""description"": ""Average revenue per completed order"",
    ""sql"": ""SELECT AVG(total_amount) FROM {fqn}"", 
    ""expression"": ""AVG(total_amount)"",
    ""usedColumns"": [""total_amount""] 
  }}
]");

            return sb.ToString();
        }

        /// <summary>
        /// Hardened SQL Cleaner. Safely removes block and inline comments BEFORE stripping newlines 
        /// to prevent query truncation.
        /// </summary>
        private string CleanSql(string sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return string.Empty;

            // 1. Strip Block Comments /* ... */
            sql = Regex.Replace(sql, @"/\*[\s\S]*?\*/", string.Empty);

            // 2. Strip Inline Comments -- ... (Requires catching up to the newline)
            sql = Regex.Replace(sql, @"--.*?(\r?\n|$)", " ");

            // 3. Now it is safe to flatten the string
            return sql.Replace("\r\n", " ").Replace("\n", " ").Trim();
        }

        /// <summary>
        /// Extracts the SELECT expression from a simple SELECT ... FROM ... KPI query
        /// when the LLM omits the standalone expression field.
        /// </summary>
        private static string ExtractExpression(string? expression, string? sql)
        {
            if (!string.IsNullOrWhiteSpace(expression))
                return expression;

            if (string.IsNullOrWhiteSpace(sql))
                return string.Empty;

            // Extract the expression between SELECT and the first FROM.
            var match = Regex.Match(sql, @"^\s*SELECT\s+(.*?)\s+FROM\s+", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (match.Success && !string.IsNullOrWhiteSpace(match.Groups[1].Value))
                return match.Groups[1].Value.Trim();

            return sql;
        }

        /// <summary>
        /// Validates generated KPI SQL with SqlGlot and drops any that fail parse/validation.
        /// If the SqlGlot service is unavailable, KPIs are kept (fail open).
        /// </summary>
        private async Task<List<KPIVertex>> ValidateAndFilterKpisAsync(List<KPIVertex> kpis, UnifiedTable table, string dialect)
        {
            if (kpis.Count == 0)
                return kpis;

            var schema = BuildSqlGlotSchema(table, dialect);
            var valid = new List<KPIVertex>(kpis.Count);

            foreach (var kpi in kpis)
            {
                if (string.IsNullOrWhiteSpace(kpi.Sql))
                {
                    _logger.LogWarning("Dropping KPI '{Title}': empty SQL after generation.", kpi.Title);
                    continue;
                }

                try
                {
                    // 1. Syntax validation: must parse successfully.
                    await _sqlGlotClient.ParseAsync(new SQLRequest { Sql = kpi.Sql, Dialect = dialect });

                    // 2. Schema validation: warn on failure but keep the KPI if it parses.
                    try
                    {
                        var response = await _sqlGlotClient.ParseAndValidateAsync(new ValidateRequest
                        {
                            Sql = kpi.Sql,
                            Dialect = dialect,
                            Schema = schema
                        });

                        if (response?.Valid != true)
                        {
                            _logger.LogWarning(
                                "KPI '{Title}' failed schema validation: {Errors}. Keeping because SQL is syntactically valid.",
                                kpi.Title,
                                string.Join(", ", response?.Errors ?? new List<string>()));
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "SqlGlot schema validation unavailable for KPI '{Title}'.", kpi.Title);
                    }

                    valid.Add(kpi);
                }
                catch (HttpRequestException ex) when (ex.StatusCode is >= System.Net.HttpStatusCode.BadRequest and < System.Net.HttpStatusCode.InternalServerError)
                {
                    _logger.LogWarning(
                        ex,
                        "Dropping KPI '{Title}': SQL parse rejected by SqlGlot (status {StatusCode}).",
                        kpi.Title,
                        ex.StatusCode);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "SqlGlot parse failed for KPI '{Title}'; keeping KPI (service unavailable).", kpi.Title);
                    valid.Add(kpi);
                }
            }

            return valid;
        }

        private Dictionary<string, List<string>> BuildSqlGlotSchema(UnifiedTable table, string dialect)
        {
            try
            {
                var fqn = _dialectFactory.GetProviderForKpiDialect(dialect).GetQualifiedTableName(table);
                return new Dictionary<string, List<string>>
                {
                    [fqn] = table.Columns
                        .Where(c => !string.IsNullOrEmpty(c.Name))
                        .Select(c => c.Name)
                        .ToList()
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to build SqlGlot schema for validation; schema will be empty.");
                return new Dictionary<string, List<string>>();
            }
        }

        /// <summary>
        /// Frontier Prompt Strategy: Enforces robust SQL patterns (Safe Division, Coalesce) 
        /// and Strict JSON syntax rules.
        /// </summary>
        //private string BuildFrontierPrompt(
        //    UnifiedTable table,
        //    List<UnifiedColumn> columns,
        //    string dialect,
        //    string? sampleRowsJson,
        //    bool? sampleAttempted)
        //{
        //    var simplifiedColumns = columns.Select(c => new
        //    {
        //        c.Name,
        //        DataType = c.DataType?.ToUpper(),
        //        Role = c.BusinessRole, // measure/dimension
        //        Meaning = c.BusinessMeaning
        //    }).ToList();

        //    var fqn = ResolveQualifiedTableName(table, dialect);
        //    var normalizedDialect = DialectNormalizer.NormalizeForRules(dialect);

        //    var sb = new StringBuilder();
        //    sb.AppendLine($"You are a Lead Analytics Engineer. Generate 3-5 high-value KPIs for table `{fqn}`.");
        //    sb.AppendLine($"Target SQL Dialect: {dialect} (rules profile: {normalizedDialect})");
        //    sb.AppendLine("Each KPI SQL must be executable on this dialect and should return meaningful numeric or aggregate results when the underlying data supports it.");

        //    sb.AppendLine();
        //    sb.AppendLine("### SCHEMA CONTEXT");
        //    sb.AppendLine(JsonSerializer.Serialize(simplifiedColumns, new JsonSerializerOptions { WriteIndented = true }));

        //    sb.AppendLine();
        //    sb.AppendLine("### DIALECT RULES (MUST FOLLOW)");
        //    sb.AppendLine(SqlDialectPromptRules.GetBaseRules(normalizedDialect));
        //    sb.AppendLine(SqlDialectPromptRules.GetKpiGenerationSupplement());
        //    sb.AppendLine(SqlDialectPromptRules.GetKpiColumnIdentifierRules());

        //    if (sampleAttempted == true)
        //    {
        //        if (!string.IsNullOrWhiteSpace(sampleRowsJson))
        //        {
        //            sb.AppendLine();
        //            sb.AppendLine("### SAMPLE DATA (up to 10 rows, read-only)");
        //            sb.AppendLine(sampleRowsJson);
        //            sb.AppendLine();
        //            sb.AppendLine("Use this sample to choose KPIs grounded in real column names and non-null values. Prefer aggregates that are likely to return data given these samples.");
        //        }
        //        else
        //        {
        //            sb.AppendLine();
        //            sb.AppendLine("### SAMPLE DATA");
        //            sb.AppendLine("Live sample query was unavailable or returned no rows. Still produce useful KPIs from the schema; prefer conservative aggregates.");
        //        }
        //    }

        //    sb.AppendLine();
        //    sb.AppendLine("### ENGINEERING GUIDELINES (Robustness)");
        //    sb.AppendLine("1. **Safe Division**: NEVER divide directly. Use `NULLIF` to prevent zero errors.");
        //    sb.AppendLine("   - Bad: `SUM(sales) / SUM(visits)`");
        //    sb.AppendLine("   - Good: `SUM(sales) / NULLIF(SUM(visits), 0)`");
        //    sb.AppendLine("2. **Null Handling**: Use `COALESCE` for optional fields.");
        //    sb.AppendLine("3. **Role Awareness**: Only aggregate numeric columns. Group by Dimensions.");
        //    sb.AppendLine($"4. **Fully Qualified Table Names**: ALWAYS reference the table using its full path `{fqn}` in all SQL FROM clauses. NEVER use the bare table name alone.");

        //    sb.AppendLine();
        //    sb.AppendLine("### CRITICAL SYNTAX RULES (Strict JSON)");
        //    sb.AppendLine("1. **No Raw Newlines**: All string values must be on a SINGLE line. Do not press 'Enter' inside a string.");
        //    sb.AppendLine("2. **Flatten SQL**: Write SQL expressions as a single long line using spaces, NOT line breaks.");
        //    sb.AppendLine("3. **No Concatenation**: Do not use '+' to join strings.");
        //    sb.AppendLine("4. **Valid JSON**: Ensure the output is strictly valid RFC 8259 JSON array.");

        //    sb.AppendLine();
        //    sb.AppendLine("### OUTPUT FORMAT");
        //    sb.AppendLine("Return a SINGLE JSON ARRAY.");
        //    sb.AppendLine($@"
        //    [
        //      {{
        //        ""title"": ""Average Order Value"",
        //        ""description"": ""Average revenue per completed order"",
        //        ""sql"": ""SELECT AVG(total_amount) FROM {fqn}"", 
        //        ""expression"": ""AVG(total_amount)"",
        //        ""usedColumns"": [""total_amount""]
        //      }}
        //    ]");

        //    return sb.ToString();
        //}

        /// <summary>Drops KPIs whose <see cref="KPIVertex.UsedColumns"/> reference names not present in the table schema.</summary>
        private List<KPIVertex> FilterKpisToSchemaColumns(List<KPIVertex> kpis, HashSet<string> allowedColumnNames)
        {
            if (kpis.Count == 0)
                return kpis;

            var kept = new List<KPIVertex>(kpis.Count);
            foreach (var kpi in kpis)
            {
                var used = kpi.UsedColumns ?? new List<string>();
                if (used.Count == 0)
                {
                    _logger.LogWarning("Dropping KPI '{Title}' with empty usedColumns after generation.", kpi.Title);
                    continue;
                }

                var unknown = used.Where(c => string.IsNullOrWhiteSpace(c) || !allowedColumnNames.Contains(c)).ToList();
                if (unknown.Count > 0)
                {
                    _logger.LogWarning(
                        "Dropping KPI '{Title}': usedColumns not in schema: {Unknown}",
                        kpi.Title,
                        string.Join(", ", unknown));
                    continue;
                }

                kept.Add(kpi);
            }

            return kept;
        }

        private string ResolveQualifiedTableName(UnifiedTable table, string dialect)
        {
            try
            {
                return _dialectFactory.GetProviderForKpiDialect(dialect).GetQualifiedTableName(table);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dialect {Dialect} not mapped to profiling provider; using legacy FQN.", dialect);
                return GetFullyQualifiedTableNameLegacy(table, dialect);
            }
        }

        /// <summary>Legacy FQN when profiling provider cannot be resolved.</summary>
        private static string GetFullyQualifiedTableNameLegacy(UnifiedTable table, string dialect)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(table.Database)) parts.Add(table.Database);
            if (!string.IsNullOrWhiteSpace(table.Schema)) parts.Add(table.Schema);
            parts.Add(table.Name);

            return dialect?.ToLowerInvariant() switch
            {
                
                "databricks" => string.Join(".", parts.Select(p => $"`{p}`")),

               
                "snowflake" => string.Join(".", parts.Select(p => $"\"{p}\"")),

                "sqlserver" or "sql server" or "tsql" => string.Join(".", parts.Select(p => $"[{p}]")),
                "postgresql" or "postgres" => string.Join(".", parts.Select(p => $"\"{p}\"")),
                "mysql" or "mariadb" or "clickhouse" => string.Join(".", parts.Select(p => $"`{p}`")),
                "oracle" => string.Join(".", parts.Select(p => $"\"{p}\"")),
                _ => string.Join(".", parts)
            };
        }

        /// <summary>
        /// State-Machine Sanitizer:
        /// 1. Strips Markdown.
        /// 2. Flattens raw newlines (0x0A) ONLY inside strings to prevent JSON errors.
        /// </summary>
        private string SanitizeJsonRobust(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "[]";

            // 1. Strip Markdown
            string clean = raw.Trim();
            if (clean.StartsWith("```json", StringComparison.OrdinalIgnoreCase)) clean = clean.Substring(7);
            else if (clean.StartsWith("```")) clean = clean.Substring(3);
            if (clean.EndsWith("```")) clean = clean.Substring(0, clean.Length - 3);
            clean = clean.Trim();

            // 2. State Machine for Character-Level Sanitization (The 0x0A Fix)
            var sb = new StringBuilder(clean.Length);
            bool inString = false;
            bool isEscaped = false;

            for (int i = 0; i < clean.Length; i++)
            {
                char c = clean[i];

                if (inString)
                {
                    if (isEscaped)
                    {
                        sb.Append(c);
                        isEscaped = false;
                    }
                    else
                    {
                        if (c == '\\')
                        {
                            isEscaped = true;
                            sb.Append(c);
                        }
                        else if (c == '"')
                        {
                            inString = false;
                            sb.Append(c);
                        }
                        else if (c == '\n' || c == '\r')
                        {
                            // REPLACE Newline with Space inside strings
                            sb.Append(' ');
                        }
                        else if (c == '\t')
                        {
                            sb.Append(' ');
                        }
                        else
                        {
                            sb.Append(c);
                        }
                    }
                }
                else
                {
                    if (c == '"') inString = true;
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        //private string CleanSql(string sql)
        //{
        //    if (string.IsNullOrWhiteSpace(sql)) return string.Empty;
        //    // Ensure no lingering newlines in the final mapped object
        //    return sql.Replace("\r\n", " ").Replace("\n", " ").Trim();
        //}

        // Internal DTO for AI Response
        private class AiKpiResult
        {
            public string Title { get; set; }
            public string Description { get; set; }
            public string Sql { get; set; }
            public string Expression { get; set; }
            public List<string> UsedColumns { get; set; }
        }
    }
}