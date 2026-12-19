using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Repository;

namespace Valuepulse.Backend.Agents.Agents.Profile
{
    public class TableProfilingResult
    {
        public string TableName { get; set; }
        public long? RowCount { get; set; }
        public long? TableSizeBytes { get; set; }
        public DateTime? ProfiledAt { get; set; }
        public string Source { get; set; }
        public List<ColumnProfile> ColumnProfiles { get; set; } = new List<ColumnProfile>();
    }

    public class ColumnProfile
    {
        public string ColumnName { get; set; }
        public string DataType { get; set; }
        public long? NullCount { get; set; }
        public double? NullPercentage { get; set; }
        public long? DistinctValues { get; set; }
        public double? Cardinality { get; set; }
        public string MinValue { get; set; }
        public string MaxValue { get; set; }
        public double? AverageValue { get; set; }
        public double? StdDev { get; set; }
        public string P25_Value { get; set; }
        public string P50_Value { get; set; }
        public string P75_Value { get; set; }
        public double? AvgLength { get; set; }
        public int? MinLength { get; set; }
        public int? MaxLength { get; set; }
        public List<FrequentValue> FrequentValues { get; set; }
    }

    public class FrequentValue
    {
        public string Value { get; set; }
        public long Count { get; set; }
    }


    public class ProfilingAgent : IAgentCommand
    {
        private readonly OpenAIService _openAIService;
        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oraclRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;

        public ProfilingAgent(OpenAIService openAIService, MySQLRepository mysqlRepository, PostgresRepository postgresRepository, OracleRepository oraclRepository, DatabricksRepository databricksRepository, SQLServerRepository sqlServerRepository, SnowflakeRepository snowflakeRepository, BigQueryRepository bigQueryRepository)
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

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            // Step 1: Use LLM to intelligently detect the user's target (table or column)
            var targetDetectionPrompt = BuildTargetDetectionPrompt(context.Message, context.ScopedMetadata);
            var rawTargetResponse = await _openAIService.GetChatCompletionAsync(targetDetectionPrompt, context.AiFor("profiling-agent", "Profiling Agent", "tier2"));
            var target = ParseTargetDetectionResponse(rawTargetResponse);

            var tableToProfile = context.ScopedMetadata.FirstOrDefault(t => t.TableVertex.FullName.Equals(target.TableName, StringComparison.OrdinalIgnoreCase));

            if (tableToProfile == null)
            {
                return new OrchestrationResult { Output = "Sorry, I couldn't find the table you mentioned. You can ask me to 'list all tables'.", ShouldTerminate = true };
            }

            // Step 2: Choose the profiling strategy based on whether a column was specified
            if (string.IsNullOrWhiteSpace(target.ColumnName))
            {
                return await ProfileTableAsync(context, tableToProfile);
            }
            else
            {
                return await ProfileColumnAsync(context, tableToProfile, target.ColumnName);
            }
        }

        private async Task<OrchestrationResult> ProfileTableAsync(OrchestrationContext context, TableEmbeddingDto table)
        {
            var dialect = context.Connection.PlatformName?.ToLowerInvariant() ?? "mysql";
            var sqlQuery = GenerateTableProfileQuery(table, dialect);

            var queryResult = await ExecuteSqlAsync(context.Connection, sqlQuery, dialect, CancellationToken.None);

            // Convert the raw table result into a structured object
            var profilingResult = new TableProfilingResult { TableName = table.TableVertex.FullName };
            if (queryResult.Output?.Rows?.Data != null)
            {
                foreach (var row in queryResult.Output.Rows.Data)
                {
                    profilingResult.ColumnProfiles.Add(new ColumnProfile
                    {
                        ColumnName = row[0]?.ToString(),
                        DataType = row[1]?.ToString(),
                        NullCount = long.TryParse(row[2]?.ToString(), out var nc) ? nc : null,
                        DistinctValues = long.TryParse(row[3]?.ToString(), out var dv) ? dv : null,
                        MinValue = row[4]?.ToString(),
                        MaxValue = row[5]?.ToString(),
                        AverageValue = double.TryParse(row[6]?.ToString(), out var avg) ? avg : null
                    });
                }
            }

            return new OrchestrationResult
            {
                Output = new RichAgentResult
                {
                    Summary = $"Here is a profile for the **{table.TableVertex.FullName}** table.",
                    MainOutput = profilingResult, // Send the structured result
                    Suggestions = new List<string> { $"Show me the first 10 rows of {table.TableVertex.Name}", $"Profile the [column_name] column in {table.TableVertex.Name}" }
                },
                ShouldTerminate = true
            };
        }

        private async Task<OrchestrationResult> ProfileColumnAsync(OrchestrationContext context, TableEmbeddingDto table, string columnName)
        {
            var column = table.ColumnVertices.FirstOrDefault(c => c.Name.Equals(columnName, StringComparison.OrdinalIgnoreCase));
            if (column == null)
            {
                return new OrchestrationResult { Output = $"Sorry, I couldn't find the column '{columnName}' in the table '{table.TableVertex.FullName}'.", ShouldTerminate = true };
            }

            var dialect = context.Connection.PlatformName?.ToLowerInvariant() ?? "mysql";
            var sqlQuery = GenerateColumnProfileQuery(table.TableVertex.FullName, column, dialect);

            var queryResult = await ExecuteSqlAsync(context.Connection, sqlQuery, dialect, CancellationToken.None);

            // Convert the single-row result into a structured object
            var profile = new ColumnProfile { ColumnName = column.Name, DataType = column.DataType };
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

            return new OrchestrationResult
            {
                Output = new RichAgentResult
                {
                    Summary = $"Here is a detailed profile for the **{column.Name}** column.",
                    MainOutput = new TableProfilingResult { TableName = table.TableVertex.FullName, ColumnProfiles = new List<ColumnProfile> { profile } }, // Use the same structure for consistency
                    Suggestions = new List<string> { $"Show the top 10 most frequent values in {column.Name}", $"What is the distribution of values for {column.Name}?" }
                },
                ShouldTerminate = true
            };
        }

        private string GenerateTableProfileQuery(TableEmbeddingDto table, string dialect)
        {
            var sb = new StringBuilder();
            var tableRef = SqlIdentifierHelper.QuoteFullNameFromDottedString(table.TableVertex.FullName, dialect);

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
                sb.AppendLine($"  CAST(MIN({quotedColName}) AS VARCHAR(255)) AS min_value,");
                sb.AppendLine($"  CAST(MAX({quotedColName}) AS VARCHAR(255)) AS max_value,");
                if (isNumeric)
                {
                    sb.AppendLine($"  CAST(AVG(CAST({quotedColName} AS NUMERIC(18, 5))) AS VARCHAR(255)) AS avg_value");
                }
                else
                {
                    sb.AppendLine("  NULL AS avg_value");
                }
                sb.AppendLine($"FROM {tableRef}");

                if (i < table.ColumnVertices.Count - 1)
                {
                    sb.AppendLine("UNION ALL");
                }
            }
            return sb.ToString();
        }

        private string GenerateColumnProfileQuery(string tableName, ColumnVertex column, string dialect)
        {
            var quotedColName = SqlIdentifierHelper.FormatColumnIdentifier(column.Name, dialect);
            var isNumeric = IsNumeric(column.DataType);
            var nd = DialectNormalizer.NormalizeForRules(dialect ?? "mysql");
            var tableRef = SqlIdentifierHelper.QuoteFullNameFromDottedString(tableName, dialect);

            // Percentile functions vary wildly between dialects. This is a simplified version.
            // For production, you'd need a more complex switch statement for each dialect's percentile function.
            string percentileFunc = nd switch
            {
                "postgres" or "postgresql" => $"PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY {quotedColName})",
                "tsql" => $"PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY {quotedColName}) OVER ()",
                "snowflake" => $"MEDIAN({quotedColName})",
                _ => $"NULL" // Default for MySQL, Oracle, etc., which require more complex queries
            };

            var sb = new StringBuilder();
            sb.AppendLine("SELECT");
            sb.AppendLine($"  COUNT(*) - COUNT({quotedColName}) AS null_count,");
            sb.AppendLine($"  COUNT(DISTINCT {quotedColName}) AS distinct_values,");
            sb.AppendLine($"  CAST(MIN({quotedColName}) AS VARCHAR(255)) AS min_value,");
            sb.AppendLine($"  CAST(MAX({quotedColName}) AS VARCHAR(255)) AS max_value,");
            sb.AppendLine(isNumeric ? $"  CAST(AVG(CAST({quotedColName} AS NUMERIC(18, 5))) AS DOUBLE PRECISION) AS avg_value," : "  NULL AS avg_value,");
            sb.AppendLine(isNumeric ? $"  CAST(STDDEV(CAST({quotedColName} AS NUMERIC(18, 5))) AS DOUBLE PRECISION) AS std_dev," : "  NULL AS std_dev,");
            sb.AppendLine(isNumeric ? $"  CAST(({percentileFunc}) AS VARCHAR(255)) as p50_value" : "  NULL as p50_value");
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

        private bool IsNumeric(string dataType)
        {
            if (string.IsNullOrWhiteSpace(dataType)) return false;
            var lowerDataType = dataType.ToLower();
            return lowerDataType.Contains("int") || lowerDataType.Contains("double") || lowerDataType.Contains("float") || lowerDataType.Contains("decimal") || lowerDataType.Contains("numeric");
        }


        private async Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken cancellationToken)
        {
            var request = new QueryRequestModel { Input = sql, Dialect = dialect };
            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => await _databricksRepository.ExecuteQuery(connection, request, cancellationToken),
                "postgres" or "postgresql" => await _postgresRepository.ExecutePostgresQueryAsync(connection, request, cancellationToken),
                "mysql" or "mariadb" or "clickhouse" => await _mysqlRepository.ExecuteMySqlQueryAsync(connection, request, cancellationToken),
                "oracle" => await _oraclRepository.ExecuteOracleQueryAsync(connection, request, cancellationToken),
                "mssql" => await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "sqlserver" => await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "snowflake" => await _snowflakeRepository.ExecuteQuery(connection, request, cancellationToken),
                "bigquery" => await _bigQueryRepository.ExecuteQuery(connection, request, cancellationToken),
                _ => throw new NotSupportedException($"Database type {connection.Type} is not supported."),
            };
        }
    }
}