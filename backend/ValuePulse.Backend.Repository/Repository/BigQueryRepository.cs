using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.Lineage;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.Graph;
using System.Text.Json;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Connectors.SQLRunner;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.SqLGlot;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Repository.DataQuality;
using System.Security.Cryptography;
using System.Text;
using ValuePulse.Backend.Repository.Helper;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Connectors.Helpers;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.API.Enum;
using ColumnInfo = ValuePulse.Backend.Models.API.Explorer.ColumnInfo;

namespace ValuePulse.Backend.Repository.Repository
{
    public class BigQueryRepository : IConnectionRepository
    {
        private readonly ILogger<BigQueryRepository> _logger;
        private readonly IServiceProvider _serviceProvider;

        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }

        private readonly SqlGlotClient _sqlGlotClient;

        public BigQueryRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<BigQueryRepository> logger,
            SqlGlotClient sqlGlotClient)
        {
            _context = context;
            _serviceProvider = serviceProvider;
            _graphService = graphService;
            _logger = logger;
            _sqlGlotClient = sqlGlotClient;
        }

        private string GenerateDeterministicKey(string canonicalString)
        {
            using (var sha256 = SHA256.Create())
            {
                var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(canonicalString));
                return Convert.ToBase64String(hashBytes)
                    .Replace('+', '-')
                    .Replace('/', '_')
                    .TrimEnd('=');
            }
        }

        private static string BuildServiceAccountJson(Credentials creds, ResourceDetailPost resource)
        {
            if (creds?.ExtensionData != null && creds.ExtensionData.Count > 0)
            {
                var dict = new Dictionary<string, string>();
                foreach (var kvp in creds.ExtensionData)
                {
                var value = kvp.Value.ValueKind == System.Text.Json.JsonValueKind.String
                    ? kvp.Value.GetString() ?? ""
                    : kvp.Value.GetRawText();

                if (kvp.Key == "private_key")
                {
                    value = NormalizePrivateKey(value);
                }

                dict[kvp.Key] = value;
                }
                if (!dict.ContainsKey("type"))
                {
                    dict["type"] = "service_account";
                }
                if (!dict.ContainsKey("project_id") && !string.IsNullOrWhiteSpace(resource?.Project))
                {
                    dict["project_id"] = resource.Project;
                }
                if (!dict.ContainsKey("client_id") && !string.IsNullOrWhiteSpace(resource?.ClientId))
                {
                    dict["client_id"] = resource.ClientId;
                }
                return JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
            }
            return creds?.Password ?? string.Empty;
        }

        private static string NormalizePrivateKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return key;

            var body = key
                .Replace("-----BEGIN PRIVATE KEY-----", " ")
                .Replace("-----END PRIVATE KEY-----", " ")
                .Replace("\\n", " ")
                .Replace("\\r", " ");

            var base64 = new string(body.Where(c => !char.IsWhiteSpace(c)).ToArray());

            if (string.IsNullOrEmpty(base64)) return key;

            return "-----BEGIN PRIVATE KEY-----\n" + base64 + "\n-----END PRIVATE KEY-----\n";
        }

        /// <summary>Bytes a query would scan (BigQuery dry run, after the same identifier quoting as a run); nothing runs.</summary>
        public Task<long?> DryRunBytesAsync(ConnectionDB authConnection, string sql, CancellationToken ct)
        {
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.BigQuery);
            var quoted = SqlIdentifierQuoter.QuoteIdentifiers(sql, dialect);
            return new BigQuerySqlExecutor(authConnection.Resource.Project, BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource))
                .DryRunBytesAsync(quoted, ct);
        }

        public async Task<string> SaveMetadataAsync(long connectionId, ConnectionDB authConnection, CancellationToken cancellationToken)
        {
            var connection = await _context.Connections.FindAsync(connectionId);
            long tenantId = connection.CompanyId;

            string projectId = authConnection.Resource.Project;
            string serviceAccountJson = BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource);

            var metadataExtractor = new BigQueryMetadataExtractor(projectId, serviceAccountJson, (ex, msg) => _logger.LogError(ex, msg));
            using var lineageExtractor = new BigQueryLineageExtractor(projectId, serviceAccountJson, authConnection.Resource.Region);

            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            long parentJobId = parentJob?.Id ?? 0;

            string databaseCanonical = $"bigquery|{connectionId}|{projectId}";
            string databaseKey = GenerateDeterministicKey(databaseCanonical);
            var dbVertex = new DatabaseVertex
            {
                Key = databaseKey,
                ConnectionId = connectionId.ToString(),
                Name = projectId,
                Type = "Project"
            };
            string dbId = await _graphService.UpsertVertexAsync("Database", databaseKey, dbVertex);

            var datasets = metadataExtractor.GetDatasets(cancellationToken);
            var excludedDatasets = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "information_schema" };

            var targetDatasets = !string.IsNullOrEmpty(authConnection.Resource.Dataset)
                ? datasets.Where(d => d.Name.Equals(authConnection.Resource.Dataset, StringComparison.OrdinalIgnoreCase)).ToList()
                : datasets;

            foreach (var dataset in targetDatasets)
            {
                if (excludedDatasets.Contains(dataset.Name)) continue;

                string schemaCanonical = $"{databaseCanonical}|{dataset.Name}";
                string schemaKey = GenerateDeterministicKey(schemaCanonical);
                var schemaVertex = new SchemaVertex
                {
                    Key = schemaKey,
                    Name = dataset.Name,
                    DbName = projectId
                };
                string schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
                await _graphService.UpsertEdgeAsync("HasSchema", dbId, schemaId);

                var tables = metadataExtractor.GetTables(dataset.Name, cancellationToken);
                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = cancellationToken };

                await Parallel.ForEachAsync(tables, parallelOptions, async (table, ct) =>
                {
                    using var scope = _serviceProvider.CreateScope();
                    var scopedScheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                    var scopedRuleService = scope.ServiceProvider.GetRequiredService<IDqRuleSuggestionOrchestrator>();

                    try
                    {
                        string tableCanonical = $"{schemaCanonical}|{table.Name}";
                        string tableKey = GenerateDeterministicKey(tableCanonical);
                        string tableId = $"Table/{tableKey}";
                        bool isView = table.TableType == "VIEW" || table.TableType == "MATERIALIZED VIEW";

                        table.Columns = await metadataExtractor.GetColumnsAsync(table, ct);

                        string currentSchemaHash = SchemaHashUtil.ComputeHash(table.Columns);
                        var existingVertex = await _graphService.GetTableByIdAsync(tableId);

                        bool isNew = existingVertex == null;
                        bool schemaChanged = !isNew && existingVertex.SchemaHash != currentSchemaHash;
                        bool rowCountChanged = !isNew && Math.Abs((table.RowCount ?? 0) - existingVertex.RowCount) > 100;

                        if (isNew || schemaChanged)
                        {
                            List<BigQueryConstraint> fullConstraints = new();

                            if (!isView)
                            {
                                fullConstraints = await metadataExtractor.GetConstraintsAsync(dataset.Name, table.Name, ct);
                                table.Constraints = fullConstraints.Select(c => c.Name).ToList();
                                await metadataExtractor.PopulateTableDetailAsync(table, ct);
                            }

                            var tableVertex = new TableVertex
                            {
                                Key = tableKey,
                                Name = table.Name,
                                FullName = $"{projectId}.{dataset.Name}.{table.Name}",
                                SchemaName = dataset.Name,
                                DataBaseName = projectId,
                                Summary = null,
                                LastSeenAt = DateTime.UtcNow,
                                RowCount = table.RowCount ?? 0,
                                TableType = table.TableType,
                                CreatedDate = table.CreatedAt ?? DateTime.UtcNow,
                                SchemaHash = currentSchemaHash,
                                LastUpdatedAt = DateTime.UtcNow
                            };

                            await _graphService.UpsertVertexAsync("Table", tableKey, tableVertex);
                            await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                            var unifiedTable = FromBigQuery(table, dataset.Name, projectId);

                            foreach (var col in unifiedTable.Columns)
                            {
                                string columnKey = GenerateDeterministicKey($"{tableCanonical}|{col.Name}");
                                var columnVertex = new ColumnVertex
                                {
                                    Key = columnKey,
                                    Name = col.Name,
                                    DataType = col.DataType,
                                    IsNullable = col.IsNullable?.ToString() ?? "True",
                                    Classification = null,
                                    Description = col.Description,
                                    BusinessMeaning = null,
                                    LastSeenAt = DateTime.UtcNow,
                                    CreatedDate = DateTime.UtcNow
                                };

                                if (!isView)
                                {
                                    columnVertex.IsPrimaryKey = false;
                                    columnVertex.IsForeignKey = false;
                                    foreach (var constraint in fullConstraints)
                                    {
                                        if (constraint.Columns.Contains(col.Name))
                                        {
                                            if (constraint.Type == "PRIMARY KEY") columnVertex.IsPrimaryKey = true;
                                            else if (constraint.Type == "FOREIGN KEY")
                                            {
                                                columnVertex.IsForeignKey = true;
                                                if (constraint.ForeignKeyDetails != null)
                                                {
                                                    int idx = constraint.Columns.IndexOf(col.Name);
                                                    if (idx >= 0 && idx < constraint.ForeignKeyDetails.ReferencedColumns.Count)
                                                    {
                                                        columnVertex.ReferencedSchema = constraint.ForeignKeyDetails.ReferencedSchema;
                                                        columnVertex.ReferencedTable = constraint.ForeignKeyDetails.ReferencedTable;
                                                        columnVertex.ReferencedColumn = constraint.ForeignKeyDetails.ReferencedColumns[idx];
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }

                                string columnId = await _graphService.UpsertVertexAsync("Column", columnKey, columnVertex);
                                await _graphService.UpsertEdgeAsync("HasColumn", tableId, columnId);
                            }

                            string statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                            var tableStatsVertex = new TableStatsVertex
                            {
                                Key = statsKey,
                                TableName = table.Name,
                                SchemaName = dataset.Name,
                                EstimatedRowCount = table.RowCount ?? 0,
                                TableSizeInBytes = table.SizeInBytes ?? 0,
                                LastActivityTimestamp = table.LastModified ?? DateTime.MinValue
                            };
                            string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, tableStatsVertex);
                            await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);

                            if (parentJobId > 0)
                            {
                                await scopedScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId, "bigquery");
                            }
                            else
                            {
                                _logger.LogWarning("No active parent job found. Skipping enrichment pipeline for table {Table}", table.Name);
                            }
                        }
                        else
                        {
                            existingVertex.LastSeenAt = DateTime.UtcNow;
                            await _graphService.UpsertVertexAsync("Table", tableKey, existingVertex);
                            await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);
                        }

                        try
                        {
                            var lineage = await lineageExtractor.GetTableLineageAsync(projectId, dataset.Name, table.Name, ct);
                            if (lineage != null && (lineage.Upstreams.Any() || lineage.Downstreams.Any()))
                            {
                                string lineageKey = GenerateDeterministicKey($"{tableCanonical}|lineage");
                                await EnrichLineageWithColumnsAsync(lineage, metadataExtractor);
                                // column lineage: SQLGlot over the statements that built this table (job history has no columns)
                                if (lineage.ColumnLineage == null || lineage.ColumnLineage.Count == 0)
                                    lineage.ColumnLineage = await SqlColumnLineage.ForTableAsync(_sqlGlotClient, (lineage.Queries ?? new()).Select(q => q.QueryText),
                                        "bigquery", projectId, dataset.Name, table.Name, lineage.Upstreams, ct);

                                var lineageVertex = new TableLineageVertex
                                {
                                    Key = lineageKey,
                                    TableLineageResponse = lineage,
                                    Catalog = projectId,
                                    Schema = dataset.Name,
                                    Table = table.Name
                                };
                                string lineageId = await _graphService.UpsertVertexAsync("TableLineage", lineageKey, lineageVertex);
                                await _graphService.UpsertEdgeAsync("HasLineage", tableId, lineageId);
                            }
                        }
                        catch (Exception ex) { _logger.LogWarning(ex, "Lineage fetch failed for {TableName}", table.FullName); }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "CRITICAL FAILURE processing BigQuery table {TableName}", table.FullName);
                    }
                });
            }

            return "Metadata Saved & Pipeline Jobs Enqueued";
        }

        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            string projectId = authConnection.Resource.Project;
            string serviceAccountJson = BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource);

            try
            {
                var metadataExtractor = new BigQueryMetadataExtractor(projectId, serviceAccountJson);
                var datasets = metadataExtractor.GetDatasets(cancellationToken);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "BigQuery connection test failed.");
                throw;
            }
        }

        /// <summary>Runs one statement that returns no rows (write-back DDL). The caller validates it.</summary>
        public Task ExecuteStatementAsync(ConnectionDB authConnection, string sql, CancellationToken cancellationToken) =>
            new BigQuerySqlExecutor(authConnection.Resource.Project, BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource)).ExecuteStatementAsync(sql, cancellationToken);

        /// <summary>Appends CSV rows to dataset.table (bulk loading a WorkIQ sheet as a table).</summary>
        public Task UploadCsvAsync(ConnectionDB authConnection, string dataset, string table, System.IO.Stream csv, CancellationToken cancellationToken) =>
            new BigQuerySqlExecutor(authConnection.Resource.Project, BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource)).UploadCsvAsync(dataset, table, csv, cancellationToken);

        /// <summary>Large results as an Arrow IPC stream (Storage Read API), after the same quoting, safety check and row cap as a query.</summary>
        public async Task<long> StreamArrowAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, System.IO.Stream output, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.BigQuery);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
            var transpiled = (await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect })).TranspiledSql;
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            if (!await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, "bigquery", cancellationToken))
                throw new InvalidOperationException("Unsafe SQL query detected.");
            var runner = new BigQuerySqlExecutor(authConnection.Resource.Project, BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource));
            var sw = Stopwatch.StartNew();
            try
            {
                var rows = await runner.StreamArrowAsync(paged.PaginatedSql, output, cancellationToken);
                await LogQueryAsync(request, sw.Elapsed, (int)rows, true, null, new List<List<object>>(), new List<ColumnInfo>(), transpiled);
                return rows;
            }
            catch (Exception ex)
            {
                await LogQueryAsync(request, sw.Elapsed, 0, false, ex.Message, new List<List<object>>(), new List<ColumnInfo>(), transpiled);
                throw;
            }
        }

        public async Task<QueryModel> ExecuteQuery(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            string projectId = authConnection.Resource.Project;
            string serviceAccountJson = BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource);

            var sqlRunner = new BigQuerySqlExecutor(projectId, serviceAccountJson);

            var queryModel = new QueryModel
            {
                Input = request.Input,
                StatementId = Guid.NewGuid().ToString(),
                StartTimeUtc = DateTime.UtcNow
            };

            var stopwatch = Stopwatch.StartNew();
            bool success = false;
            string errorMessage = null;
            var rows = new List<List<object>>();
            var columns = new List<ColumnInfo>();

            var sourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.BigQuery);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, sourceDialect);

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = sourceDialect,
                TargetDialect = sourceDialect
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            var paginationRequest = new PaginationRequest
            {
                Sql = transpiledQuery,
                Dialect = sourceDialect,
                Limit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 1000,
                Offset = Math.Max(request.Skip, 0)
            };
            var finalQuery = await _sqlGlotClient.AddPaginationSafeAsync(paginationRequest, cancellationToken);
            request.Input = finalQuery.PaginatedSql;

            try
            {
                // read-only runs (verified answers) use the strict check: no "allow when the parser is down" fallback
                bool isSafe = request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.BigQuery.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "bigquery", cancellationToken);
                if (!isSafe)
                {
                    _logger?.LogWarning("Blocked unsafe SQL query from user {UserId}: {Query}", request.UserId ?? "anonymous", request.Input);
                    throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
                }

                if (request.ReadOnlyTransaction)
                {
                    // BigQuery has no read-only transaction: a dry run asks the engine what the statement is, and only a
                    // plain SELECT runs (scripts, DML, DDL and procedure calls are refused before anything runs)
                    var statementType = await sqlRunner.DryRunStatementTypeAsync(request.Input, cancellationToken);
                    if (!ReadOnlyExecution.BigQueryStatementAllowed(statementType))
                        throw new InvalidOperationException($"Only a read-only SELECT can run here (BigQuery classified it as {statementType ?? "unknown"}).");
                }

                var result = await sqlRunner.ExecuteQueryAsync(request, cancellationToken);

                queryModel.ExecutedSql = finalQuery.PaginatedSql;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;
                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                queryModel.Success = true;
                success = true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                queryModel.Success = false;
                queryModel.ErrorMessage = ex.Message;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                _logger.LogError(ex, "[SQL EXECUTION ERROR] BigQuery query failed");
            }
            finally
            {
                stopwatch.Stop();
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, rows, columns, transpiledQuery);
            }
            return queryModel;
        }

        public async Task<QueryModel> ExecuteQueryWithoutPaging(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            string projectId = authConnection.Resource.Project;
            string serviceAccountJson = BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource);

            var sqlRunner = new BigQuerySqlExecutor(projectId, serviceAccountJson);

            var queryModel = new QueryModel
            {
                Input = request.Input,
                StatementId = Guid.NewGuid().ToString(),
                StartTimeUtc = DateTime.UtcNow
            };

            var stopwatch = Stopwatch.StartNew();
            bool success = false;
            string errorMessage = null;
            var rows = new List<List<object>>();
            var columns = new List<ColumnInfo>();

            var sourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.BigQuery);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, sourceDialect);

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = sourceDialect,
                TargetDialect = sourceDialect
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            try
            {
                // read-only runs (verified answers) use the strict check: no "allow when the parser is down" fallback
                bool isSafe = request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.BigQuery.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "bigquery", cancellationToken);
                if (!isSafe)
                {
                    _logger?.LogWarning("Blocked unsafe SQL query from user {UserId}: {Query}", request.UserId ?? "anonymous", request.Input);
                    throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
                }

                if (request.ReadOnlyTransaction)
                {
                    // BigQuery has no read-only transaction: a dry run asks the engine what the statement is, and only a
                    // plain SELECT runs (scripts, DML, DDL and procedure calls are refused before anything runs)
                    var statementType = await sqlRunner.DryRunStatementTypeAsync(request.Input, cancellationToken);
                    if (!ReadOnlyExecution.BigQueryStatementAllowed(statementType))
                        throw new InvalidOperationException($"Only a read-only SELECT can run here (BigQuery classified it as {statementType ?? "unknown"}).");
                }

                var result = await sqlRunner.ExecuteQueryAsync(request, cancellationToken);

                queryModel.ExecutedSql = transpiledQuery;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;
                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                queryModel.Success = true;
                success = true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                _logger.LogError(ex, "[SQL EXECUTION ERROR] BigQuery query without paging failed");
            }
            finally
            {
                stopwatch.Stop();
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, rows, columns, transpiledQuery);
            }
            return queryModel;
        }

        public async Task<QueryModel> ExecuteProfilingQuery(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            string projectId = authConnection.Resource.Project;
            string serviceAccountJson = BuildServiceAccountJson(authConnection.Auth.Credentials, authConnection.Resource);

            var sqlRunner = new BigQuerySqlExecutor(projectId, serviceAccountJson);

            var queryModel = new QueryModel
            {
                Input = request.Input,
                StatementId = Guid.NewGuid().ToString(),
                StartTimeUtc = DateTime.UtcNow
            };

            var stopwatch = Stopwatch.StartNew();
            bool success = false;
            string errorMessage = null;
            var rows = new List<List<object>>();
            var columns = new List<ColumnInfo>();

            var sourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.BigQuery);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, sourceDialect);

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = sourceDialect,
                TargetDialect = sourceDialect
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            var paginationRequest = new PaginationRequest
            {
                Sql = transpiledQuery,
                Dialect = sourceDialect,
                Limit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 1000,
                Offset = Math.Max(request.Skip, 0)
            };
            var finalQuery = await _sqlGlotClient.AddPaginationSafeAsync(paginationRequest, cancellationToken);
            request.Input = finalQuery.PaginatedSql;

            try
            {
                var result = await sqlRunner.ExecuteQueryAsync(request, cancellationToken);

                queryModel.ExecutedSql = finalQuery.PaginatedSql;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;
                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                queryModel.Success = true;
                success = true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                queryModel.Success = false;
                queryModel.ErrorMessage = ex.Message;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                _logger.LogError(ex, "[SQL EXECUTION ERROR] BigQuery profiling query failed");
            }
            finally
            {
                stopwatch.Stop();
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, rows, columns, transpiledQuery);
            }
            return queryModel;
        }

        private static UnifiedTable FromBigQuery(BigQueryTable table, string datasetName, string projectId)
        {
            return new UnifiedTable
            {
                Name = table.Name,
                Schema = datasetName,
                Database = projectId,
                Type = table.TableType ?? "BASE TABLE",
                RowCount = table.RowCount,
                SizeInBytes = table.SizeInBytes,
                LastModifiedAt = table.LastModified,
                SourceSystem = "BigQuery",
                Columns = table.Columns.Select((c, i) => new UnifiedColumn
                {
                    Name = c.Name,
                    DataType = c.RawType ?? c.Type,
                    IsNullable = c.Nullable,
                    OrdinalPosition = i + 1,
                    Description = c.Description
                }).ToList()
            };
        }

        private async Task EnrichLineageWithColumnsAsync(TableLineageResponse lineage, BigQueryMetadataExtractor metadataExtractor)
        {
            async Task PopulateColumnsAsync(List<LineageTableReference> tables)
            {
                if (tables == null) return;

                foreach (var tableRef in tables)
                {
                    if (tableRef?.TableInfo == null || tableRef.SourceType == "file") continue;

                    try
                    {
                        var columns = await metadataExtractor.GetColumnsAsync(
                            tableRef.TableInfo.SchemaName,
                            tableRef.TableInfo.Name);

                        tableRef.Columns = columns
                            .Select(dc => new ColumnVertex
                            {
                                Name = dc.Name,
                                DataType = dc.Type
                            })
                            .ToList();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Column enrichment failed for lineage table {Project}.{Dataset}.{Table}",
                            tableRef.TableInfo.CatalogName, tableRef.TableInfo.SchemaName, tableRef.TableInfo.Name);
                    }
                }
            }

            await PopulateColumnsAsync(lineage.Upstreams);
            await PopulateColumnsAsync(lineage.Downstreams);
        }

        private async Task LogQueryAsync(QueryRequestModel request, TimeSpan duration, int rowCount, bool success, string errorMessage, List<List<object>> rows, List<ColumnInfo> columns, string normalizedSql)
        {
            QueryAudit.Record(request, rowCount, success, normalizedSql);
            try
            {
                var queryLog = new QueryLogDocument
                {
                    _key = Guid.NewGuid().ToString(),
                    Timestamp = DateTimeOffset.UtcNow,
                    UserId = request.UserId ?? "anonymous",
                    SessionId = request.SessionId,
                    QueryText = request.Input,
                    NormalizedQuery = normalizedSql,
                    Dialect = request.Dialect ?? "bigquery",
                    Source = request.UserPrompt != null ? QueryLogSource.Agent : QueryLogSource.UI,
                    ExecutionStats = new QueryExecutionStats
                    {
                        Duration = duration,
                        RowCount = rowCount,
                        Success = success,
                        ErrorMessage = errorMessage
                    },
                    Context = new QueryContext
                    {
                        ClientIp = request.ClientIp,
                        Purpose = "exploration",
                        AgentId = null,
                        UserPrompt = request.UserPrompt
                    },
                    ProductId = request.ProductId,
                    DatabaseId = request.DatabaseId,
                    SchemaName = request.SchemaName,
                    TableName = request.TableName,
                    TableId = request.TableId
                };

                await _graphService.CreateVertexAsync("QueryLog", queryLog);
            }
            catch (Exception logEx)
            {
                _logger.LogError(logEx, "[LOGGING ERROR] Failed to log BigQuery query");
            }
        }
    }
}
