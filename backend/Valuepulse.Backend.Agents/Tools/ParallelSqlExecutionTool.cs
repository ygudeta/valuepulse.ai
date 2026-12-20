using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Repository;

namespace Valuepulse.Backend.Agents.Tools
{
    public class ParallelSqlExecutionTool : ITool
    {
        public string Name => "parallel_sql_execution_tool";
        public string Description => "Executes a batch of SQL queries in parallel with concurrency control.";
        public string GetParametersSchema() => @"{ ""queries"": ""A JSON array of SqlGenerationPayload objects."" }";

        private static readonly SemaphoreSlim _concurrencySemaphore = new SemaphoreSlim(10);
        private readonly ILogger<ParallelSqlExecutionTool> _logger;

        // Repositories (Simplified for brevity - assume standard injection)
        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oraclRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;

        public ParallelSqlExecutionTool(
            ILogger<ParallelSqlExecutionTool> logger,
            MySQLRepository mysqlRepository,
            PostgresRepository postgresRepository,
            OracleRepository oraclRepository,
            DatabricksRepository databricksRepository,
            SQLServerRepository sqlServerRepository,
            SnowflakeRepository snowflakeRepository,
            BigQueryRepository bigQueryRepository)
        {
            _logger = logger;
            _mysqlRepository = mysqlRepository;
            _postgresRepository = postgresRepository;
            _oraclRepository = oraclRepository;
            _databricksRepository = databricksRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            // 1. Input Validation & Deserialization
            if (!parameters.TryGetValue("queries", out var queriesObj))
                throw new ArgumentException("Missing 'queries' parameter.");

            var sqlPayloads = DeserializePayloads(queriesObj);
            if (sqlPayloads == null || !sqlPayloads.Any())
                return new List<ExecutedQueryContext>();

            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);

            // 2. Parallel Execution Loop
            var executionTasks = sqlPayloads.Select(async payload =>
            {
                await _concurrencySemaphore.WaitAsync();
                try
                {
                    QueryModel queryModel;
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2)); // 2 min timeout

                    try
                    {
                        // A. Execute against Database. A query reading saved queries gets their WITH definitions here,
                        // whoever wrote it (widget, KPI comparison, analyst check, repair).
                        payload.Sql = DashboardSqlGenerationTool.WithVirtualCtes(payload.Sql, context);
                        if (!string.IsNullOrWhiteSpace(payload.SqlTemplate))
                            payload.SqlTemplate = DashboardSqlGenerationTool.WithVirtualCtes(payload.SqlTemplate, context);
                        queryModel = await ExecuteSqlAsync(context.Connection, payload.Sql, dialect, cts.Token);
                        queryModel.Title = payload.SuggestionTitle;
                        queryModel.ExecutedSql = payload.Sql;

                        // B. CRITICAL STEP: Sanitize & Enrich Metadata
                        // This converts decimals to doubles, dates to strings, and tags columns for the Viz Tool.
                        SanitizeAndEnrich(queryModel, payload);

                        _logger.LogInformation("Executed & Sanitized: {Title}", payload.SuggestionTitle);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Query Failed: {Title}", payload.SuggestionTitle);
                        queryModel = new QueryModel
                        {
                            Success = false,
                            ErrorMessage = ex.Message,
                            ExecutedSql = payload.Sql,
                            Title = payload.SuggestionTitle
                        };
                    }

                    // C. Return Context
                    return new ExecutedQueryContext
                    {
                        QueryResult = queryModel,
                        SqlTemplate = payload.SqlTemplate,
                        Metrics = payload.Metrics,
                        Dimensions = payload.Dimensions,

                        // Pass semantic context through
                        Description = payload.Description,
                        LayoutRole = payload.LayoutRole,
                        VisualPattern = payload.VisualPattern,
                        DataContract = payload.DataContract,
                        CorrelationId = payload.CorrelationId
                    };
                }
                finally
                {
                    _concurrencySemaphore.Release();
                }
            }).ToList();

            var results = await Task.WhenAll(executionTasks);
            return results.ToList();
        }

        private List<SqlGenerationPayload> DeserializePayloads(object queriesObj)
        {
            if (queriesObj is List<SqlGenerationPayload> list) return list;
            if (queriesObj is JsonElement json) return JsonSerializer.Deserialize<List<SqlGenerationPayload>>(json.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new List<SqlGenerationPayload>();
        }

        private Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken token)
        {
            var req = new QueryRequestModel { Input = sql, Dialect = dialect };
            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => _databricksRepository.ExecuteQuery(connection, req, token),
                "postgres" or "postgresql" => _postgresRepository.ExecutePostgresQueryAsync(connection, req, token),
                "mysql" or "mariadb" or "clickhouse" => _mysqlRepository.ExecuteMySqlQueryAsync(connection, req, token),
                "oracledb" => _oraclRepository.ExecuteOracleQueryAsync(connection, req, token),
                "mssql" => _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, req, token),
                "sqlserver" => _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, req, token),
                "snowflake" => _snowflakeRepository.ExecuteQuery(connection, req, token),
                "bigquery" => _bigQueryRepository.ExecuteQuery(connection, req, token),
                _ => throw new NotSupportedException($"DB {connection.Type} not supported."),
            };
        } 

        private void SanitizeAndEnrich(QueryModel model, SqlGenerationPayload payload)
        {
            if (model?.Output?.Rows?.Data == null || !model.Output.Rows.Data.Any()) return;

            var cols = model.Output.Columns.Data;
            var rows = model.Output.Rows.Data;

            // 1. COLUMN TAGGING (Metadata) - This part is fine (O(C))
            for (int i = 0; i < cols.Count; i++)
            {
                var col = cols[i];
                string nameLower = col.Name.ToLowerInvariant();
                string typeLower = col.Type?.ToLowerInvariant() ?? "";

                col.Kind = "Dimension";
                col.Format = "String";

                if (typeLower.Contains("date") || typeLower.Contains("time") || nameLower.Contains("date"))
                {
                    col.Kind = "Time";
                    col.Format = "Date";
                }
                else if (typeLower.Contains("int") || typeLower.Contains("decimal") || typeLower.Contains("double") ||
                         typeLower.Contains("float") || typeLower.Contains("number") || typeLower.Contains("money") ||
                         typeLower.Contains("numeric") || typeLower.Contains("real"))
                {
                    col.Kind = "Metric";
                    // Heuristic Formatting
                    if (System.Text.RegularExpressions.Regex.IsMatch(nameLower, "revenue|cost|price|amount|spend|sales|fee|fare|yield|income|expense|budget|profit")
                        && !System.Text.RegularExpressions.Regex.IsMatch(nameLower, "count|events|qty|quantity|units"))
                        col.Format = "Currency";
                    else if (nameLower.Contains("percent") || nameLower.Contains("rate") || nameLower.Contains("share") || nameLower.Contains("%"))
                        col.Format = "Percent";
                    else
                        col.Format = "Number";
                }

                if (payload.VisualPattern == "Geospatial")
                {
                    if (Helpers.ColumnClassifier.IsGeoLatitude(nameLower)) col.Kind = "Latitude";
                    if (Helpers.ColumnClassifier.IsGeoLongitude(nameLower)) col.Kind = "Longitude";
                }
            }

            // 2. DATA NORMALIZATION (Optimized)
            // Use Parallel.For only if you have massive datasets (e.g. > 10k rows), 
            // otherwise a standard for loop avoids thread overhead. 
            // Standard loop is safer for List<List<object>> modifications.
            int colCount = cols.Count;

            for (int r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                // Cache the row count to avoid re-evaluating if possible, though List.Count is fast.
                int rowCellCount = row.Count;

                for (int c = 0; c < rowCellCount; c++)
                {
                    if (c >= colCount) break;

                    // Pass the kind directly to avoid dictionary lookups or property access overhead
                    row[c] = NormalizeValue(row[c], cols[c].Kind);
                }
            }
        }

        private object NormalizeValue(object raw, string kind)
        {
            if (raw == null || raw is DBNull) return null;

            // 1. FAST PATH: Check Native Types first (Avoids ToString allocation)
            if (kind == "Metric" || kind == "Latitude" || kind == "Longitude")
            {
                if (raw is double d) return d;
                if (raw is decimal dec) return (double)dec;
                if (raw is int i) return (double)i;
                if (raw is long l) return (double)l;
                if (raw is float f) return (double)f;

                // Handle JsonElement (System.Text.Json specific)
                if (raw is JsonElement je && je.ValueKind == JsonValueKind.Number)
                    return je.GetDouble();
            }
            else if (kind == "Time")
            {
                // a UTC midnight ("2024-01-01T00:00Z") is that day, not the previous evening in server time
                if (raw is DateTime dt) return (dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : dt).ToString("yyyy-MM-dd");
                if (raw is DateTimeOffset dto) return dto.UtcDateTime.ToString("yyyy-MM-dd");
            }

            // 2. SLOW PATH: String parsing (Only if native check failed)
            string strVal = raw.ToString();

            if (kind == "Metric" || kind == "Latitude" || kind == "Longitude")
            {
                // OPTIMIZATION: Use TryParse with NumberStyles instead of LINQ string cleaning
                // NumberStyles.Any handles currency symbols ($), parentheses (), and commas (,)
                if (double.TryParse(strVal, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double result))
                {
                    return result;
                }
                return 0.0;
            }
            else if (kind == "Time")
            {
                if (Helpers.ViewBuilderHelper.LooksLikeDate(strVal) && DateTime.TryParse(strVal, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out DateTime dtParsed))
                {
                    return dtParsed.ToString("yyyy-MM-dd");
                }
            }

            return strVal;
        }
         
    }
}