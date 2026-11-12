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
        private readonly string _projectId;

        private static readonly string[] Scopes = { "https://www.googleapis.com/auth/cloud-platform" };

        public BigQuerySqlExecutor(string projectId, string serviceAccountJson)
        {
            _projectId = projectId ?? throw new ArgumentNullException(nameof(projectId));

            var credential = GoogleCredential.FromJson(serviceAccountJson)
                .CreateScoped(Scopes);

            _client = new BigQueryClientBuilder
            {
                ProjectId = _projectId,
                Credential = credential
            }.Build();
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
