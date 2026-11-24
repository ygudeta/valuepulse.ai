using Google.Apis.Auth.OAuth2;
using Google.Cloud.BigQuery.V2;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO;

namespace ValuePulse.Backend.Connectors.Lineage
{
    public class BigQueryLineageExtractor : IDisposable
    {
        private readonly BigQueryClient _client;
        private readonly string _projectId;
        private readonly string _region;
        private readonly int _lookbackDays;
        private readonly ILogger<BigQueryLineageExtractor>? _logger;
        private bool _disposed;

        private static readonly string[] Scopes = { "https://www.googleapis.com/auth/cloud-platform" };

        public BigQueryLineageExtractor(
            string projectId,
            string serviceAccountJson,
            string? region = null,
            ILogger<BigQueryLineageExtractor>? logger = null,
            int lookbackDays = 90)
        {
            _projectId = projectId ?? throw new ArgumentNullException(nameof(projectId));
            _region = NormalizeRegion(region);
            _lookbackDays = lookbackDays > 0 ? lookbackDays : 90;
            _logger = logger;

            var credential = GoogleCredential.FromJson(serviceAccountJson)
                .CreateScoped(Scopes);

            _client = new BigQueryClientBuilder
            {
                ProjectId = _projectId,
                Credential = credential
            }.Build();
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _client?.Dispose();
                _disposed = true;
            }
        }

        public async Task<TableLineageResponse> GetTableLineageAsync(
            string projectId, string datasetId, string tableId,
            CancellationToken cancellationToken = default)
        {
            var lineageResponse = new TableLineageResponse
            {
                Upstreams = new List<LineageTableReference>(),
                Downstreams = new List<LineageTableReference>(),
                ColumnLineage = new List<ColumnLineageEntry>(),
                Notebooks = new List<NotebookInfo>(),
                Jobs = new List<JobInfo>(),
                Pipelines = new List<PipelineInfo>(),
                Queries = new List<QueryInfo>(),
                Dashboards = new List<DashboardInfo>()
            };

            await PopulateUpstreamsFromJobsAsync(lineageResponse, projectId, datasetId, tableId, cancellationToken);
            await PopulateDownstreamsFromJobsAsync(lineageResponse, projectId, datasetId, tableId, cancellationToken);

            return lineageResponse;
        }

        // Upstreams = tables that feed INTO <projectId.datasetId.tableId>.
        // We look at successful QUERY jobs whose destination is the target table and
        // collect every table they read from (referenced_tables). This captures
        // CREATE TABLE AS SELECT, INSERT ... SELECT, MERGE and materialized views.
        private async Task PopulateUpstreamsFromJobsAsync(
            TableLineageResponse response, string projectId, string datasetId, string tableId,
            CancellationToken cancellationToken)
        {
            var fromClause = BuildJobsFromClause();
            var sql = $@"
                SELECT
                    rt.project_id   AS upstream_project,
                    rt.dataset_id   AS upstream_dataset,
                    rt.table_id     AS upstream_table,
                    j.job_id        AS job_id,
                    j.statement_type AS statement_type,
                    j.creation_time AS creation_time,
                    j.user_email    AS user_email,
                    j.query         AS query
                FROM {fromClause} j
                CROSS JOIN UNNEST(
                    IFNULL(j.referenced_tables, ARRAY<STRUCT<project_id STRING, dataset_id STRING, table_id STRING>>[])
                ) AS rt
                WHERE j.job_type = 'QUERY'
                    AND j.state = 'DONE'
                    AND j.error_result IS NULL
                    AND j.creation_time >= TIMESTAMP_SUB(CURRENT_TIMESTAMP(), INTERVAL {_lookbackDays} DAY)
                    AND LOWER(j.destination_table.project_id) = LOWER(@projectId)
                    AND LOWER(j.destination_table.dataset_id) = LOWER(@datasetId)
                    AND LOWER(j.destination_table.table_id)   = LOWER(@tableId)
                    AND NOT (
                        LOWER(rt.project_id) = LOWER(@projectId)
                        AND LOWER(rt.dataset_id) = LOWER(@datasetId)
                        AND LOWER(rt.table_id)   = LOWER(@tableId)
                    )
                ORDER BY j.creation_time DESC";

            BigQueryParameter[] parameters =
            {
                new BigQueryParameter("projectId", BigQueryDbType.String, projectId),
                new BigQueryParameter("datasetId", BigQueryDbType.String, datasetId),
                new BigQueryParameter("tableId", BigQueryDbType.String, tableId)
            };

            await ExecuteAndMapAsync(response, sql, parameters, isUpstream: true, cancellationToken);
        }

        // Downstreams = tables derived FROM <projectId.datasetId.tableId>.
        // We look at successful QUERY jobs that read from the target table
        // (target present in referenced_tables) and collect their destination table.
        private async Task PopulateDownstreamsFromJobsAsync(
            TableLineageResponse response, string projectId, string datasetId, string tableId,
            CancellationToken cancellationToken)
        {
            var fromClause = BuildJobsFromClause();
            var sql = $@"
                SELECT
                    j.destination_table.project_id AS downstream_project,
                    j.destination_table.dataset_id AS downstream_dataset,
                    j.destination_table.table_id   AS downstream_table,
                    j.job_id        AS job_id,
                    j.statement_type AS statement_type,
                    j.creation_time AS creation_time,
                    j.user_email    AS user_email,
                    j.query         AS query
                FROM {fromClause} j
                WHERE j.job_type = 'QUERY'
                    AND j.state = 'DONE'
                    AND j.error_result IS NULL
                    AND j.creation_time >= TIMESTAMP_SUB(CURRENT_TIMESTAMP(), INTERVAL {_lookbackDays} DAY)
                    AND j.destination_table.table_id IS NOT NULL
                    AND NOT STARTS_WITH(j.destination_table.dataset_id, '_')
                    AND EXISTS (
                        SELECT 1
                        FROM UNNEST(
                            IFNULL(j.referenced_tables, ARRAY<STRUCT<project_id STRING, dataset_id STRING, table_id STRING>>[])
                        ) AS rt
                        WHERE LOWER(rt.project_id) = LOWER(@projectId)
                            AND LOWER(rt.dataset_id) = LOWER(@datasetId)
                            AND LOWER(rt.table_id)   = LOWER(@tableId)
                    )
                    AND NOT (
                        LOWER(j.destination_table.project_id) = LOWER(@projectId)
                        AND LOWER(j.destination_table.dataset_id) = LOWER(@datasetId)
                        AND LOWER(j.destination_table.table_id)   = LOWER(@tableId)
                    )
                ORDER BY j.creation_time DESC";

            BigQueryParameter[] parameters =
            {
                new BigQueryParameter("projectId", BigQueryDbType.String, projectId),
                new BigQueryParameter("datasetId", BigQueryDbType.String, datasetId),
                new BigQueryParameter("tableId", BigQueryDbType.String, tableId)
            };

            await ExecuteAndMapAsync(response, sql, parameters, isUpstream: false, cancellationToken);
        }

        private async Task ExecuteAndMapAsync(
            TableLineageResponse response, string sql, BigQueryParameter[] parameters,
            bool isUpstream, CancellationToken cancellationToken)
        {
            try
            {
                var results = await _client.ExecuteQueryAsync(sql,
                    parameters: parameters,
                    cancellationToken: cancellationToken);

                var seenTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenJobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenQueries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var row in results)
                {
                    var refProject = isUpstream
                        ? row["upstream_project"]?.ToString()
                        : row["downstream_project"]?.ToString();
                    var refDataset = isUpstream
                        ? row["upstream_dataset"]?.ToString()
                        : row["downstream_dataset"]?.ToString();
                    var refTable = isUpstream
                        ? row["upstream_table"]?.ToString()
                        : row["downstream_table"]?.ToString();

                    if (!string.IsNullOrEmpty(refProject)
                        && !string.IsNullOrEmpty(refDataset)
                        && !string.IsNullOrEmpty(refTable)
                        && seenTables.Add($"{refProject}.{refDataset}.{refTable}"))
                    {
                        var reference = new LineageTableReference
                        {
                            TableInfo = new TableInfo
                            {
                                CatalogName = refProject,
                                SchemaName = refDataset,
                                Name = refTable
                            },
                            SourceType = "table"
                        };

                        var jobId = row["job_id"]?.ToString();
                        var statementType = row["statement_type"]?.ToString();
                        var creationTime = row["creation_time"] as DateTime?;

                        if (!string.IsNullOrEmpty(jobId))
                        {
                            reference.QueryId = jobId;
                            reference.QueryType = statementType;
                            reference.QueryTime = creationTime;
                        }

                        if (isUpstream)
                            response.Upstreams.Add(reference);
                        else
                            response.Downstreams.Add(reference);
                    }

                    AddJob(response, row, seenJobs);
                    AddQuery(response, row, seenQueries);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex,
                    "Failed to populate {Direction} lineage from JOBS_BY_PROJECT for {Project}.{Dataset}.{Table} in region {Region}",
                    isUpstream ? "upstream" : "downstream", _projectId, parameters[1].Value, parameters[2].Value, _region);
                // without a logger the failure (typically a missing bigquery.jobs.listAll permission) must still be visible
                if (_logger == null)
                    Console.Error.WriteLine($"BigQuery lineage ({(isUpstream ? "upstream" : "downstream")}) for {_projectId}.{parameters[1].Value}.{parameters[2].Value} failed: {ex.Message}");
            }
        }

        private void AddJob(TableLineageResponse response, BigQueryRow row, HashSet<string> seenJobs)
        {
            var jobId = row["job_id"]?.ToString();
            if (string.IsNullOrEmpty(jobId) || !seenJobs.Add(jobId)) return;

            var statementType = row["statement_type"]?.ToString();

            response.Jobs.Add(new JobInfo
            {
                JobId = jobId,
                JobName = string.IsNullOrEmpty(statementType) ? "QUERY" : statementType,
                Url = $"https://console.cloud.google.com/bigquery?project={Uri.EscapeDataString(_projectId)}"
            });
        }

        private void AddQuery(TableLineageResponse response, BigQueryRow row, HashSet<string> seenQueries)
        {
            var jobId = row["job_id"]?.ToString();
            var queryText = row["query"]?.ToString();
            if (string.IsNullOrEmpty(jobId) || string.IsNullOrEmpty(queryText) || !seenQueries.Add(jobId)) return;

            var creationTime = (row["creation_time"] as DateTime?)?.ToString("o", CultureInfo.InvariantCulture);

            response.Queries.Add(new QueryInfo
            {
                QueryId = jobId,
                QueryText = queryText.Length > 2000 ? queryText.Substring(0, 2000) : queryText,
                EndTime = creationTime
            });
        }

        private string BuildJobsFromClause()
        {
            return $"`{_projectId}`.`{_region}`.INFORMATION_SCHEMA.JOBS";
        }

        private static string NormalizeRegion(string? region)
        {
            if (string.IsNullOrWhiteSpace(region)) return "region-us";

            var value = region.Trim().ToLowerInvariant();
            if (value.StartsWith("region-", StringComparison.OrdinalIgnoreCase)) return value;

            return $"region-{value}";
        }
    }
}
