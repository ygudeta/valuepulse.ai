using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Repository;

namespace Valuepulse.Backend.Agents.Tools
{
    public class DataQualityCheckTool : ITool
    {
        public string Name => "data_quality_check_tool";
        public string Description => "Performs a quick, automated data quality check on specified tables before generating a query.";
        public string GetParametersSchema() => @"{ ""tables_to_check"": ""A list of table names to perform quality checks on."" }";

        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oraclRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;

        // Define thresholds
        private const double NULL_PERCENTAGE_THRESHOLD = 30.0;
        private const double LOW_CARDINALITY_THRESHOLD = 1.0;

        public DataQualityCheckTool(MySQLRepository mysqlRepository, PostgresRepository postgresRepository, OracleRepository oraclRepository, DatabricksRepository databricksRepository, SQLServerRepository sqlServerRepository, SnowflakeRepository snowflakeRepository, BigQueryRepository bigQueryRepository)
        {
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
            if (!parameters.TryGetValue("tables_to_check", out var tablesObj) || !(tablesObj is List<string> tableNames))
            {
                if (tablesObj is System.Text.Json.JsonElement jsonElement)
                {
                    tableNames = System.Text.Json.JsonSerializer.Deserialize<List<string>>(jsonElement.GetRawText());
                }
                else
                {
                    return new List<DataQualityWarning>();
                }
            }

            var warnings = new List<DataQualityWarning>();
            var dialect = context.SqlState.Dialect;

            foreach (var tableName in tableNames)
            {
                var tableMeta = context.ScopedMetadata.FirstOrDefault(t => t.TableVertex.FullName.Equals(tableName, StringComparison.OrdinalIgnoreCase));
                if (tableMeta == null) continue;

                foreach (var column in tableMeta.ColumnVertices)
                {
                    // Check for high percentage of null values
                    var nullCheckSql = $"SELECT CAST(SUM(CASE WHEN {Quote(column.Name, dialect)} IS NULL THEN 1 ELSE 0 END) * 100.0 / COUNT(*) AS NUMERIC(10,2)) FROM {Quote(tableName, dialect)}";
                    var nullResult = await ExecuteScalarAsync(context, nullCheckSql);
                    if (nullResult > NULL_PERCENTAGE_THRESHOLD)
                    {
                        warnings.Add(new DataQualityWarning
                        {
                            TableName = tableName,
                            ColumnName = column.Name,
                            IssueType = "High Null Percentage",
                            Message = $"The column '{column.Name}' is {nullResult:F1}% empty. Results may be incomplete."
                        });
                    }
                }
            }

            return warnings;
        }

        private async Task<double> ExecuteScalarAsync(OrchestrationContext context, string sql)
        {
            try
            {
                var queryModel = await ExecuteSqlAsync(context.Connection, sql, context.SqlState.Dialect, CancellationToken.None);
                if (queryModel.Success && queryModel.Output?.Rows?.Data?.Any() == true)
                {
                    return Convert.ToDouble(queryModel.Output.Rows.Data[0][0]);
                }
            }
            catch (Exception) { /* ignored */ }
            return 0.0;
        }

        private string Quote(string name, string dialect) => dialect switch
        {
            "postgres" or "snowflake" or "oracle" => $"\"{name}\"",
            "mysql" or "databricks" or "bigquery" => $"`{name}`",
            "sqlserver" or "mssql" => $"[{name}]",
            _ => name
        };

        private Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken cancellationToken)
        {
            var request = new QueryRequestModel { Input = sql, Dialect = dialect };
            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => _databricksRepository.ExecuteQuery(connection, request, cancellationToken),
                "postgres" or "postgresql" => _postgresRepository.ExecutePostgresQueryAsync(connection, request, cancellationToken),
                "mysql" or "mariadb" or "clickhouse" => _mysqlRepository.ExecuteMySqlQueryAsync(connection, request, cancellationToken),
                "oracledb" => _oraclRepository.ExecuteOracleQueryAsync(connection, request, cancellationToken),
                "mssql" => _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "sqlserver" => _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "snowflake" => _snowflakeRepository.ExecuteQuery(connection, request, cancellationToken),
                "bigquery" => _bigQueryRepository.ExecuteQuery(connection, request, cancellationToken),
                _ => throw new NotSupportedException($"Database type {connection.Type} is not supported."),
            };
        }
    }

    public class DataQualityWarning
    {
        public string TableName { get; set; }
        public string ColumnName { get; set; }
        public string IssueType { get; set; }
        public string Message { get; set; }
    }
}