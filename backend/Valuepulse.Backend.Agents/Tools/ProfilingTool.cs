using System.Text.Json;
using System.Text;
using Valuepulse.Backend.Agents.Agents.Profile;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Tools
{
    public class ProfilingTool : ITool
    {
        public string Name => "profiling_tool";
        public string Description => "Generates detailed statistical profiles for an entire database table or a specific column within it.";
        public string GetParametersSchema() => "{ \"table_name\": \"The name of the table to profile.\", \"column_name\": \"(Optional) The specific column to profile.\" }";

        private readonly OpenAIService _openAIService;
        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oraclRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;

        public ProfilingTool(OpenAIService openAIService, MySQLRepository mysqlRepository, PostgresRepository postgresRepository, OracleRepository oraclRepository, DatabricksRepository databricksRepository, SQLServerRepository sqlServerRepository, SnowflakeRepository snowflakeRepository, BigQueryRepository bigQueryRepository)
        {
            _openAIService = openAIService;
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
            var tableName = parameters.ContainsKey("table_name") ? parameters["table_name"]?.ToString() : null;
            parameters.TryGetValue("column_name", out var columnNameObj);
            var columnName = columnNameObj?.ToString();

            var tableToProfile = ResolveTable(tableName, context);
            if (tableToProfile == null)
            {
                return new RichAgentResult { Summary = $"Sorry, I couldn't find the table named '{tableName}'." };
            }

            if (string.IsNullOrWhiteSpace(columnName))
                return await ProfileTableAsync(context, tableToProfile);
            else
                return await ProfileColumnAsync(context, tableToProfile, columnName);
        }

        private async Task<RichAgentResult> ProfileTableAsync(OrchestrationContext context, TableEmbeddingDto table)
        {
            var fullName = table.TableVertex.FullName;
            var hasPrecomputed = table.ColumnsWithProfiles != null
                && table.ColumnsWithProfiles.Any(cwp => cwp.Profile != null);

            TableProfilingResult profilingResult;

            if (hasPrecomputed)
            {
                profilingResult = BuildFromPrecomputed(table);
            }
            else
            {
                profilingResult = await BuildFromLiveQuery(context, table);
            }

            return new RichAgentResult
            {
                Summary = $"Here is a profile for **{fullName}** ({profilingResult.ColumnProfiles.Count} columns, source: {profilingResult.Source}).",
                MainOutput = profilingResult,
                Suggestions = new List<string>
                {
                    $"Show me sample data from {fullName}",
                    $"Describe the {table.TableVertex.Name} table",
                    profilingResult.ColumnProfiles.FirstOrDefault()?.ColumnName != null
                        ? $"Profile the {profilingResult.ColumnProfiles.First().ColumnName} column in detail"
                        : "List my tables"
                }
            };
        }

        private async Task<OrchestrationResult> ProfileColumnAsync(OrchestrationContext context, TableEmbeddingDto table, string columnName)
        {
            var column = table.ColumnVertices.FirstOrDefault(c => c.Name.Equals(columnName, StringComparison.OrdinalIgnoreCase));
            if (column == null)
                return new OrchestrationResult { Output = $"Sorry, I couldn't find the column '{columnName}' in the table '{table.TableVertex.FullName}'.", ShouldTerminate = true };

            var precomputed = table.ColumnsWithProfiles?
                .FirstOrDefault(cwp => cwp.Profile != null && string.Equals(cwp.Column?.Name, columnName, StringComparison.OrdinalIgnoreCase));

            ColumnProfile profile;
            string source;

            if (precomputed?.Profile != null)
            {
                profile = MapSnapshotToProfile(precomputed.Column, precomputed.Profile);
                source = "pre-computed";
            }
            else
            {
                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);
                var sqlQuery = GenerateColumnProfileQuery(table.TableVertex.FullName, column, dialect);
                var queryResult = await ExecuteSqlAsync(context.Connection, sqlQuery, dialect, CancellationToken.None);

                profile = new ColumnProfile { ColumnName = column.Name, DataType = column.DataType };
                if (queryResult.Output?.Rows?.Data?.Count > 0)
                {
                    var row = queryResult.Output.Rows.Data[0];
                    profile.NullCount = long.TryParse(row[0]?.ToString(), out var nc) ? nc : null;
                    profile.DistinctValues = long.TryParse(row[1]?.ToString(), out var dv) ? dv : null;
                    profile.MinValue = row[2]?.ToString();
                    profile.MaxValue = row[3]?.ToString();
                    profile.AverageValue = double.TryParse(row[4]?.ToString(), out var avg) ? avg : null;
                    profile.StdDev = double.TryParse(row[5]?.ToString(), out var std) ? std : null;
                    profile.P50_Value = row[6]?.ToString();
                }
                source = "live query";
            }

            return new OrchestrationResult
            {
                Output = new RichAgentResult
                {
                    Summary = $"Detailed profile for **{column.Name}** (source: {source}).",
                    MainOutput = new TableProfilingResult
                    {
                        TableName = table.TableVertex.FullName,
                        Source = source,
                        ColumnProfiles = new List<ColumnProfile> { profile }
                    },
                    Suggestions = new List<string>
                    {
                        $"Show me sample data from {table.TableVertex.FullName}",
                        $"Profile the {table.TableVertex.FullName} table"
                    }
                },
                ShouldTerminate = true
            };
        }

        // -------------------------------------------------------------------
        // Pre-computed profile path (from ColumnsWithProfiles / ArangoDB)
        // -------------------------------------------------------------------
        private TableProfilingResult BuildFromPrecomputed(TableEmbeddingDto table)
        {
            var stats = table.TableStatsVertex;
            var latestProfileDate = table.ColumnsWithProfiles
                .Where(cwp => cwp.Profile != null)
                .Select(cwp => cwp.Profile.ProfiledAt)
                .DefaultIfEmpty(DateTime.MinValue)
                .Max();

            var result = new TableProfilingResult
            {
                TableName = table.TableVertex.FullName,
                RowCount = stats?.EstimatedRowCount ?? stats?.LiveRowCount,
                TableSizeBytes = stats?.TableSizeInBytes,
                ProfiledAt = latestProfileDate != DateTime.MinValue ? latestProfileDate : null,
                Source = "pre-computed"
            };

            foreach (var cwp in table.ColumnsWithProfiles)
            {
                if (cwp.Column == null) continue;

                if (cwp.Profile != null)
                {
                    result.ColumnProfiles.Add(MapSnapshotToProfile(cwp.Column, cwp.Profile));
                }
                else
                {
                    result.ColumnProfiles.Add(new ColumnProfile
                    {
                        ColumnName = cwp.Column.Name,
                        DataType = cwp.Column.DataType ?? "unknown"
                    });
                }
            }
            return result;
        }

        private ColumnProfile MapSnapshotToProfile(ColumnVertex col, ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex snap)
        {
            List<FrequentValue> freqValues = null;
            if (!string.IsNullOrWhiteSpace(snap.FrequentValuesJson))
            {
                try
                {
                    freqValues = JsonSerializer.Deserialize<List<FrequentValue>>(snap.FrequentValuesJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch { }
            }

            return new ColumnProfile
            {
                ColumnName = snap.ColumnName ?? col?.Name,
                DataType = col?.DataType ?? "unknown",
                NullCount = snap.NullCount,
                NullPercentage = snap.NullPercentage,
                DistinctValues = snap.DistinctCount,
                Cardinality = snap.Cardinality,
                MinValue = snap.MinValue,
                MaxValue = snap.MaxValue,
                AverageValue = snap.AverageValue,
                StdDev = snap.StdDev,
                P25_Value = snap.P25_Value,
                P50_Value = snap.P50_Value,
                P75_Value = snap.P75_Value,
                AvgLength = snap.AvgLength,
                MinLength = snap.MinLength,
                MaxLength = snap.MaxLength,
                FrequentValues = freqValues
            };
        }

        // -------------------------------------------------------------------
        // Live SQL query path (fallback when no pre-computed profiles exist)
        // -------------------------------------------------------------------
        private async Task<TableProfilingResult> BuildFromLiveQuery(OrchestrationContext context, TableEmbeddingDto table)
        {
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);
            var sqlQuery = GenerateTableProfileQuery(table, dialect);
            var queryResult = await ExecuteSqlAsync(context.Connection, sqlQuery, dialect, CancellationToken.None);

            var result = new TableProfilingResult
            {
                TableName = table.TableVertex.FullName,
                Source = "live query",
                RowCount = table.TableStatsVertex?.EstimatedRowCount
            };

            if (queryResult.Output?.Rows?.Data != null)
            {
                foreach (var row in queryResult.Output.Rows.Data)
                {
                    if (row.Count < 7) continue;
                    result.ColumnProfiles.Add(new ColumnProfile
                    {
                        ColumnName = row[0]?.ToString(),
                        DataType = row[1]?.ToString(),
                        NullCount = long.TryParse(row[2]?.ToString(), out var nc) ? nc : null,
                        DistinctValues = long.TryParse(row[3]?.ToString(), out var dv) ? dv : null,
                        MinValue = row[4]?.ToString(),
                        MaxValue = row[5]?.ToString(),
                        AverageValue = double.TryParse(row[6]?.ToString(), out var av) ? av : null
                    });
                }
            }
            return result;
        }

        private TableEmbeddingDto ResolveTable(string tableName, OrchestrationContext context)
        {
            if (string.IsNullOrEmpty(tableName) || context.ScopedMetadata == null)
                return context.ScopedMetadata?.FirstOrDefault();

            return context.ScopedMetadata.FirstOrDefault(t =>
                string.Equals(t.TableVertex.FullName, tableName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.TableVertex.Name, tableName, StringComparison.OrdinalIgnoreCase) ||
                t.TableVertex.FullName?.ToLowerInvariant()?.Contains(tableName.ToLowerInvariant()) == true);
        }

        private string GenerateTableProfileQuery(TableEmbeddingDto table, string dialect)
        {
            var sb = new StringBuilder();
            var tableRef = SqlIdentifierHelper.QuoteFullNameFromDottedString(table.TableVertex.FullName, dialect);
            var nd = DialectNormalizer.NormalizeForRules(dialect ?? "mysql");
            string varcharCast = GetVarcharCast(nd);
            string numericCast = GetNumericCast(nd);

            for (int i = 0; i < table.ColumnVertices.Count; i++)
            {
                var col = table.ColumnVertices[i];
                var quotedColName = SqlIdentifierHelper.FormatColumnIdentifier(col.Name, dialect);
                var isNumeric = IsNumeric(col.DataType);

                sb.AppendLine($"SELECT");
                sb.AppendLine($"  '{col.Name}' AS column_name,");
                sb.AppendLine($"  '{col.DataType}' AS data_type,");
                sb.AppendLine($"  COUNT(*) - COUNT({quotedColName}) AS null_count,");
                sb.AppendLine($"  COUNT(DISTINCT {quotedColName}) AS distinct_values,");
                sb.AppendLine($"  CAST(MIN({quotedColName}) AS {varcharCast}) AS min_value,");
                sb.AppendLine($"  CAST(MAX({quotedColName}) AS {varcharCast}) AS max_value,");
                if (isNumeric)
                    sb.AppendLine($"  CAST(AVG(CAST({quotedColName} AS {numericCast})) AS {varcharCast}) AS avg_value");
                else
                    sb.AppendLine("  NULL AS avg_value");
                sb.AppendLine($"FROM {tableRef}");

                if (i < table.ColumnVertices.Count - 1)
                    sb.AppendLine("UNION ALL");
            }
            return sb.ToString();
        }

        private string GenerateColumnProfileQuery(string tableName, ColumnVertex column, string dialect)
        {
            var quotedColName = SqlIdentifierHelper.FormatColumnIdentifier(column.Name, dialect);
            var isNumeric = IsNumeric(column.DataType);
            var nd = DialectNormalizer.NormalizeForRules(dialect ?? "mysql");
            string varcharCast = GetVarcharCast(nd);
            string numericCast = GetNumericCast(nd);
            var tableRef = SqlIdentifierHelper.QuoteFullNameFromDottedString(tableName, dialect);

            string percentileFunc = nd switch
            {
                "postgres" or "postgresql" => $"PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY {quotedColName})",
                "tsql" => $"PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY {quotedColName}) OVER ()",
                "snowflake" => $"MEDIAN({quotedColName})",
                "databricks" => $"PERCENTILE({quotedColName}, 0.5)",
                "oracle" => $"MEDIAN({quotedColName})",
                _ => "NULL"
            };

            string stddevFunc = nd switch
            {
                "tsql" => $"STDEV(CAST({quotedColName} AS {numericCast}))",
                _ => $"STDDEV(CAST({quotedColName} AS {numericCast}))"
            };

            var sb = new StringBuilder();
            sb.AppendLine("SELECT");
            sb.AppendLine($"  COUNT(*) - COUNT({quotedColName}) AS null_count,");
            sb.AppendLine($"  COUNT(DISTINCT {quotedColName}) AS distinct_values,");
            sb.AppendLine($"  CAST(MIN({quotedColName}) AS {varcharCast}) AS min_value,");
            sb.AppendLine($"  CAST(MAX({quotedColName}) AS {varcharCast}) AS max_value,");
            sb.AppendLine(isNumeric ? $"  AVG(CAST({quotedColName} AS {numericCast})) AS avg_value," : "  NULL AS avg_value,");
            sb.AppendLine(isNumeric ? $"  {stddevFunc} AS std_dev," : "  NULL AS std_dev,");
            sb.AppendLine(isNumeric ? $"  CAST(({percentileFunc}) AS {varcharCast}) AS p50_value" : "  NULL AS p50_value");
            sb.AppendLine($"FROM {tableRef}");

            return sb.ToString();
        }

        private string BuildTargetDetectionPrompt(string message, List<TableEmbeddingDto> metadata)
        {
            var schema = string.Join("\n", metadata.Select(t =>
                $"- Table: {t.TableVertex.FullName} (Columns: {string.Join(", ", t.ColumnVertices.Select(c => c.Name))})"
            ));

            return $@"
                You are an entity extraction agent. Your job is to identify the table and optionally the column the user wants to profile.

                # Database Schema
                {schema}

                # User Message
                ""{message}""

                # Task
                Analyze the user message and identify the target table and column for profiling.
                - If the user mentions a specific column, return both the table and column name.
                - If the user only mentions a table or says 'profile the data', return only the table name.
                - Prioritize the table name explicitly mentioned by the user.
                - If no specific table is mentioned, return the first table from the schema.

                Return a single JSON object with the keys ""table_name"" and ""column_name"". `column_name` should be null if not specified.

                # Example 1 (User: 'profile the orders table')
                {{ ""table_name"": ""public.orders"", ""column_name"": null }}

                # Example 2 (User: 'tell me about the revenue column in the sales table')
                {{ ""table_name"": ""public.sales"", ""column_name"": ""revenue"" }}
            ";
        }

        private (string TableName, string ColumnName) ParseTargetDetectionResponse(string rawJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                var root = doc.RootElement;
                var tableName = root.TryGetProperty("table_name", out var tableElem) ? tableElem.GetString() : null;
                var colName = root.TryGetProperty("column_name", out var colElem) && colElem.ValueKind != JsonValueKind.Null ? colElem.GetString() : null;
                return (tableName, colName);
            }
            catch
            {
                return (null, null);
            }
        }

        private static string GetVarcharCast(string dialect)
        {
            return dialect switch
            {
                "oracle" => "VARCHAR2(255)",
                "databricks" => "STRING",
                _ => "VARCHAR(255)"
            };
        }

        private static string GetNumericCast(string dialect)
        {
            return dialect switch
            {
                "databricks" => "DOUBLE",
                _ => "NUMERIC(18, 5)"
            };
        }

        private bool IsNumeric(string dataType)
        {
            if (string.IsNullOrWhiteSpace(dataType)) return false;
            var dt = dataType.ToLowerInvariant();
            return dt.Contains("int") || dt.Contains("double") || dt.Contains("float")
                || dt.Contains("decimal") || dt.Contains("numeric") || dt.Contains("number")
                || dt.Contains("money") || dt.Contains("real") || dt.Contains("bigint");
        }

        private async Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken cancellationToken)
        {
            var request = new QueryRequestModel { Input = sql, Dialect = dialect };
            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => await _databricksRepository.ExecuteQuery(connection, request, cancellationToken),
                "postgres" or "postgresql" => await _postgresRepository.ExecutePostgresQueryAsync(connection, request, cancellationToken),
                "mysql" or "mariadb" or "clickhouse" => await _mysqlRepository.ExecuteMySqlQueryAsync(connection, request, cancellationToken),
                "oracle" or "oracledb" => await _oraclRepository.ExecuteOracleQueryAsync(connection, request, cancellationToken),
                "mssql" or "sqlserver" => await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "snowflake" => await _snowflakeRepository.ExecuteQuery(connection, request, cancellationToken),
                "bigquery" => await _bigQueryRepository.ExecuteQuery(connection, request, cancellationToken),
                _ => throw new NotSupportedException($"Database type {connection.PlatformName} is not supported."),
            };
        }

    }

    // You would also move the supporting classes like TableProfilingResult and ColumnProfile here.
}