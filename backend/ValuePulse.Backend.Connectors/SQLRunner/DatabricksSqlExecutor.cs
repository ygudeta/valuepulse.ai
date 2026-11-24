using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.Explorer; // Assuming these are your model classes

namespace ValuePulse.Backend.Connectors.SQLRunner
{
    public class DatabricksSqlExecutor
    {
        private readonly HttpClient _httpClient;
        private readonly string _databricksSqlEndpoint;
        private readonly string _accessToken;

        public DatabricksSqlExecutor(string databricksSqlEndpoint, string accessToken)
        {
            _httpClient = new HttpClient();
            _httpClient.Timeout = TimeSpan.FromMinutes(30);
            _databricksSqlEndpoint = EnsureHttpsUri(databricksSqlEndpoint).TrimEnd('/');
            _accessToken = accessToken;

            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        private static string EnsureHttpsUri(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri))
                throw new ArgumentException("Base URI cannot be null or empty", nameof(uri));

            if (!uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                uri = "https://" + uri;
            }

            return uri;
        }

        /// <summary>
        /// Runs a statement with Arrow results in external links (cloud fetch): the warehouse writes Arrow IPC chunks to
        /// cloud storage and each one is handed to <paramref name="onChunk"/> as a stream, in order. The links are
        /// pre-signed, so they are fetched without the workspace token. Returns the warehouse's total row count.
        /// </summary>
        public async Task<long> FetchArrowChunksAsync(string sql, string warehouseId, int rowLimit, Func<Stream, CancellationToken, Task> onChunk, CancellationToken ct)
        {
            var body = JsonSerializer.Serialize(new
            {
                statement = sql.Trim().TrimEnd(';'),
                warehouse_id = warehouseId,
                format = "ARROW_STREAM",
                disposition = "EXTERNAL_LINKS",
                wait_timeout = "30s",
                on_wait_timeout = "CONTINUE",
                row_limit = rowLimit,
            });
            var post = await _httpClient.PostAsync($"{_databricksSqlEndpoint}/api/2.0/sql/statements", new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var text = await post.Content.ReadAsStringAsync(ct);
            if (!post.IsSuccessStatusCode) throw new InvalidOperationException($"Databricks query failed: {text}");
            using var first = JsonDocument.Parse(text);
            var id = first.RootElement.GetProperty("statement_id").GetString();
            var doc = first.RootElement.Clone();
            // wait for the result
            for (var wait = 0; ; wait++)
            {
                var state = doc.GetProperty("status").GetProperty("state").GetString();
                if (state == "SUCCEEDED") break;
                if (state is "FAILED" or "CANCELED" or "CLOSED")
                {
                    var msg = doc.GetProperty("status").TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : state;
                    throw new InvalidOperationException($"Databricks query failed: {msg}");
                }
                await Task.Delay(Math.Min(250 * (wait + 1), 2000), ct);
                var poll = await _httpClient.GetAsync($"{_databricksSqlEndpoint}/api/2.0/sql/statements/{id}", ct);
                poll.EnsureSuccessStatusCode();
                using var pd = JsonDocument.Parse(await poll.Content.ReadAsStringAsync(ct));
                doc = pd.RootElement.Clone();
            }
            var total = doc.TryGetProperty("manifest", out var man) && man.TryGetProperty("total_row_count", out var tr) ? tr.GetInt64() : 0;
            if (!doc.TryGetProperty("result", out var result)) return total;

            using var download = new HttpClient { Timeout = TimeSpan.FromMinutes(30) }; // pre-signed links: no workspace token
            var links = result;
            while (true)
            {
                if (!links.TryGetProperty("external_links", out var list) || list.GetArrayLength() == 0) break;
                string? nextInternal = null;
                foreach (var link in list.EnumerateArray())
                {
                    var url = link.GetProperty("external_link").GetString()!;
                    using var res = await download.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    res.EnsureSuccessStatusCode();
                    await using var stream = await res.Content.ReadAsStreamAsync(ct);
                    await onChunk(stream, ct);
                    nextInternal = link.TryGetProperty("next_chunk_internal_link", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                }
                if (nextInternal == null) break;
                var next = await _httpClient.GetAsync($"{_databricksSqlEndpoint}{nextInternal}", ct);
                next.EnsureSuccessStatusCode();
                using var nd = JsonDocument.Parse(await next.Content.ReadAsStringAsync(ct));
                links = nd.RootElement.Clone();
            }
            return total;
        }

        /// <summary>Runs one statement that returns no rows (write-back DDL) and waits for it to finish; throws with the warehouse's message on failure.</summary>
        public async Task ExecuteStatementAsync(string sql, string warehouseId, CancellationToken ct)
        {
            var body = JsonSerializer.Serialize(new { statement = sql, warehouse_id = warehouseId, wait_timeout = "30s", on_wait_timeout = "CONTINUE" });
            var res = await _httpClient.PostAsync($"{_databricksSqlEndpoint}/api/2.0/sql/statements", new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException(text);
            for (var i = 0; ; i++)
            {
                using var doc = JsonDocument.Parse(text);
                var status = doc.RootElement.GetProperty("status");
                var state = status.GetProperty("state").GetString();
                if (state == "SUCCEEDED") return;
                if (state is "FAILED" or "CANCELED" or "CLOSED")
                    throw new InvalidOperationException(status.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var msg) ? msg.GetString() : state);
                if (i > 300) throw new TimeoutException("The warehouse did not finish the statement in time.");
                await Task.Delay(1000, ct);
                var id = doc.RootElement.GetProperty("statement_id").GetString();
                text = await (await _httpClient.GetAsync($"{_databricksSqlEndpoint}/api/2.0/sql/statements/{id}", ct)).Content.ReadAsStringAsync(ct);
            }
        }

        public async Task<QueryModel> ExecuteQueryAsync(QueryRequestModel request, string warehouseId)
        {
            var cleanedQuery = request.Input.Trim().TrimEnd(';');

            
            var limitPattern = @"\s+LIMIT\s+\d+(\s+OFFSET\s+\d+)?";
            cleanedQuery = Regex.Replace(cleanedQuery, limitPattern, "", RegexOptions.IgnoreCase);

            //var finalQuery = $"{cleanedQuery} LIMIT {request.Limit} OFFSET {request.Skip}";
            var finalQuery = cleanedQuery;

            var requestBody = new
            {
                statement = request.Input,
                warehouse_id = warehouseId
            };

            var json = JsonSerializer.Serialize(requestBody);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync($"{_databricksSqlEndpoint}/api/2.0/sql/statements", content);
            response.EnsureSuccessStatusCode();

            var responseString = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(responseString);
            var statementId = doc.RootElement.GetProperty("statement_id").GetString();

            var result = await GetQueryResultFormatted(statementId, finalQuery);

            return result;
        }

        public OutputModel ConvertDatabricksResponseToOutputModel(JsonElement finalResponse)
        {
            var result = finalResponse.GetProperty("result");
            var schemaColumns = result.GetProperty("manifest").GetProperty("schema").GetProperty("columns");
            var dataRows = result.GetProperty("data_array");

            // Extract columns
            var columns = new List<ColumnInfo>();
            foreach (var col in schemaColumns.EnumerateArray())
            {
                columns.Add(new ColumnInfo
                {
                    Name = col.GetProperty("name").GetString(),
                    Type = col.GetProperty("type_text").GetString()
                });
            }

            // Extract rows
            var rows = new List<List<object>>();
            foreach (var row in dataRows.EnumerateArray())
            {
                var parsedRow = new List<object>();
                foreach (var item in row.EnumerateArray())
                {
                    parsedRow.Add(JsonElementToObject(item));
                }
                rows.Add(parsedRow);
            }

            return new OutputModel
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
            };
        }

        public async Task<QueryModel> GetQueryResultFormatted(string statementId, string originalInput)
        {
            JsonDocument finalPollDoc;
            string status;

            // 1. Wait until the query reaches a terminal state (SUCCEEDED, FAILED, etc.)
            while (true)
            {
                await Task.Delay(1000); // Polling interval
                var pollResponse = await _httpClient.GetAsync($"{_databricksSqlEndpoint}/api/2.0/sql/statements/{statementId}");
                pollResponse.EnsureSuccessStatusCode();

                var pollContent = await pollResponse.Content.ReadAsStringAsync();
                finalPollDoc = JsonDocument.Parse(pollContent);
                status = finalPollDoc.RootElement.GetProperty("status").GetProperty("state").GetString();

                if (status == "SUCCEEDED")
                {
                    break; // Query succeeded, exit loop to process results.
                }

                if (status == "FAILED")
                {
                    // **IMPROVEMENT**: Extract the specific error message for clearer exceptions.
                    var error = finalPollDoc.RootElement.GetProperty("status").GetProperty("error").GetProperty("message").GetString();
                    throw new Exception($"Databricks query failed: {error}");
                }

                if (status != "PENDING" && status != "RUNNING")
                {
                    // Handle other terminal states like CANCELED or CLOSED as failures.
                    throw new Exception($"Query execution stopped unexpectedly. Final state: {status}");
                }
            }

            // 2. Get metadata (column definitions) from the final successful poll response.
            // This is more efficient as it avoids another API call.
            var columns = new List<ColumnInfo>();
            var schemaColumns = finalPollDoc.RootElement
                .GetProperty("manifest")
                .GetProperty("schema")
                .GetProperty("columns");

            foreach (var col in schemaColumns.EnumerateArray())
            {
                columns.Add(new ColumnInfo
                {
                    Name = col.GetProperty("name").GetString(),
                    Type = col.GetProperty("type_text").GetString()
                });
            }

            // 3. Get the first chunk of data.
            var chunkResponse = await _httpClient.GetAsync($"{_databricksSqlEndpoint}/api/2.0/sql/statements/{statementId}/result/chunks/0");
            chunkResponse.EnsureSuccessStatusCode();
            var chunkJson = await chunkResponse.Content.ReadAsStringAsync();
            using var chunkDoc = JsonDocument.Parse(chunkJson);

            var rows = new List<List<object>>();

            // **FIX**: Use TryGetProperty to safely handle queries that return 0 rows.
            // If "data_array" does not exist, the 'if' block is skipped and 'rows' remains empty.
            if (chunkDoc.RootElement.TryGetProperty("data_array", out var dataArrayElement))
            {
                foreach (var row in dataArrayElement.EnumerateArray())
                {
                    var parsedRow = new List<object>();
                    foreach (var item in row.EnumerateArray())
                    {
                        parsedRow.Add(JsonElementToObject(item));
                    }
                    rows.Add(parsedRow);
                }
            }

            // 4. Wrap the results into the final output format.
            return new QueryModel
            {
                Input = originalInput,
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
                }
            };
        }

        private object JsonElementToObject(JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Number => element.TryGetInt64(out long lVal) ? lVal : element.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => element.ToString()
            };
        }
    }
}