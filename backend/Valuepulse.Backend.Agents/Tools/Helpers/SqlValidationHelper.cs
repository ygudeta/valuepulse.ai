using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.SqLGlot;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public class SqlValidationResult
    {
        public string OriginalSql { get; set; }
        public string ValidatedSql { get; set; }
        public bool IsValid { get; set; }
        public bool IsReadOnly { get; set; }
        public List<string> Errors { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
    }

    public class SqlValidationHelper
    {
        private readonly SqlGlotClient _sqlGlot;
        private readonly ILogger<SqlValidationHelper> _logger;

        public SqlValidationHelper(SqlGlotClient sqlGlot, ILogger<SqlValidationHelper> logger)
        {
            _sqlGlot = sqlGlot;
            _logger = logger;
        }

        /// <summary>
        /// Full validation pipeline: read-only check + schema validation + optimization.
        /// Returns validated (and optionally optimized) SQL.
        /// </summary>
        public async Task<SqlValidationResult> ValidateAsync(
            string sql, string dialect, Dictionary<string, List<string>> schema = null,
            CancellationToken ct = default)
        {
            var result = new SqlValidationResult { OriginalSql = sql, ValidatedSql = sql, IsValid = true, IsReadOnly = true };

            if (string.IsNullOrWhiteSpace(sql))
            {
                result.IsValid = false;
                result.Errors.Add("SQL is empty.");
                return result;
            }

            try
            {
                // 1. Read-only safety check
                var safetyResult = await _sqlGlot.ReadOnlyQueryAsync(sql, dialect, ct);
                result.IsReadOnly = safetyResult?.IsReadOnly ?? false;
                if (!result.IsReadOnly)
                {
                    result.IsValid = false;
                    result.Errors.Add($"Query is not read-only: {safetyResult?.Message}");
                    return result;
                }

                // 2. Schema validation (if schema provided)
                if (schema != null && schema.Any())
                {
                    var validateResponse = await _sqlGlot.ValidateAsync(new ValidateRequest
                    {
                        Sql = sql,
                        Dialect = dialect,
                        Schema = schema
                    }, ct);

                    if (validateResponse != null && !validateResponse.Valid)
                    {
                        result.IsValid = false;
                        result.Errors.AddRange(validateResponse.Errors ?? new List<string>());
                        return result;
                    }

                    // 3. Optimize (normalized SQL, better query plans)
                    try
                    {
                        var optimized = await _sqlGlot.OptimizeAsync(sql, dialect, schema, ct);
                        if (optimized != null && string.IsNullOrEmpty(optimized.Error) && !string.IsNullOrWhiteSpace(optimized.OptimizedSql))
                        {
                            result.ValidatedSql = optimized.OptimizedSql;
                        }
                    }
                    catch (Exception ex)
                    {
                        // Optimization failure is non-fatal; keep original SQL
                        result.Warnings.Add($"Optimization skipped: {ex.Message}");
                        _logger.LogWarning(ex, "SQL optimization failed, using original SQL");
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "SQL validation failed for dialect {Dialect}", dialect);
                result.Warnings.Add($"Validation service unavailable: {ex.Message}");
                return result;
            }
        }

        /// <summary>
        /// Lightweight syntax-only check via parse. No schema needed.
        /// </summary>
        public async Task<SqlValidationResult> SyntaxCheckAsync(string sql, string dialect, CancellationToken ct = default)
        {
            var result = new SqlValidationResult { OriginalSql = sql, ValidatedSql = sql, IsValid = true, IsReadOnly = true };

            try
            {
                var parseResult = await _sqlGlot.ParseAsync(new SQLRequest { Sql = sql, Dialect = dialect }, ct);
                if (parseResult?.NormalizedSql != null)
                    result.ValidatedSql = parseResult.NormalizedSql;
            }
            catch (Exception ex)
            {
                result.IsValid = false;
                result.Errors.Add($"Syntax error: {ex.Message}");
            }

            return result;
        }

        /// <summary>
        /// Extract metadata (tables, columns) from a SQL query.
        /// Useful for pre-execution shape verification.
        /// </summary>
        public async Task<MetadataResponse> ExtractMetadataAsync(string sql, string dialect, CancellationToken ct = default)
        {
            try
            {
                return await _sqlGlot.ExtractMetadataAsync(new SQLRequest { Sql = sql, Dialect = dialect }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Metadata extraction failed");
                return new MetadataResponse { Tables = new(), Columns = new(), Error = ex.Message };
            }
        }

        /// <summary>
        /// Validates a batch of SQL payloads in parallel. Returns results keyed by title.
        /// Invalid queries are flagged but not removed -- the caller decides what to do.
        /// </summary>
        public async Task<Dictionary<string, SqlValidationResult>> ValidateBatchAsync(
            List<(string Title, string Sql)> queries,
            string dialect,
            Dictionary<string, List<string>> schema = null,
            CancellationToken ct = default)
        {
            var results = new Dictionary<string, SqlValidationResult>();
            var tasks = queries.Select(async q =>
            {
                var validation = await ValidateAsync(q.Sql, dialect, schema, ct);
                return (q.Title, validation);
            });

            var completed = await Task.WhenAll(tasks);
            foreach (var (title, validation) in completed)
            {
                results[title] = validation;
            }
            return results;
        }

        /// <summary>
        /// Builds the schema dictionary from the OrchestrationContext scoped metadata.
        /// </summary>
        public static Dictionary<string, List<string>> BuildSchemaFromContext(Pipeline.OrchestrationContext context)
        {
            var schema = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (context?.ScopedMetadata == null) return schema;

            foreach (var table in context.ScopedMetadata)
            {
                var tableName = table.TableVertex?.FullName ?? table.TableVertex?.Name;
                if (string.IsNullOrEmpty(tableName)) continue;

                var columns = table.ColumnVertices?
                    .Where(c => !string.IsNullOrEmpty(c?.Name))
                    .Select(c => c.Name)
                    .ToList() ?? new List<string>();

                schema[tableName] = columns;
            }
            return schema;
        }
    }
}
