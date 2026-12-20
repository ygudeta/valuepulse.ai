using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Repository;
using Valuepulse.Backend.Agents.Agents.Suggestion;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Valuepulse.Backend.Agents.Tools
{
    public class ExplorationTool : ITool
    {
        public string Name => "exploration_tool";
        public string Description => "Explores database schema: lists tables, describes columns, previews sample data, and provides quick data profiles.";
        public string GetParametersSchema() => "{ \"mode\": \"list|describe|sample\", \"table_name\": \"optional\" }";

        private readonly OpenAIService _openAIService;
        private readonly MySQLRepository _mysqlRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly OracleRepository _oracleRepository;
        private readonly DatabricksRepository _databricksRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;

        public ExplorationTool(
            OpenAIService openAIService,
            MySQLRepository mysqlRepository,
            PostgresRepository postgresRepository,
            OracleRepository oracleRepository,
            DatabricksRepository databricksRepository,
            SQLServerRepository sqlServerRepository,
            SnowflakeRepository snowflakeRepository,
            BigQueryRepository bigQueryRepository)
        {
            _openAIService = openAIService;
            _mysqlRepository = mysqlRepository;
            _postgresRepository = postgresRepository;
            _oracleRepository = oracleRepository;
            _databricksRepository = databricksRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            parameters.TryGetValue("mode", out var modeObj);
            parameters.TryGetValue("table_name", out var tableNameObj);
            var mode = modeObj?.ToString()?.ToLowerInvariant() ?? "list";
            var tableName = tableNameObj?.ToString();

            return mode switch
            {
                "describe" => BuildDescribeResult(tableName, context),
                "sample" => await BuildSampleResult(tableName, context),
                _ => BuildListResult(context)
            };
        }

        // -------------------------------------------------------------------
        // MODE: LIST — deterministic table overview from metadata
        // -------------------------------------------------------------------
        private RichAgentResult BuildListResult(OrchestrationContext context)
        {
            var tables = context.ScopedMetadata ?? new List<TableEmbeddingDto>();
            var views = context.SemanticViews;

            var cards = tables.Select(t =>
            {
                var view = views?.FirstOrDefault(v =>
                    v.TableId == t.TableVertex.Key || v.TableId == t.TableVertex.Id ||
                    string.Equals(v.Provenance?.SourceTable, t.TableVertex.FullName, StringComparison.OrdinalIgnoreCase));

                int dimCount = view?.Dimensions?.Count ?? 0;
                int measureCount = view?.Measures?.Count ?? 0;

                return new TableCard
                {
                    FriendlyName = view?.Provenance?.SourceTable ?? t.TableVertex.Name,
                    ActualName = t.TableVertex.FullName,
                    // the scoped metadata doesn't always carry the column list: count the semantic view's fields then
                    Description = t.ColumnVertices is { Count: > 0 } cols
                        ? $"{cols.Count} columns ({dimCount} dimensions, {measureCount} measures)"
                        : $"{dimCount} dimensions, {measureCount} measures",
                    ColumnCount = t.ColumnVertices is { Count: > 0 } c ? c.Count : dimCount + measureCount
                };
            }).ToList();

            var suggestions = new List<string>();
            if (cards.Any())
            {
                var first = cards.First();
                suggestions.Add($"Describe the {first.ActualName} table");
                suggestions.Add($"Show me sample data from {first.ActualName}");
                if (cards.Count > 1) suggestions.Add($"Profile the {cards[1].ActualName} table");
                suggestions.Add("How do my tables relate to each other?");
            }

            return new RichAgentResult
            {
                // the summary is shown as HTML, not Markdown
                Summary = $"Your database has <b>{cards.Count}</b> table{(cards.Count == 1 ? "" : "s")} available for analysis.",
                MainOutput = new TableListComponent { Tables = cards },
                Suggestions = suggestions
            };
        }

        // -------------------------------------------------------------------
        // MODE: DESCRIBE — column details + quick value profile
        // -------------------------------------------------------------------
        private RichAgentResult BuildDescribeResult(string tableName, OrchestrationContext context)
        {
            var table = ResolveTable(tableName, context);
            if (table == null)
                return new RichAgentResult { Summary = $"Could not find table '{tableName}'." };

            var view = context.SemanticViews?.FirstOrDefault(v =>
                v.TableId == table.TableVertex.Key || v.TableId == table.TableVertex.Id);

            var columns = table.ColumnVertices?.Select(col =>
            {
                var semanticDim = view?.Dimensions?.FirstOrDefault(d =>
                    string.Equals(d.Name, col.Name, StringComparison.OrdinalIgnoreCase));
                var semanticMeasure = view?.Measures?.FirstOrDefault(m =>
                    string.Equals(m.Name, col.Name, StringComparison.OrdinalIgnoreCase));

                string role = semanticMeasure != null ? "Measure" : (semanticDim != null ? "Dimension" : "Column");
                string description = semanticDim?.Description ?? semanticMeasure?.Description ?? "";

                return new ColumnDetail
                {
                    FriendlyName = semanticDim?.Label ?? semanticMeasure?.Label ?? col.Name,
                    ActualName = col.Name,
                    DataType = col.DataType ?? "unknown",
                    Description = !string.IsNullOrEmpty(description) ? description : $"{role} ({col.DataType})"
                };
            }).ToList() ?? new List<ColumnDetail>();
            // the scoped metadata doesn't always carry the column list: the semantic view's dimensions and measures then
            if (columns.Count == 0 && view != null)
                columns = (view.Dimensions ?? new()).Select(d => (d.Name, d.Label, d.Description, d.DataType, Role: "Dimension"))
                    .Concat((view.Measures ?? new()).Select(m => (m.Name, m.Label, m.Description, m.DataType, Role: "Measure")))
                    .Select(x => new ColumnDetail
                    {
                        FriendlyName = string.IsNullOrWhiteSpace(x.Label) ? x.Name : x.Label,
                        ActualName = x.Name,
                        DataType = x.DataType ?? "unknown",
                        Description = string.IsNullOrWhiteSpace(x.Description) ? $"{x.Role} ({x.DataType})" : x.Description,
                    }).ToList();

            return new RichAgentResult
            {
                // the summary is shown as HTML, not Markdown
                Summary = $"<b>{System.Net.WebUtility.HtmlEncode(table.TableVertex.FullName)}</b> has {columns.Count} columns.",
                MainOutput = new TableSchemaComponent
                {
                    FriendlyTableName = table.TableVertex.Name,
                    ActualTableName = table.TableVertex.FullName,
                    Description = $"{columns.Count} columns available",
                    Columns = columns
                },
                Suggestions = new List<string>
                {
                    $"Show me sample data from {table.TableVertex.FullName}",
                    $"Profile the {table.TableVertex.FullName} table",
                    $"What can I join with {table.TableVertex.Name}?"
                }
            };
        }

        // -------------------------------------------------------------------
        // MODE: SAMPLE — execute LIMIT query + return quick data profile
        // -------------------------------------------------------------------
        private async Task<RichAgentResult> BuildSampleResult(string tableName, OrchestrationContext context)
        {
            var table = ResolveTable(tableName, context);
            if (table == null)
                return new RichAgentResult { Summary = $"Could not find table '{tableName}'." };

            var platform = context.Connection?.PlatformName?.ToLowerInvariant()?.Trim() ?? "postgres";
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(platform);
            var fullName = table.TableVertex.FullName;

            var sampleSql = BuildSampleQuery(fullName, platform);

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var queryResult = await ExecuteSqlAsync(context.Connection, sampleSql, dialect, cts.Token);

                int rowCount = queryResult?.Output?.Rows?.Data?.Count ?? 0;
                var columnSummaries = BuildQuickColumnProfile(queryResult);

                return new RichAgentResult
                {
                    Summary = $"Here are **{rowCount}** sample rows from **{fullName}**.",
                    MainOutput = new SampleDataResult
                    {
                        TableName = fullName,
                        Query = queryResult,
                        ColumnSummaries = columnSummaries
                    },
                    Suggestions = new List<string>
                    {
                        $"Profile the {fullName} table",
                        $"Describe the {fullName} table",
                        $"What are the top values in {table.ColumnVertices?.FirstOrDefault()?.Name ?? "the first column"}?"
                    }
                };
            }
            catch (Exception ex)
            {
                return new RichAgentResult
                {
                    Summary = $"Failed to fetch sample data from {fullName}: {ex.Message}",
                    Suggestions = new List<string> { $"Describe the {fullName} table" }
                };
            }
        }

        // -------------------------------------------------------------------
        // SQL Builders (6-dialect support)
        // -------------------------------------------------------------------
        private string BuildSampleQuery(string tableName, string platform)
        {
            return platform switch
            {
                "mssql" or "sqlserver" => $"SELECT TOP 10 * FROM {tableName}",
                "oracle" or "oracledb" => $"SELECT * FROM {tableName} FETCH FIRST 10 ROWS ONLY",
                _ => $"SELECT * FROM {tableName} LIMIT 10"
            };
        }

        // -------------------------------------------------------------------
        // Quick Column Profile from sample data
        // -------------------------------------------------------------------
        private List<ColumnSummary> BuildQuickColumnProfile(QueryModel queryResult)
        {
            var summaries = new List<ColumnSummary>();
            if (queryResult?.Output?.Columns?.Data == null || queryResult.Output.Rows?.Data == null)
                return summaries;

            var cols = queryResult.Output.Columns.Data;
            var rows = queryResult.Output.Rows.Data;

            for (int i = 0; i < cols.Count; i++)
            {
                var col = cols[i];
                var values = rows.Select(r => i < r.Count ? r[i] : null).ToList();
                int nullCount = values.Count(v => v == null || (v is string s && string.IsNullOrWhiteSpace(s)));
                var nonNullValues = values.Where(v => v != null && !(v is string s && string.IsNullOrWhiteSpace(s))).ToList();
                int distinctCount = nonNullValues.Select(v => v?.ToString()).Distinct().Count();

                var summary = new ColumnSummary
                {
                    Name = col.Name,
                    DataType = col.Type ?? "unknown",
                    NullPercent = rows.Count > 0 ? Math.Round(100.0 * nullCount / rows.Count, 1) : 0,
                    DistinctCount = distinctCount
                };

                bool isNumeric = nonNullValues.Any() && nonNullValues.All(v => double.TryParse(v?.ToString(), out _));

                if (isNumeric && nonNullValues.Any())
                {
                    var nums = nonNullValues.Select(v => double.Parse(v.ToString())).ToList();
                    summary.Min = nums.Min().ToString("G");
                    summary.Max = nums.Max().ToString("G");
                    summary.Avg = nums.Average().ToString("F2");
                }
                else if (distinctCount <= 10 && nonNullValues.Any())
                {
                    summary.TopValues = nonNullValues
                        .GroupBy(v => v?.ToString())
                        .OrderByDescending(g => g.Count())
                        .Take(5)
                        .Select(g => g.Key)
                        .ToList();
                }

                summaries.Add(summary);
            }
            return summaries;
        }

        // -------------------------------------------------------------------
        // Helpers
        // -------------------------------------------------------------------
        private TableEmbeddingDto ResolveTable(string tableName, OrchestrationContext context)
        {
            if (string.IsNullOrEmpty(tableName) || context.ScopedMetadata == null)
                return context.ScopedMetadata?.FirstOrDefault();

            return context.ScopedMetadata.FirstOrDefault(t =>
                string.Equals(t.TableVertex.FullName, tableName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.TableVertex.Name, tableName, StringComparison.OrdinalIgnoreCase) ||
                t.TableVertex.FullName?.ToLowerInvariant()?.Contains(tableName.ToLowerInvariant()) == true);
        }

        private Task<QueryModel> ExecuteSqlAsync(ConnectionDB connection, string sql, string dialect, CancellationToken ct)
        {
            var req = new QueryRequestModel { Input = sql, Dialect = dialect };
            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => _databricksRepository.ExecuteQuery(connection, req, ct),
                "postgres" or "postgresql" => _postgresRepository.ExecutePostgresQueryAsync(connection, req, ct),
                "mysql" or "mariadb" or "clickhouse" => _mysqlRepository.ExecuteMySqlQueryAsync(connection, req, ct),
                "oracledb" or "oracle" => _oracleRepository.ExecuteOracleQueryAsync(connection, req, ct),
                "mssql" or "sqlserver" => _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, req, ct),
                "snowflake" => _snowflakeRepository.ExecuteQuery(connection, req, ct),
                "bigquery" => _bigQueryRepository.ExecuteQuery(connection, req, ct),
                _ => throw new NotSupportedException($"Unsupported platform: {connection.PlatformName}")
            };
        }
    }

    // -------------------------------------------------------------------
    // Result Models
    // -------------------------------------------------------------------
    public class SampleDataResult
    {
        public string TableName { get; set; }
        public QueryModel Query { get; set; }
        public List<ColumnSummary> ColumnSummaries { get; set; } = new();
    }

    public class ColumnSummary
    {
        public string Name { get; set; }
        public string DataType { get; set; }
        public double NullPercent { get; set; }
        public int DistinctCount { get; set; }
        public string Min { get; set; }
        public string Max { get; set; }
        public string Avg { get; set; }
        public List<string> TopValues { get; set; }
    }
}
