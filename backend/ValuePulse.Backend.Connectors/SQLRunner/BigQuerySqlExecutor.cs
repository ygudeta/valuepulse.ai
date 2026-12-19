using System.IO;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Bigquery.v2.Data;
using Google.Cloud.BigQuery.V2;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Explorer;

namespace ValuePulse.Backend.Connectors.SQLRunner
{
    public class BigQuerySqlExecutor
    {
        private readonly BigQueryClient _client;
        private readonly GoogleCredential _credential;
        private readonly string _projectId;

        private static readonly string[] Scopes = { "https://www.googleapis.com/auth/cloud-platform" };

        public BigQuerySqlExecutor(string projectId, string serviceAccountJson)
        {
            _projectId = projectId ?? throw new ArgumentNullException(nameof(projectId));

            var credential = _credential = GoogleCredential.FromJson(serviceAccountJson)
                .CreateScoped(Scopes);

            _client = new BigQueryClientBuilder
            {
                ProjectId = _projectId,
                Credential = credential
            }.Build();
        }

        /// <summary>
        /// Large results as Apache Arrow: the query runs as a job, then its result table is read with the BigQuery
        /// Storage Read API in Arrow format — the serialized schema followed by each serialized record batch is a
        /// valid Arrow IPC stream, written to <paramref name="output"/> as it arrives (no rows held in memory).
        /// One read stream keeps it simple and ordered enough for the grid (DuckDB sorts in the browser).
        /// </summary>
        /// <summary>A dry run: the bytes the query would scan, without running it (BigQuery bills by bytes scanned).</summary>
        public async Task<long?> DryRunBytesAsync(string sql, CancellationToken ct)
        {
            var job = await _client.CreateQueryJobAsync(sql, null, new QueryOptions { UseLegacySql = false, DryRun = true }, ct);
            return job.Resource?.Statistics?.TotalBytesProcessed ?? job.Resource?.Statistics?.Query?.TotalBytesProcessed;
        }

        /// <summary>A dry run that returns BigQuery's own classification of the statement (SELECT, INSERT, SCRIPT, ...).</summary>
        public async Task<string?> DryRunStatementTypeAsync(string sql, CancellationToken ct)
        {
            var job = await _client.CreateQueryJobAsync(sql, null, new QueryOptions { UseLegacySql = false, DryRun = true }, ct);
            return job.Resource?.Statistics?.Query?.StatementType;
        }

        /// <summary>Runs one statement (write-back DDL) and waits for it; throws with BigQuery's message on failure.</summary>
        public async Task ExecuteStatementAsync(string sql, CancellationToken ct)
        {
            var job = await _client.CreateQueryJobAsync(sql, null, new QueryOptions { UseLegacySql = false }, ct);
            job = await job.PollUntilCompletedAsync(cancellationToken: ct);
            job.ThrowOnAnyError();
        }

        /// <summary>Appends CSV rows (header row first) to an existing table with a load job, and waits for it.</summary>
        public async Task UploadCsvAsync(string dataset, string table, Stream csv, CancellationToken ct)
        {
            var job = await _client.UploadCsvAsync(_projectId, dataset, table, null, csv,
                new UploadCsvOptions { SkipLeadingRows = 1, WriteDisposition = WriteDisposition.WriteAppend, AllowQuotedNewlines = true }, ct);
            job = await job.PollUntilCompletedAsync(cancellationToken: ct);
            job.ThrowOnAnyError();
        }

        public async Task<long> StreamArrowAsync(string sql, Stream output, CancellationToken ct)
        {
            var job = await _client.CreateQueryJobAsync(sql, null, new QueryOptions { UseLegacySql = false }, ct);
            job = await job.PollUntilCompletedAsync(cancellationToken: ct);
            job.ThrowOnAnyError();
            var dest = job.Resource.Configuration.Query.DestinationTable;
            var read = await new Google.Cloud.BigQuery.Storage.V1.BigQueryReadClientBuilder { Credential = _credential }.BuildAsync(ct);
            var session = await read.CreateReadSessionAsync($"projects/{_projectId}",
                new Google.Cloud.BigQuery.Storage.V1.ReadSession
                {
                    Table = $"projects/{dest.ProjectId}/datasets/{dest.DatasetId}/tables/{dest.TableId}",
                    DataFormat = Google.Cloud.BigQuery.Storage.V1.DataFormat.Arrow,
                }, 1);
            var schema = session.ArrowSchema?.SerializedSchema;
            if (schema != null && !schema.IsEmpty) await output.WriteAsync(schema.Memory, ct);
            long rows = 0;
            foreach (var stream in session.Streams)
            {
                var rr = read.ReadRows(new Google.Cloud.BigQuery.Storage.V1.ReadRowsRequest { ReadStream = stream.Name });
                await foreach (var resp in rr.GetResponseStream().WithCancellation(ct))
                {
                    if (resp.ArrowRecordBatch == null) continue;
                    await output.WriteAsync(resp.ArrowRecordBatch.SerializedRecordBatch.Memory, ct);
                    rows += resp.RowCount;
                }
            }
            // end-of-stream marker (continuation token + zero length)
            await output.WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0 }, ct);
            return rows;
        }

        public async Task<QueryModel> ExecuteQueryAsync(QueryRequestModel request, CancellationToken cancellationToken = default)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            var queryOptions = new QueryOptions
            {
                UseLegacySql = false
            };

            BigQueryJob job = await _client.CreateQueryJobAsync(request.Input, parameters: null, queryOptions, cancellationToken: cancellationToken);
            job = await job.PollUntilCompletedAsync(cancellationToken: cancellationToken);

            stopwatch.Stop();

            if (job.Status?.ErrorResult != null)
            {
                throw new Exception($"BigQuery query failed: {job.Status.ErrorResult.Message}");
            }

            var columns = new List<ColumnInfo>();
            var rows = new List<List<object>>();

            var result = await job.GetQueryResultsAsync(cancellationToken: cancellationToken);

            if (result.Schema?.Fields != null)
            {
                foreach (var field in result.Schema.Fields)
                {
                    columns.Add(new ColumnInfo
                    {
                        Name = field.Name,
                        Type = field.Type ?? "STRING"
                    });
                }
            }

            foreach (var row in result)
            {
                var parsedRow = new List<object>();
                foreach (var field in result.Schema.Fields)
                {
                    var rawValue = row[field.Name];
                    parsedRow.Add(rawValue == null || rawValue == DBNull.Value ? null : rawValue);
                }
                rows.Add(parsedRow);
            }

            return new QueryModel
            {
                Input = request.Input,
                ExecutedSql = request.Input,
                Output = new OutputModel
                {
                    Columns = new ColumnDataModel
                    {
                        Total = columns.Count,
                        Data = columns
                    },
                    Rows = new RowDataModel
                    {
                        Total = rows.Count.ToString(),
                        Data = rows
                    }
                },
                ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds,
                StartTimeUtc = DateTime.UtcNow,
                EndTimeUtc = DateTime.UtcNow,
                Success = true
            };
        }
    }
}
