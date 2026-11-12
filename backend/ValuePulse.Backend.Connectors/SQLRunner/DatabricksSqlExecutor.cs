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