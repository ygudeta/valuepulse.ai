using Amazon.Runtime.Internal.Util;
using Azure;
using Microsoft.Extensions.Logging;
using MySqlX.XDevAPI;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Asn1.Tsp;
using Org.BouncyCastle.Crypto;
using Qdrant.Client.Grpc;
using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Drawing;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.ConstrainedExecution;
using System.Security.Policy;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;
using static Azure.Core.HttpHeader;
using static Google.Apis.Requests.BatchRequest;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Valuepulse.Backend.Agents.Agents.Sql
{
    public class SqlGenerationAgent
    {
        private readonly OpenAIService _openAIService;

        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oraclRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;
        private readonly ArangoGraphService _graphHelper;

        public SqlGenerationAgent(OpenAIService openAIService,
                                  ArangoGraphService graphHelper,
                                  MySQLRepository mysqlRepository,
                                  PostgresRepository postgresRepository,
                                  OracleRepository oraclRepository,
                                  DatabricksRepository databricksRepository,
                                  SQLServerRepository sqlServerRepository,
                                  SnowflakeRepository snowflakeRepository,
                                  BigQueryRepository bigQueryRepository)
        {

            _openAIService = openAIService;
            _graphHelper = graphHelper;
            _mysqlRepository = mysqlRepository;
            _postgresRepository = postgresRepository;
            _oraclRepository = oraclRepository;
            _databricksRepository = databricksRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
        }




        public async Task<SqlGenerationResult> GenerateSqlWithExplanationAsync(string userRequest, string metadataContext)
        {
            var prompt = BuildEnhancedPrompt(userRequest, metadataContext, "databricks");
            var output = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "sql-generation-agent", ComponentName = "Sql Generation Agent", TierKey = "tier1" });

            var result = ParseEnhancedOutput(output);
            result.PromptUsed = prompt;


            return result;
        }
        public async Task<SqlGenerationResult> GenerateSqlWithExplanationAsync(string userRequest, string metadataContext,
                                                                               ConnectionDB connection, CancellationToken cancellationToken)
        {
            var prompt = BuildEnhancedPrompt(userRequest, metadataContext, SqlDialectMapper.MapPlatformToSqlDialectString(connection.PlatformName));
            var output = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "sql-generation-agent", ComponentName = "Sql Generation Agent", TierKey = "tier1" });

            var result = ParseEnhancedOutput(output);
            result.PromptUsed = prompt;

            if (!string.IsNullOrWhiteSpace(result.Sql))
            {
                var queryModel = await ExecuteSqlAsync(connection, result.Sql, SqlDialectMapper.MapPlatformToSqlDialectString(connection.PlatformName), cancellationToken);
                result.QueryResult = queryModel;
            }

            return result;
        }

        public async Task<SqlGenerationResult> GenerateProfilingSqlAsync(string tableName, string metadataContext,
                                                                  ConnectionDB connection, CancellationToken cancellationToken)
        {
            var prompt = BuildProfilingPrompt(tableName, metadataContext, SqlDialectMapper.MapPlatformToSqlDialectString(connection.PlatformName));
            var output = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "sql-generation-agent", ComponentName = "Sql Generation Agent", TierKey = "tier1" });

            var result = ParseEnhancedOutput(output);
            result.PromptUsed = prompt;

            if (!string.IsNullOrWhiteSpace(result.Sql))
            {
                var queryModel = await ExecuteSqlAsync(connection, result.Sql, SqlDialectMapper.MapPlatformToSqlDialectString(connection.PlatformName), cancellationToken);
                result.QueryResult = queryModel;
            }

            return result;
        }

        //private SqlGenerationResult ParseEnhancedOutput(string llmOutput)
        //{
        //    var result = new SqlGenerationResult();

        //    var sqlMatch = Regex.Match(llmOutput, @"SQL:\s*(.*?)\nExplanation:", RegexOptions.Singleline);
        //    var explanationMatch = Regex.Match(llmOutput, @"Explanation:\s*(.*?)\nCategory:", RegexOptions.Singleline);
        //    var categoryMatch = Regex.Match(llmOutput, @"Category:\s*(\w+)", RegexOptions.Singleline);

        //    result.Sql = sqlMatch.Success ? sqlMatch.Groups[1].Value.Trim() : string.Empty;
        //    result.Explanation = explanationMatch.Success ? explanationMatch.Groups[1].Value.Trim() : string.Empty;
        //    result.QueryCategory = categoryMatch.Success ? categoryMatch.Groups[1].Value.Trim().ToLowerInvariant() : "unknown";

        //    return result;
        //}

        //private SqlGenerationResult ParseEnhancedOutput(string llmOutput)
        //{
        //    var result = new SqlGenerationResult();

        //    var sqlMatch = Regex.Match(llmOutput, @"SQL:\s*```sql\s*(.*?)```", RegexOptions.Singleline);
        //    if (!sqlMatch.Success)
        //    {
        //        // Fallback if LLM doesn't use markdown block
        //        sqlMatch = Regex.Match(llmOutput, @"SQL:\s*(.*?)\nExplanation:", RegexOptions.Singleline);
        //    }

        //    var explanationMatch = Regex.Match(llmOutput, @"Explanation:\s*(.*?)\nCategory:", RegexOptions.Singleline);
        //    var categoryMatch = Regex.Match(llmOutput, @"Category:\s*(\w+)", RegexOptions.Singleline);

        //    result.Sql = sqlMatch.Success ? CleanSqlBlock(sqlMatch.Groups[1].Value) : string.Empty;
        //    result.Explanation = explanationMatch.Success ? explanationMatch.Groups[1].Value.Trim() : string.Empty;
        //    result.QueryCategory = categoryMatch.Success ? categoryMatch.Groups[1].Value.Trim().ToLowerInvariant() : "unknown";

        //    return result;
        //}

        private SqlGenerationResult ParseEnhancedOutput(string llmOutput)
        {
            var result = new SqlGenerationResult();

            // Match: ```sql ... ```
            var sqlMatch = Regex.Match(llmOutput, @"```sql\s*(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase);

            // Fallback: SQL: ... Explanation:
            if (!sqlMatch.Success)
            {
                sqlMatch = Regex.Match(llmOutput, @"SQL:\s*(.*?)\nExplanation:", RegexOptions.Singleline);
            }

            // Match explanation: Explanation: ... (up to Category: or end of string)
            var explanationMatch = Regex.Match(llmOutput, @"Explanation:\s*(.*?)(?:\nCategory:|$)", RegexOptions.Singleline);

            // Match category if it exists
            var categoryMatch = Regex.Match(llmOutput, @"Category:\s*(\w+)", RegexOptions.Singleline);

            result.Sql = sqlMatch.Success ? CleanSqlBlock(sqlMatch.Groups[1].Value) : string.Empty;
            result.Explanation = explanationMatch.Success ? explanationMatch.Groups[1].Value.Trim() : string.Empty;
            result.QueryCategory = categoryMatch.Success
                ? categoryMatch.Groups[1].Value.Trim().ToLowerInvariant()
                : "unknown";

            return result;
        }


        private string CleanSqlBlock(string sqlBlock)
        {
            if (string.IsNullOrWhiteSpace(sqlBlock)) return string.Empty;

            return sqlBlock
                .Replace("```sql", "", StringComparison.OrdinalIgnoreCase)
                .Replace("```", "")
                .Trim();
        }

        private string BuildEnhancedPrompt(string userRequest, string metadataContext)
        {
            return $@"
                        You are a SQL generation assistant. Based on the database schema and metadata provided, write a SQL query to fulfill the user’s request.

                        Schema/Metadata:
                        {metadataContext}

                        User Request:
                        {userRequest}

                        Respond in this format exactly:

                        SQL:
                        <SQL STATEMENT HERE>

                        Explanation:
                        <A SIMPLE ONE-LINE EXPLANATION OF THE QUERY>

                        Category:
                        <aggregation | filter | join | update | metadata | unknown>
                        ";
        }

        private string BuildEnhancedPrompt(string userRequest, string metadataContext, string sqlDialect)
        {
            return $@"
                        You are a SQL generation assistant. Based on the structured database schema and metadata provided, write a syntactically correct and semantically valid SQL query to fulfill the user’s request.

                        Target SQL dialect: {sqlDialect}

                        --- BEGIN METADATA ---
                        The following dictionary lists all available tables and their exact columns.
                        Each table is shown in the format: ""<table name>"": [<column1>, <column2>, ...].

                        {metadataContext}
                        --- END METADATA ---

                        --- STRICT RULES ---
                        1. DO NOT reference any column unless it is explicitly listed for that table in the metadata.
                        2. If using multiple tables (e.g. UNION, JOIN), ensure column names are aligned. If a column exists in one table but not the others, use a default value or alias. For example:
                           - Use `NULL AS column_name` where the column is missing.
                           - OR map to an equivalent column using `AS` if names differ.
                        3. DO NOT assume similar column names exist across all tables. Always check per table.
                        4. DO NOT hallucinate any new table names, column names, or functions.
                        5. DO NOT infer relationships unless explicitly stated in the metadata.
                        6. Use only standard SQL syntax for the dialect specified. Avoid vendor-specific functions unless requested.

                        --- USER REQUEST ---
                        {userRequest}

                        --- RESPONSE FORMAT ---
                        SQL:
                        <SQL QUERY HERE>

                        Explanation:
                        <A one-line explanation of what the SQL does>

                        Category:
                        <aggregation | filter | join | update | metadata | unknown>

";
            return $@"
                        You are a SQL generation assistant. Based on the database schema and metadata provided, write a SQL query to fulfill the user’s request.

                        Target SQL dialect: {sqlDialect}

                        Schema/Metadata:
                        {metadataContext}

                        User Request:
                        {userRequest}

                        Constraints:
                        - DO NOT use columns that are not explicitly listed under each table.
                        - If using UNION/UNION ALL, align column names across SELECTs with compatible ones per table.
                        - If column names differ, use aliases or default values.


                        Respond in this format exactly:

                        SQL:
                        <SQL STATEMENT HERE>

                        Explanation:
                        <A SIMPLE ONE-LINE EXPLANATION OF THE QUERY>

                        Category:
                        <aggregation | filter | join | update | metadata | unknown>
                        ";
        }

        //private string BuildProfilingPrompt(string tableName, string metadataContext, string sqlDialect)
        //{
        //    return $@"
        //                You are a SQL assistant. Given metadata and a table name, generate a SQL query that produces useful profiling statistics for each column in the table.

        //                Target SQL dialect: {sqlDialect}

        //                --- METADATA ---
        //                {metadataContext}

        //                --- TABLE TO PROFILE ---
        //                {tableName}

        //                --- RULES ---
        //                1. Include basic stats per column:
        //                   - For numeric columns: MIN, MAX, AVG, NULL count, DISTINCT count
        //                   - For string columns: LENGTH range, NULL count, DISTINCT count
        //                   - For all columns: NULL count and % NULL if possible
        //                2. Output should be a single SQL query if possible.
        //                3. Do NOT hallucinate columns or tables.
        //                4. Use only columns that exist in metadata.

        //                --- FORMAT ---
        //                SQL:
        //                ```sql
        //                SELECT ...
        //               Explanation:
        //               Profiling summary statistics for each column in {tableName}.

        //               Category:
        //               metadata
        //            ";
        //}

        private string BuildProfilingPrompt(string tableName, string metadataContext, string sqlDialect)
        {
            return $@"
                    You are an expert SQL assistant specializing in multiple database dialects including Snowflake, Databricks, SQL Server, Oracle, PostgreSQL, and MySQL. Your task is to generate a single, efficient SQL query to profile a specific table.

                    --- Target SQL Dialect ---
                    {sqlDialect}

                    --- Metadata Context ---
                      {metadataContext}

                        ---Table to Profile ---
                     {tableName}

                        ---RULES-- -
                        1.  **Table Referencing(Crucial):**Based on the '{sqlDialect}', construct the correct fully qualified table name using the 'Metadata Context'.Use this full name in the `FROM` clause.The required conventions are:
                            -**Databricks:** `catalog_name.schema_name.table_name`
                            -**Snowflake, SQL Server:** `database_name.schema_name.table_name`
                            -**PostgreSQL, Oracle: ** `schema_name.table_name`
                            -**MySQL:** `database_name.table_name`
                        2.  **Dialect - Specific Functions: **Pay close attention to function names that differ between dialects.For example:
                            -**String Length: **Use `LEN` for SQL Server; use `LENGTH` for most others (Oracle, PostgreSQL, MySQL, Snowflake, Databricks).
                            -**Casting for Division:**To calculate percentages, ensure floating - point division.Adapt casting to the dialect(e.g., `::REAL` in PostgreSQL, `CAST(... AS DECIMAL / FLOAT)` in others).
                        3.  **Profiling Statistics:**Generate a single query that calculates statistics for each column. The `UNION ALL` approach is preferred, with one row per column being profiled.
                                - **All Columns:** `null_count`, `null_percentage`, `distinct_count`.
                                -**Numeric / Date Columns:** `min_value`, `max_value`, `avg_value` (if numeric).
                                - **String Columns: ** `min_length`, `max_length`.
                        4.  **Accuracy:**Use only the columns and table details provided in the 'Metadata Context'.Do not hallucinate attributes.The generated query must be syntactically correct for the specified '{sqlDialect}'.

                        5. For XML columns in SQL Server (tsql):
                               - Do NOT use COUNT(column), COUNT(DISTINCT column), or LEN(column) functions on XML columns.
                               - Instead, compute null_count and null_percentage using CASE expressions:
                                 e.g., SUM(CASE WHEN column IS NULL THEN 1 ELSE 0 END) AS null_count
                               - Set distinct_count, min_length, max_length, avg_value, min_value, max_value as NULL for XML columns.
                        6. **UNION ALL Compatibility:** To avoid data type conversion errors in `UNION ALL`, ensure all `SELECT` branches return columns of consistent types:
                               - Cast `min_value`, `max_value`, and `avg_value` as `VARCHAR(100)` (or a consistent type) across all branches, even if values are numeric or datetime.
                               - Keep `min_length` and `max_length` as `INT` or `NULL`, as applicable.


                    -- - RESPONSE FORMAT-- -
                    Provide only the SQL query wrapped in a ```sql markdown block, followed by a brief one - line explanation.

                    --- FORMAT ---
                           SQL:
                           ```sql
                           SELECT ...
                    Explanation: Profiling statistics for the {tableName}
                        table, respecting the {sqlDialect}
                        dialect.
                     ";
        }

        private async Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken cancellationToken)
        {
            var request = new QueryRequestModel { Input = sql, Dialect = dialect };

            return connection.PlatformName switch
            {
                "databricks" =>
                     await _databricksRepository.ExecuteQuery(connection, request, new CancellationToken()),
                "postgres" or "postgresql" =>
                    await _postgresRepository.ExecutePostgresQueryAsync(connection, request, new CancellationToken()),
                "mysql" or "mariadb" or "clickhouse" =>
                   await _mysqlRepository.ExecuteMySqlQueryAsync(connection, request, new CancellationToken()),
                "oracle" =>
                    await _oraclRepository.ExecuteOracleQueryAsync(connection, request, new CancellationToken()),
                "mssql" =>
                    await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, request, new CancellationToken()),
                "snowflake" =>
                     await _snowflakeRepository.ExecuteQuery(connection, request, new CancellationToken()),
                "bigquery" =>
                     await _bigQueryRepository.ExecuteQuery(connection, request, new CancellationToken()),
                _ => throw new NotSupportedException($"Database type {connection.Type} is not supported."),

            };


        }

        public Conversation CreateConversationFromQuery(QueryModel result, string sqlExplanation)
        {
            return new Conversation
            {
                Type = "answer",
                Html = $"<p>{sqlExplanation}</p>", // Or any explanation from your LLM output
                Modalities = new List<Modality>
                {
                    new Modality
                    {
                        Type = "table",
                        Data = ConvertQueryResultToTableData(result),
                        Title = "Query Result"
                    }
                }
            };
        }


        public TableData ConvertQueryResultToTableData(QueryModel result)
        {
            var tableData = new TableData
            {
                Columns = result.Output.Columns.Data
                    .Select(c => c.Name)
                    .ToList(),

                Rows = result.Output.Rows.Data
                    .Select(row => row.Select(cell => cell?.ToString() ?? "").ToList())
                    .ToList()
            };

            return tableData;
        }


    }


}
