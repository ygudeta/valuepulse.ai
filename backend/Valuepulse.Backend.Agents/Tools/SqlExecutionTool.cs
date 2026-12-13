using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Repository;

namespace Valuepulse.Backend.Agents.Tools
{
    public class SqlExecutionTool : ITool
    {
        public string Name => "sql_execution_tool";
        public string Description => "Executes a read-only SQL query against the connected database and returns the result in a structured format.";
        public string GetParametersSchema() => "{ \"sql\": \"The valid, read-only SQL query to execute.\" }";

        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oraclRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;
        private readonly SuggestionTool _suggestionTool;

        public SqlExecutionTool(
            MySQLRepository mysqlRepository,
            PostgresRepository postgresRepository,
            OracleRepository oraclRepository,
            DatabricksRepository databricksRepository,
            SQLServerRepository sqlServerRepository,
            SnowflakeRepository snowflakeRepository,
            BigQueryRepository bigQueryRepository,
            SuggestionTool suggestionTool)
        {
            _mysqlRepository = mysqlRepository;
            _postgresRepository = postgresRepository;
            _oraclRepository = oraclRepository;
            _databricksRepository = databricksRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
            _suggestionTool = suggestionTool;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var sql = parameters["sql"].ToString();
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);
            context.SqlState.LastExecutedSql = sql;

            // Execute via Repository
            // NOTE: Requires Repositories to capture exceptions and return QueryModel with Success=false
            var queryModel = await ExecuteSqlAsync(context.Connection, sql, dialect, CancellationToken.None);

            //  Fail Early Logic ---
            if (queryModel.Success == false)
            {
                // Return a result that indicates failure so the Agent can detect it
                return new RichAgentResult
                {
                    MainOutput = new SqlGenerationResult
                    {
                        Sql = sql,
                        QueryResult = queryModel // Contains ErrorMessage
                    },
                    Summary = "Execution Failed",
                    ComplexSuggestions = new List<ValuePulse.Backend.API.Hubs.Mapper.FormatCompoundBaseDto>(),
                    Suggestions = new List<string>()
                };
            }
            // -----------------------------

            // If Success, proceed with formatting
            if (queryModel.Output?.Rows?.Data != null)
            {
                FormatQueryResults(queryModel.Output.Rows.Data);
            }

            var suggestionSummary = string.Empty;
            var suggestionComponents = new List<ValuePulse.Backend.API.Hubs.Mapper.FormatCompoundBaseDto>();

            if (queryModel.Output?.Rows?.Data?.Any() == true)
            {
                var sampleData = queryModel.Output.Rows.Data.Take(5);
                var sampleDataJson = JsonSerializer.Serialize(sampleData);

                var suggestionParams = new Dictionary<string, object>
                {
                    { "sample_data", sampleDataJson },
                    { "user_request", context.Message }
                };

                try
                {
                    if (await _suggestionTool.ExecuteAsync(suggestionParams, context) is StructuredSuggestionResult structuredResult)
                    {
                        suggestionSummary = structuredResult.Summary;
                        suggestionComponents = structuredResult.SuggestionComponents;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error generating suggestions: {ex.Message}");
                    // Fail gracefully, returning an empty set of suggestions
                    suggestionSummary = string.Empty;
                    suggestionComponents = new List<ValuePulse.Backend.API.Hubs.Mapper.FormatCompoundBaseDto>();
                }
            }

            return new RichAgentResult
            {
                MainOutput = new SqlGenerationResult { Sql = sql, QueryResult = queryModel },
                Summary = suggestionSummary,
                ComplexSuggestions = suggestionComponents
            };
        }
        private void FormatQueryResults(List<List<object>> rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                for (int j = 0; j < rows[i].Count; j++)
                {
                    rows[i][j] = FormatCell(rows[i][j]);
                }
            }
        }

        private object FormatCell(object cell)
        {
            if (cell == null)
                return null;

            if (decimal.TryParse(cell.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal decimalValue))
            {
                // shares and rates (0..1) keep 4 decimals: 0.0567 is 5.67%, not 6%; larger values keep 2
                if (Math.Abs(decimalValue) > 0 && Math.Abs(decimalValue) < 1m)
                {
                    return Math.Round(decimalValue, 4);
                }
                return Math.Round(decimalValue, 2);
            }

            if (cell is DateTime dateTimeValue)
            {
                return dateTimeValue.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            return cell;
        }

        /// <summary>Runs one read-only query on the product's connection with the SQL engine's own page size (used by the answer accuracy evals).</summary>
        public Task<QueryModel> RunReadOnlyAsync(ConnectionDB connection, string sql, CancellationToken cancellationToken = default)
        {
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(connection.PlatformName);
            // Postgres can hold the query to read-only itself; other engines rely on the checks before it and in the connector
            return connection.PlatformName?.ToLowerInvariant() is "postgres" or "postgresql"
                ? _postgresRepository.ExecutePostgresReadOnlyAsync(connection, new QueryRequestModel { Input = sql, Dialect = dialect, Limit = global::Valuepulse.Backend.Agents.Agents.Sql.SqlAgent.PageCap }, cancellationToken)
                : ExecuteSqlAsync(connection, sql, dialect, cancellationToken);
        }

        private async Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken cancellationToken)
        {
            // the same page size on every engine: without it each connector uses its own default (MySQL 20 rows,
            // Postgres / SQL Server / Oracle 100), and answers, charts and summaries see a cut result
            var request = new QueryRequestModel { Input = sql, Dialect = dialect, Limit = global::Valuepulse.Backend.Agents.Agents.Sql.SqlAgent.PageCap };

            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => await _databricksRepository.ExecuteQuery(connection, request, cancellationToken),
                "postgres" or "postgresql" => await _postgresRepository.ExecutePostgresQueryAsync(connection, request, cancellationToken),
                "mysql" => await _mysqlRepository.ExecuteMySqlQueryAsync(connection, request, cancellationToken),
                "oracledb" => await _oraclRepository.ExecuteOracleQueryAsync(connection, request, cancellationToken),
                "mssql" => await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "sqlserver" => await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, cancellationToken),
                "snowflake" => await _snowflakeRepository.ExecuteQuery(connection, request, cancellationToken),
                "bigquery" => await _bigQueryRepository.ExecuteQuery(connection, request, cancellationToken),
                _ => throw new NotSupportedException($"Database type {connection.Type} is not supported."),
            };
        }
    }
}