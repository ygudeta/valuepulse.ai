using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.BI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Repository.Graph;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Executes parallel queries to fetch distinct values for global dashboard filters.
    /// </summary>
    public class FilterHydrationService
    {
        private readonly ILogger<FilterHydrationService> _logger;
        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oraclRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;
        private readonly ArangoGraphService _arangoGraphService;

        public FilterHydrationService(
            ILogger<FilterHydrationService> logger,
            MySQLRepository mysqlRepository,
            PostgresRepository postgresRepository,
            OracleRepository oraclRepository,
            DatabricksRepository databricksRepository,
            SQLServerRepository sqlServerRepository,
            SnowflakeRepository snowflakeRepository,
            BigQueryRepository bigQueryRepository,
            ArangoGraphService arangoGraphService)
        {
            _logger = logger;
            _mysqlRepository = mysqlRepository;
            _postgresRepository = postgresRepository;
            _oraclRepository = oraclRepository;
            _databricksRepository = databricksRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
            _arangoGraphService = arangoGraphService;
        }

        public async Task<List<HydratedFilter>> HydrateFiltersAsync(
            List<GlobalFilterDefinition> filters,
            OrchestrationContext context)
        {
            if (filters == null || !filters.Any())
            {
                return new List<HydratedFilter>();
            }

            var tasks = filters.Select(filter => FetchValuesForFilter(filter, context));
            var results = await Task.WhenAll(tasks);

            return results.Where(r => r != null).ToList();
        }

        //private async Task<HydratedFilter> FetchValuesForFilter(GlobalFilterDefinition filter, OrchestrationContext context)
        //{
        //    var target = filter.SemanticTarget;

        //    // Safety: Ensure metadata exists for this table
        //    var tableMetadata = context.ScopedMetadata?.FirstOrDefault(t => t.TableVertex.Key == target.TableId);

        //    if (tableMetadata == null || string.IsNullOrEmpty(target.ColumnName))
        //    {
        //        _logger.LogWarning($"Filter '{filter.Id}' has an incomplete semantic target or missing metadata. Skipping hydration.");
        //        return new HydratedFilter { Definition = filter, AvailableValues = new List<string>() };
        //    }

        //    try
        //    {
        //        // 1. Identify Platform and Normalize
        //        // Assumes context.Connection.PlatformName is populated (e.g., "mssql", "snowflake", "postgres")
        //        string platform = context.Connection.PlatformName?.ToLowerInvariant().Trim() ?? "generic";
        //        string tableName = tableMetadata.TableVertex.FullName;  
        //        string columnName = target.ColumnName;

        //        // 2. Validate Identifier to prevent Injection
        //        if (!IsValidIdentifier(target.TableId) || !IsValidIdentifier(columnName))
        //        {
        //            throw new InvalidOperationException($"Invalid identifier detected in filter target: {target.TableId}.{columnName}");
        //        }

        //        string sql;

        //        // 3. Generate Dialect-Specific SQL
        //        switch (platform?.ToLower())
        //        {
        //            case "mssql":
        //            case "sqlserver":
        //            case "tsql":
        //                // T-SQL: Uses [Brackets] and TOP
        //                string tsqlCol = $"[{columnName}]";
        //                sql = $"SELECT DISTINCT TOP 250 {tsqlCol} FROM {tableName} WHERE {tsqlCol} IS NOT NULL ORDER BY {tsqlCol}";
        //                break;

        //            case "mysql":
        //            case "mariadb":
        //                // MySQL: Uses backticks and LIMIT
        //                string mysqlCol = $"`{columnName}`";
        //                sql = $"SELECT DISTINCT {mysqlCol} FROM {tableName} WHERE {mysqlCol} IS NOT NULL ORDER BY {mysqlCol} LIMIT 250";
        //                break;

        //            case "databricks":
        //            case "spark":
        //                // Spark / Databricks: Uses backticks and LIMIT
        //                string sparkCol = $"`{columnName}`";
        //                sql = $"SELECT DISTINCT {sparkCol} FROM {tableName} WHERE {sparkCol} IS NOT NULL ORDER BY {sparkCol} LIMIT 250";
        //                break;

        //            case "oracle":
        //            case "oracledb":
        //                // Oracle 12c+: Uses double quotes and FETCH NEXT
        //                string oraCol = $"\"{columnName}\"";
        //                sql = $"SELECT DISTINCT {oraCol} FROM {tableName} WHERE {oraCol} IS NOT NULL ORDER BY {oraCol} FETCH NEXT 250 ROWS ONLY";
        //                break;

        //            case "snowflake":
        //            case "postgres":
        //            case "postgresql":
        //            default:
        //                // ANSI-compliant systems
        //                string ansiCol = $"\"{columnName}\"";
        //                sql = $"SELECT DISTINCT {ansiCol} FROM {tableName} WHERE {ansiCol} IS NOT NULL ORDER BY {ansiCol} LIMIT 250";
        //                break;
        //        }

        //        // 4. Map the dialect string for the repository execution
        //        var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);

        //        // 5. Execute
        //        var queryModel = await ExecuteSqlAsync(context.Connection, sql, dialect, CancellationToken.None);

        //        var values = new List<string>();
        //        if (queryModel.Success && queryModel.Output?.Rows?.Data != null)
        //        {
        //            foreach (var row in queryModel.Output.Rows.Data)
        //            {
        //                // Safety: Check for DBNull or null values in the result row
        //                if (row.Count > 0 && row[0] != null && !(row[0] is DBNull))
        //                {
        //                    values.Add(row[0].ToString());
        //                }
        //            }
        //        }
        //        else if (!queryModel.Success)
        //        {
        //            _logger.LogError($"Hydration query failed for filter '{filter.Id}' on platform '{platform}'. Error: {queryModel.ErrorMessage}");
        //        }

        //        return new HydratedFilter
        //        {
        //            Definition = filter,
        //            AvailableValues = values
        //        };
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, $"Critical error while hydrating filter '{filter.Id}'.");
        //        return new HydratedFilter { Definition = filter, AvailableValues = new List<string>() };
        //    }
        //}


        private async Task<HydratedFilter> FetchValuesForFilter(GlobalFilterDefinition filter, OrchestrationContext context)
        {
            var target = filter.SemanticTarget;
            if (string.IsNullOrEmpty(target?.ColumnName))
            {
                _logger.LogWarning("Filter '{FilterId}' has no column name. Skipping.", filter.Id);
                return new HydratedFilter { Definition = filter, AvailableValues = new List<string>() };
            }

            try
            {
                string platform = context.Connection.PlatformName?.ToLowerInvariant().Trim() ?? "generic";
                string rawColumn = target.ColumnName;
                bool isExpression = rawColumn.Contains("(") || rawColumn.Contains(" ");
                string colExpr = QuoteColumnForPlatform(rawColumn, isExpression, platform);

                string sql = null;
                Func<string, string> fromSource = null;

                // Path 1: Physical table — metadata exists in ScopedMetadata
                var tableMetadata = context.ScopedMetadata?.FirstOrDefault(t => t.TableVertex.Key == target.TableId);
                if (tableMetadata != null)
                {
                    sql = BuildDistinctSql(colExpr, tableMetadata.TableVertex.FullName, platform);
                    var tableName = tableMetadata.TableVertex.FullName;
                    fromSource = select => $"SELECT {select} FROM {tableName}";
                }

                // Path 2: Direct virtual source — filter targets a CTE table ID directly
                if (sql == null &&
                    context.VirtualQueryDefinitions != null &&
                    context.VirtualQueryDefinitions.TryGetValue(target.TableId, out var cteSql))
                {
                    sql = BuildDistinctSqlWithCte(colExpr, cteSql, platform);
                    fromSource = WithCte(cteSql);
                }

                // Path 3: Reverse lookup — filter targets a physical table that backs a virtual CTE
                if (sql == null && context.VirtualToPhysicalTableMap != null)
                {
                    var virtualEntry = context.VirtualToPhysicalTableMap
                        .FirstOrDefault(kvp => string.Equals(kvp.Value, target.TableId, StringComparison.OrdinalIgnoreCase));

                    if (!string.IsNullOrEmpty(virtualEntry.Key) &&
                        context.VirtualQueryDefinitions != null &&
                        context.VirtualQueryDefinitions.TryGetValue(virtualEntry.Key, out var backingCteSql))
                    {
                        sql = BuildDistinctSqlWithCte(colExpr, backingCteSql, platform);
                        fromSource = WithCte(backingCteSql);
                    }
                }

                if (sql == null)
                {
                    _logger.LogWarning("Filter '{FilterId}' has no resolvable data source (TableId: {TableId}). Skipping.", filter.Id, target.TableId);
                    return new HydratedFilter { Definition = filter, AvailableValues = new List<string>() };
                }

                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);
                var queryModel = await ExecuteSqlAsync(context.Connection, sql, dialect, CancellationToken.None);

                var values = new List<string>();
                if (queryModel.Success && queryModel.Output?.Rows?.Data != null)
                {
                    foreach (var row in queryModel.Output.Rows.Data)
                    {
                        if (row.Count > 0 && row[0] != null && !(row[0] is DBNull))
                        {
                            values.Add(row[0].ToString());
                        }
                    }
                }

                var hydrated = new HydratedFilter { Definition = filter, AvailableValues = values };

                // A date column is a range, not a list: the distinct list stops at 250 days, so ask for the full span.
                if (IsDateFilter(filter, values) && fromSource != null)
                {
                    hydrated.IsDate = true;
                    var span = await ExecuteSqlAsync(
                        context.Connection,
                        fromSource($"MIN({colExpr}), MAX({colExpr})"),
                        dialect,
                        CancellationToken.None);
                    var row = span.Success ? span.Output?.Rows?.Data?.FirstOrDefault() : null;
                    hydrated.Min = row?.Count > 0 ? ToIsoDate(row[0]) : values.FirstOrDefault()?.Substring(0, 10);
                    hydrated.Max = row?.Count > 1 ? ToIsoDate(row[1]) : null;
                }

                return hydrated;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Critical error while hydrating filter '{FilterId}'.", filter.Id);
                return new HydratedFilter { Definition = filter, AvailableValues = new List<string>() };
            }
        }

        private static Func<string, string> WithCte(string cteSql)
        {
            var cleanCte = cteSql?.Trim().TrimEnd(';').Trim();
            return select => $"WITH filter_cte AS ({cleanCte}) SELECT {select} FROM filter_cte";
        }

        private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}([ T].*)?$", RegexOptions.Compiled);

        /// <summary>
        /// A filter on a date/timestamp column, or one whose values are all ISO dates (day level). A month or year
        /// column ("2024-01", 2024) stays a list.
        /// </summary>
        public static bool IsDateFilter(GlobalFilterDefinition filter, List<string> values)
        {
            var type = filter.SemanticTarget?.DataType?.ToLowerInvariant() ?? "";
            var allDates = values.Count > 0 && values.All(v => IsoDate.IsMatch(v ?? ""));
            return allDates || ((type.Contains("date") || type.Contains("timestamp")) && values.Count == 0);
        }

        private static string ToIsoDate(object value) => value switch
        {
            null or DBNull => null,
            DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeOffset d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => DateTime.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : value.ToString()
        };

        private static string QuoteColumnForPlatform(string rawColumn, bool isExpression, string platform)
        {
            if (isExpression) return rawColumn;
            return platform switch
            {
                "mssql" or "sqlserver" or "tsql" => $"[{rawColumn}]",
                "mysql" or "mariadb" or "clickhouse" or "databricks" or "spark" => $"`{rawColumn}`",
                _ => $"\"{rawColumn}\""
            };
        }

        private static string BuildDistinctSql(string colExpr, string tableName, string platform)
        {
            return platform switch
            {
                "mssql" or "sqlserver" or "tsql" =>
                    $"SELECT DISTINCT TOP 250 {colExpr} FROM {tableName} WHERE {colExpr} IS NOT NULL ORDER BY {colExpr}",
                "oracle" or "oracledb" =>
                    $"SELECT DISTINCT {colExpr} FROM {tableName} WHERE {colExpr} IS NOT NULL ORDER BY {colExpr} FETCH NEXT 250 ROWS ONLY",
                _ =>
                    $"SELECT DISTINCT {colExpr} FROM {tableName} WHERE {colExpr} IS NOT NULL ORDER BY {colExpr} LIMIT 250"
            };
        }

        private static string BuildDistinctSqlWithCte(string colExpr, string cteSql, string platform)
        {
            var cleanCte = cteSql?.Trim().TrimEnd(';').Trim();
            return platform switch
            {
                "mssql" or "sqlserver" or "tsql" =>
                    $"WITH filter_cte AS ({cleanCte}) SELECT DISTINCT TOP 250 {colExpr} FROM filter_cte WHERE {colExpr} IS NOT NULL ORDER BY {colExpr}",
                "oracle" or "oracledb" =>
                    $"WITH filter_cte AS ({cleanCte}) SELECT DISTINCT {colExpr} FROM filter_cte WHERE {colExpr} IS NOT NULL ORDER BY {colExpr} FETCH NEXT 250 ROWS ONLY",
                _ =>
                    $"WITH filter_cte AS ({cleanCte}) SELECT DISTINCT {colExpr} FROM filter_cte WHERE {colExpr} IS NOT NULL ORDER BY {colExpr} LIMIT 250"
            };
        }

        // This helper method mirrors the execution logic from your SqlExecutionTool
        private async Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken cancellationToken)
        {
            var request = new QueryRequestModel { Input = sql, Dialect = dialect };

            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => await _databricksRepository.ExecuteQuery(connection, request, cancellationToken),
                "postgres" or "postgresql" => await _postgresRepository.ExecutePostgresQueryAsync(connection, request, cancellationToken),
                "mysql" or "mariadb" or "clickhouse" => await _mysqlRepository.ExecuteMySqlQueryAsync(connection, request, cancellationToken),
                "oracledb" => await _oraclRepository.ExecuteOracleQueryAsync(connection, request, cancellationToken),
                "mssql" => await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "sqlserver" => await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "snowflake" => await _snowflakeRepository.ExecuteQuery(connection, request, cancellationToken),
                "bigquery" => await _bigQueryRepository.ExecuteQuery(connection, request, cancellationToken),
                _ => throw new NotSupportedException($"Database platform {connection.PlatformName} is not supported for filter hydration."),
            };
        }

        private bool IsValidIdentifier(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier)) return false;
            // A simple check to prevent basic injection. For production, a more robust parser is recommended.
            return !identifier.Contains(';') && !identifier.Contains('\'') && !identifier.Contains("--");
        }
    }

    // This DTO represents the final object sent to the UI
    public class HydratedFilter
    {
        public GlobalFilterDefinition Definition { get; set; }
        public List<string> AvailableValues { get; set; } = new List<string>();
        /// <summary>Date column: shown as a date range (Min..Max, yyyy-MM-dd) instead of a value list.</summary>
        public bool IsDate { get; set; }
        public string Min { get; set; }
        public string Max { get; set; }
    }
}

 



