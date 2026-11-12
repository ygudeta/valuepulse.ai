using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Connectors.SqLGlot
{
    

    public class SqlGlotClient
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<SqlGlotClient> _logger;

        public SqlGlotClient(HttpClient httpClient, ILogger<SqlGlotClient> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        private async Task<T> PostAsync<T>(string endpoint, object request, CancellationToken cancellationToken)
        {
            var response = await _httpClient.PostAsJsonAsync(endpoint, request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                _logger.LogError("[SqlGlotClient] API call to {Endpoint} failed: {StatusCode}. Response: {ErrorBody}", endpoint, response.StatusCode, errorBody);
                response.EnsureSuccessStatusCode();
            }
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken);
        }

        #region Core API Methods
        public Task<ParseResponse> ParseAsync(SQLRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<ParseResponse>("/parse", request, cancellationToken);

        public Task<TranspileResponse> TranspileAsync(TranspileRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<TranspileResponse>("/transpile", request, cancellationToken);

        public Task<ValidateResponse> ValidateAsync(ValidateRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<ValidateResponse>("/validate", request, cancellationToken);

        public Task<LineageResponse> ExtractLineageAsync(LineageRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<LineageResponse>("/lineage", request, cancellationToken);

        public Task<ParseAndValidateResponse> ParseAndValidateAsync(ValidateRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<ParseAndValidateResponse>("/parse-validate", request, cancellationToken);

        // --- Restored Original ScoreQueryAsync Method ---
        public async Task<ScoreQueryResponse> ScoreQueryAsync(string sql, string dialect, Dictionary<string, List<string>> schema, CancellationToken cancellationToken = default)
        {
            var request = new
            {
                sql,
                dialect,
                schema
            };

            var response = await _httpClient.PostAsJsonAsync("/score", request, cancellationToken);
            response.EnsureSuccessStatusCode();

            return await response.Content.ReadFromJsonAsync<ScoreQueryResponse>(cancellationToken: cancellationToken);
        }

        public Task<LintResponse> LintAsync(SQLRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<LintResponse>("/lint", request, cancellationToken);

        public Task<PaginationResponse> AddPaginationAsync(PaginationRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<PaginationResponse>("/paginate", request, cancellationToken);

        public Task<MetadataResponse> ExtractMetadataAsync(SQLRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<MetadataResponse>("/extract-metadata", request, cancellationToken);

        public Task<OptimizeResponse> OptimizeAsync(string sql, string dialect, Dictionary<string, List<string>> schema, CancellationToken cancellationToken = default)
        {
            var request = new
            {
                sql,
                dialect,
                schema
            };
            return PostAsync<OptimizeResponse>("/optimize", request, cancellationToken);
        }

        public Task<SemanticHashResponse> GetSemanticHashAsync(SQLRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<SemanticHashResponse>("/semantic-hash", request, cancellationToken);

        public Task<ModifyResponse> ModifySqlAsync(ModifyRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<ModifyResponse>("/modify", request, cancellationToken);

        public Task<DistinctFilterResponse> CreateDistinctFilterQueryAsync(DistinctFilterRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<DistinctFilterResponse>("/create-distinct-filter-query", request, cancellationToken);

        public Task<AddFilterAndDimensionResponse> AddFilterAndDimensionAsync(AddFilterAndDimensionRequest request, CancellationToken cancellationToken = default) =>
            PostAsync<AddFilterAndDimensionResponse>("/add-filter-and-dimension", request, cancellationToken);

        #endregion

    #region Resilient Wrappers (never throw — keep the pipeline alive)

    /// <summary>
    /// Transpiles SQL but NEVER throws. On any failure (HTTP 500, timeout, parse
    /// error) the original SQL is returned unchanged so the query pipeline can
    /// still attempt execution. A warning is logged.
    /// </summary>
    public async Task<TranspileResponse> TranspileSafeAsync(
        TranspileRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await TranspileAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "Transpile failed for dialect '{Dialect}'. Falling back to original SQL. SQL preview: {Preview}",
                request.SourceDialect,
                Truncate(request.Sql, 200));
            return new TranspileResponse { TranspiledSql = request.Sql };
        }
    }

    /// <summary>
    /// Adds LIMIT/OFFSET pagination but NEVER throws. On failure a simple
    /// <c>LIMIT … OFFSET …</c> clause is appended manually as a best-effort fallback.
    /// </summary>
    public async Task<PaginationResponse> AddPaginationSafeAsync(
        PaginationRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await AddPaginationAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "Pagination failed for dialect '{Dialect}'. Using manual LIMIT/OFFSET fallback.",
                request.Dialect);

            var fallback = request.Sql.TrimEnd().TrimEnd(';');
            if (!HasLimitClause(fallback))
                fallback += $" LIMIT {Math.Max(request.Limit, 1)} OFFSET {Math.Max(request.Offset, 0)}";

            return new PaginationResponse { PaginatedSql = fallback };
        }
    }

    /// <summary>
    /// Checks whether a query is read-only but NEVER throws. On failure defaults
    /// to <c>true</c> (allow) so the pipeline is not blocked when the safety
    /// service is temporarily unavailable.
    /// </summary>
    public async Task<bool> QuerySafeWithFallbackAsync(
        string sql, string dialect = "postgres", CancellationToken cancellationToken = default)
    {
        try
        {
            return await QuerySafeAsync(sql, dialect, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "QuerySafe check failed for dialect '{Dialect}'. Allowing query with warning.",
                dialect);
            return true;
        }
    }

    private static bool HasLimitClause(string sql)
    {
        return Regex.IsMatch(sql, @"\bLIMIT\b", RegexOptions.IgnoreCase);
    }

    private static string Truncate(string s, int max)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return s.Length <= max ? s : s[..max] + "…";
    }

    #endregion

    #region Client-Side Helper Methods

    public string ExtractNormalizedSql(ParseResponse response)
    {
        return response?.NormalizedSql;
    }

    public async Task<bool> QuerySafeAsync(string sql, string dialect = "postgres", CancellationToken cancellationToken = default)
    {
        var request = new SQLRequest { Sql = sql, Dialect = dialect };
        var result = await PostAsync<QuerySafeResponse>("/query-safe", request, cancellationToken);
        return result?.IsReadOnly ?? false;
    }

        public Task<QuerySafeResponse> ReadOnlyQueryAsync(string sql, string dialect = "postgres", CancellationToken cancellationToken = default)
        {
            _logger.LogWarning("Readonly Query Check: SQL: {SQL} ", sql);
            var request = new SQLRequest { Sql = sql, Dialect = dialect };
            return PostAsync<QuerySafeResponse>("/query-safe", request, cancellationToken);
        }

        public async Task<QueryLogType> DetermineQueryTypeAsync(string sql, string dialect)
        {
            var request = new SQLRequest { Sql = sql, Dialect = dialect };

            try
            {
                var parseResponse = await ParseAsync(request);

                if (parseResponse?.Ast is Dictionary<string, object> ast &&
                    ast.TryGetValue("class", out var classValue) &&
                    classValue is string className)
                {
                    return MapSqlClass(className);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not parse SQL for query type determination, using fallback. SQL: {SQL}", sql);
            }

            return DetermineQueryTypeFallback(sql);
        }

        private QueryLogType MapSqlClass(string className)
        {
            return className.ToLowerInvariant() switch
            {
                "select" => QueryLogType.Select,
                "insert" => QueryLogType.Insert,
                "update" => QueryLogType.Update,
                "delete" => QueryLogType.Delete,
                "create" or "drop" or "alter" => QueryLogType.DDL,
                "explain" => QueryLogType.Explain,
                _ => QueryLogType.Other
            };
        }

        private QueryLogType DetermineQueryTypeFallback(string sql)
        {
            if (string.IsNullOrWhiteSpace(sql))
                return QueryLogType.Other;

            var normalized = sql.TrimStart().ToUpperInvariant();

            if (normalized.StartsWith("SELECT")) return QueryLogType.Select;
            if (normalized.StartsWith("INSERT")) return QueryLogType.Insert;
            if (normalized.StartsWith("UPDATE")) return QueryLogType.Update;
            if (normalized.StartsWith("DELETE")) return QueryLogType.Delete;
            if (normalized.StartsWith("CREATE") || normalized.StartsWith("DROP") || normalized.StartsWith("ALTER")) return QueryLogType.DDL;
            if (normalized.StartsWith("EXPLAIN")) return QueryLogType.Explain;

            return QueryLogType.Other;
        }

        #endregion
    }

    #region C# Models
    public class SQLRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; } = "mysql";
    }

    public class TranspileRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("source_dialect")] public string SourceDialect { get; set; }
        [JsonPropertyName("target_dialect")] public string TargetDialect { get; set; }
    }

    public class ValidateRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; } = "mysql";
        [JsonPropertyName("schema")] public Dictionary<string, List<string>> Schema { get; set; }
    }

    public class LineageRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("target_column")] public string TargetColumn { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; } = "mysql";
    }

    public class ParseResponse
    {
        [JsonPropertyName("ast")] public Dictionary<string, object> Ast { get; set; }
        [JsonPropertyName("normalized_sql")] public string NormalizedSql { get; set; }
    }

    public class TranspileResponse
    {
        [JsonPropertyName("transpiled_sql")] public string TranspiledSql { get; set; }
    }

    public class ValidateResponse
    {
        [JsonPropertyName("valid")] public bool Valid { get; set; }
        [JsonPropertyName("errors")] public List<string> Errors { get; set; }
    }

    public class LineageResponse
    {
        [JsonPropertyName("target_column")] public string TargetColumn { get; set; }
        [JsonPropertyName("input_sql")] public string InputSql { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; }
        [JsonPropertyName("upstream_dependencies")] public List<string> UpstreamDependencies { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }

    public class ParseAndValidateResponse
    {
        [JsonPropertyName("valid")] public bool Valid { get; set; }
        [JsonPropertyName("errors")] public List<string> Errors { get; set; }
        [JsonPropertyName("ast")] public Dictionary<string, object> Ast { get; set; }
        [JsonPropertyName("normalized_sql")] public string NormalizedSql { get; set; }
    }

    public class ScoreQueryResponse
    {
        [JsonPropertyName("valid")] public bool Valid { get; set; }
        [JsonPropertyName("score")] public double Score { get; set; }
        [JsonPropertyName("reasons")] public List<string> Reasons { get; set; }
        [JsonPropertyName("ast")] public Dictionary<string, object> Ast { get; set; }
        [JsonPropertyName("normalized_sql")] public string NormalizedSql { get; set; }
    }

    public class QuerySafeResponse
    {
        [JsonPropertyName("is_read_only")] public bool IsReadOnly { get; set; }
        [JsonPropertyName("message")] public string Message { get; set; }
    }

    public class LintIssue
    {
        [JsonPropertyName("line_no")] public int? LineNo { get; set; }
        [JsonPropertyName("line_pos")] public int? LinePos { get; set; }
        [JsonPropertyName("code")] public string Code { get; set; }
        [JsonPropertyName("description")] public string Description { get; set; }
        [JsonPropertyName("message")] public string Message { get; set; }
    }

    public class LintResponse
    {
        [JsonPropertyName("violations")] public List<LintIssue> Violations { get; set; }
        [JsonPropertyName("formatted_sql")] public string FormattedSql { get; set; }
    }

    public class PaginationRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; } = "mysql";
        [JsonPropertyName("limit")] public int Limit { get; set; } = 50;
        [JsonPropertyName("offset")] public int Offset { get; set; } = 0;
    }

    public class PaginationResponse
    {
        [JsonPropertyName("paginated_sql")] public string PaginatedSql { get; set; }
    }

    public class ColumnInfoSqlGlot
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("table")] public string Table { get; set; }
    }

    public class MetadataResponse
    {
        [JsonPropertyName("tables")] public List<string> Tables { get; set; }
        [JsonPropertyName("columns")] public List<ColumnInfoSqlGlot> Columns { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }

    public class OptimizeRequest : ValidateRequest { }

    public class OptimizeResponse
    {
        [JsonPropertyName("optimized_sql")] public string OptimizedSql { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }

    public class SemanticHashResponse
    {
        [JsonPropertyName("semantic_hash")] public string SemanticHash { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }

    public class ModifyRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; }
        [JsonPropertyName("modifications")] public List<Dictionary<string, object>> Modifications { get; set; }
    }

    public class ModifyResponse
    {
        [JsonPropertyName("modified_sql")] public string ModifiedSql { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }

    public class DistinctFilterRequest
    {
        [JsonPropertyName("base_sql")] public string BaseSql { get; set; }
        [JsonPropertyName("column_name")] public string ColumnName { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; }
    }

    public class DistinctFilterResponse
    {
        [JsonPropertyName("distinct_sql")] public string DistinctSql { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }


    public class AddFilterAndDimensionRequest
    {
        [JsonPropertyName("base_sql")]
        public string BaseSql { get; set; }

        [JsonPropertyName("dialect")]
        public string Dialect { get; set; }

        [JsonPropertyName("filter_value")]
        public string FilterValue { get; set; }

        [JsonPropertyName("dimension_table")]
        public string DimensionTable { get; set; }

        [JsonPropertyName("dimension_column")]
        public string DimensionColumn { get; set; }

        [JsonPropertyName("join_on")] 
        public string JoinOnCondition { get; set; }
    }

    public class AddFilterAndDimensionResponse
    {
        [JsonPropertyName("modified_sql")]
        public string ModifiedSql { get; set; }

        [JsonPropertyName("error")]
        public string Error { get; set; }
    }


    #endregion
}