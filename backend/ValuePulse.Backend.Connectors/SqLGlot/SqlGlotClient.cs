using System.Text;
﻿using Microsoft.Extensions.Logging;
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
using ValuePulse.Backend.Models.Logging;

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

        /// <summary>Column-level lineage of a CREATE … AS SELECT / INSERT … SELECT / SELECT: each output column's source table columns.</summary>
        public Task<ColumnLineageResponse> ColumnLineageAsync(string sql, string dialect, CancellationToken cancellationToken = default) =>
            PostAsync<ColumnLineageResponse>("/column-lineage", new ColumnLineageRequest { Sql = sql, Dialect = SqlGlotDialect.Of(dialect) }, cancellationToken);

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
                LogSafe.Clean(Truncate(request.Sql, 200)));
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
        // A query that already bounds its own rows ("ORDER BY points DESC LIMIT 1", "TOP 5", "FETCH FIRST 3 ROWS",
        // "LIMIT 1 OFFSET 2") IS the answer: paginating it would replace its limit with the page size (the pagination
        // service overwrites LIMIT/TOP/FETCH) and turn "the highest" into the whole ranking. Leave it as written,
        // unless it asks for more rows than a page, in which case the page size caps it.
        var own = OuterRowLimit(request.Sql);
        if (own.HasLimit || own.Offset > 0)
        {
            var withinPage = own.Limit is { } n && n <= Math.Max(request.Limit, 1);
            if (withinPage || own.Offset > 0 || request.Offset > 0)
                return new PaginationResponse { PaginatedSql = request.Sql };
        }
        try
        {
            return await AddPaginationAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "Pagination failed for dialect '{Dialect}'. Using manual pagination fallback.",
                request.Dialect);
            return new PaginationResponse { PaginatedSql = ManualPagination(request) };
        }
    }

    /// <summary>The row limit and offset a query sets at its top level (not inside subqueries or CTEs).</summary>
    public static (bool HasLimit, long? Limit, long Offset) OuterRowLimit(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) return (false, null, 0);
        // the query with string literals, comments and anything inside parentheses blanked out: only the top level remains
        var top = new StringBuilder(sql.Length);
        int depth = 0;
        for (int i = 0; i < sql.Length; i++)
        {
            char c = sql[i];
            if (c == '\'' || c == '"' || c == '`')
            {
                var close = c;
                top.Append(' ');
                for (i++; i < sql.Length && sql[i] != close; i++) top.Append(' ');
                top.Append(' ');
                continue;
            }
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { while (i < sql.Length && sql[i] != '\n') { top.Append(' '); i++; } top.Append(' '); continue; }
            if (c == '(') { depth++; top.Append(' '); continue; }
            if (c == ')') { depth = Math.Max(0, depth - 1); top.Append(' '); continue; }
            top.Append(depth == 0 ? c : ' ');
        }
        var t = top.ToString();
        long? limit = null; long offset = 0;
        var m = Regex.Match(t, @"\bLIMIT\s+(\d+)(?:\s*,\s*(\d+))?", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            // MySQL "LIMIT offset, count"
            if (m.Groups[2].Success) { offset = long.Parse(m.Groups[1].Value); limit = long.Parse(m.Groups[2].Value); }
            else limit = long.Parse(m.Groups[1].Value);
        }
        var fetch = Regex.Match(t, @"\bFETCH\s+(?:FIRST|NEXT)\s+(\d+)\s+ROWS?\s+(?:ONLY|WITH\s+TIES)", RegexOptions.IgnoreCase);
        if (fetch.Success) limit = long.Parse(fetch.Groups[1].Value);
        // T-SQL "SELECT TOP 5" / "TOP (5)" (the parentheses were blanked: read TOP from the original text at depth 0)
        var topN = Regex.Match(sql, @"^\s*(?:WITH\b.*?\)\s*)?SELECT\s+(?:DISTINCT\s+)?TOP\s*\(?\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (topN.Success && Regex.IsMatch(t, @"\bTOP\b", RegexOptions.IgnoreCase)) limit ??= long.Parse(topN.Groups[1].Value);
        var off = Regex.Match(t, @"\bOFFSET\s+(\d+)", RegexOptions.IgnoreCase);
        if (off.Success) offset = long.Parse(off.Groups[1].Value);
        // Oracle "WHERE ROWNUM <= 5" at the top level
        var rownum = Regex.Match(t, @"\bROWNUM\s*(<=|<)\s*(\d+)", RegexOptions.IgnoreCase);
        if (rownum.Success) limit ??= long.Parse(rownum.Groups[2].Value) - (rownum.Groups[1].Value == "<" ? 1 : 0);
        return (limit != null, limit, offset);
    }

    /// <summary>Page a query by hand in the dialect's own syntax (when the pagination service is unavailable).</summary>
    private static string ManualPagination(PaginationRequest request)
    {
        var sql = request.Sql.TrimEnd().TrimEnd(';');
        var limit = Math.Max(request.Limit, 1);
        var offset = Math.Max(request.Offset, 0);
        var dialect = (request.Dialect ?? "").ToLowerInvariant();
        if (dialect is "tsql" or "sqlserver" or "mssql")
        {
            // OFFSET/FETCH needs an ORDER BY in T-SQL; ORDER BY (SELECT NULL) keeps the query's own row order
            var hasOrder = Regex.IsMatch(OuterText(sql), @"\bORDER\s+BY\b", RegexOptions.IgnoreCase);
            return $"{sql}{(hasOrder ? "" : " ORDER BY (SELECT NULL)")} OFFSET {offset} ROWS FETCH NEXT {limit} ROWS ONLY";
        }
        if (dialect is "oracle")
            return $"{sql} OFFSET {offset} ROWS FETCH NEXT {limit} ROWS ONLY";
        return $"{sql} LIMIT {limit} OFFSET {offset}";
    }

    private static string OuterText(string sql)
    {
        var sb = new StringBuilder(sql.Length);
        int depth = 0;
        foreach (var c in sql) { if (c == '(') depth++; else if (c == ')') depth = Math.Max(0, depth - 1); else if (depth == 0) sb.Append(c); }
        return sb.ToString();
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

    /// <summary>
    /// Why a statement was refused by the read-only check, in words: a typo is reported as a syntax error with its line and
    /// column (the check can't read it, which used to come back as "unsafe"); anything that parses is a write.
    /// </summary>
    public async Task<string> WhyBlockedAsync(string sql, string dialect, CancellationToken cancellationToken = default)
    {
        const string writeMessage = "Only read-only statements (SELECT, WITH …) can run here; this one would change data or the schema.";
        try
        {
            // the service needs a schema object (an empty one checks syntax only)
            var v = await ValidateAsync(new ValidateRequest { Sql = sql, Dialect = SqlGlotDialect.Of(dialect), Schema = new() }, cancellationToken);
            var first = v?.Errors?.FirstOrDefault(e => e?.Contains("Syntax error", StringComparison.OrdinalIgnoreCase) == true);
            if (v == null || v.Valid || first == null) return writeMessage;
            var at = Regex.Match(first, @"Line (\d+), Col: (\d+)");
            var near = Regex.Match(first, "\u001b\\[4m(.*?)\u001b\\[0m");
            return "Syntax error" + (at.Success ? $" at line {at.Groups[1].Value}, column {at.Groups[2].Value}" : "")
                + (near.Success && near.Groups[1].Value.Trim().Length > 0 ? $", near \"{near.Groups[1].Value.Trim()}\"" : "") + ".";
        }
        catch { return writeMessage; }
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

                var className = ReadAstClass(parseResponse?.Ast);
                if (className != null)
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

        /// <summary>
        /// The root node's class name from sqlglot's ast dump, whatever its shape: an object, or a list whose first
        /// element is the root. The node names its class with "class" or, in the compact dump, "c" (a dotted path such
        /// as sqlglot.expressions.query.Select: its last segment is the class). Null when there is none.
        /// </summary>
        internal static string ReadAstClass(JsonElement? ast)
        {
            if (ast is not { } root) return null;
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0) return null;
                root = root[0];
            }
            if (root.ValueKind != JsonValueKind.Object) return null;
            foreach (var key in new[] { "class", "c" })
            {
                if (root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    var name = v.GetString();
                    if (string.IsNullOrEmpty(name)) continue;
                    var dot = name.LastIndexOf('.');
                    return dot >= 0 ? name[(dot + 1)..] : name;
                }
            }
            return null;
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
        private string _dialect = "mysql";
        [JsonPropertyName("sql")] public string Sql { get; set; }
        /// <summary>sqlglot's dialect name: platform names that differ from it ("postgresql", "sqlserver", "googlesql") are mapped.</summary>
        [JsonPropertyName("dialect")] public string Dialect { get => _dialect; set => _dialect = SqlGlotDialect.Of(value); }
    }

    public static class SqlGlotDialect
    {
        public static string Of(string? dialect) => (dialect ?? "").Trim().ToLowerInvariant() switch
        {
            "" => "mysql",
            "postgresql" or "pg" or "postgre" => "postgres",
            "sqlserver" or "mssql" or "sql server" or "azuresql" => "tsql",
            "googlesql" or "bq" => "bigquery",
            "spark" or "sparksql" => "spark",
            var d => d,
        };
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

    public class ColumnLineageRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; }
    }

    public class ColumnLineageSource
    {
        [JsonPropertyName("table")] public string Table { get; set; }
        [JsonPropertyName("column")] public string Column { get; set; }
    }

    public class ColumnLineageColumn
    {
        [JsonPropertyName("column")] public string Column { get; set; }
        [JsonPropertyName("sources")] public List<ColumnLineageSource> Sources { get; set; } = new();
        [JsonPropertyName("expression")] public string Expression { get; set; }
    }

    public class ColumnLineageResponse
    {
        [JsonPropertyName("columns")] public List<ColumnLineageColumn> Columns { get; set; } = new();
        [JsonPropertyName("target")] public string Target { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }

    public class LineageRequest
    {
        [JsonPropertyName("sql")] public string Sql { get; set; }
        [JsonPropertyName("target_column")] public string TargetColumn { get; set; }
        [JsonPropertyName("dialect")] public string Dialect { get; set; } = "mysql";
    }

    public class ParseResponse
    {
        /// <summary>sqlglot's dump: an object or a list, depending on the service's sqlglot version</summary>
        [JsonPropertyName("ast")] public JsonElement? Ast { get; set; }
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
        [JsonPropertyName("ast")] public JsonElement? Ast { get; set; }
        [JsonPropertyName("normalized_sql")] public string NormalizedSql { get; set; }
    }

    public class ScoreQueryResponse
    {
        [JsonPropertyName("valid")] public bool Valid { get; set; }
        [JsonPropertyName("score")] public double Score { get; set; }
        [JsonPropertyName("reasons")] public List<string> Reasons { get; set; }
        [JsonPropertyName("ast")] public JsonElement? Ast { get; set; }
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