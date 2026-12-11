using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Snowflake.Data.Client;
using System.Data;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Explorer;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Connectors.Model.SnowFlake;
using System.Net.Http.Headers;
using Azure;

namespace ValuePulse.Backend.Connectors.SQLRunner
{
    public class SnowflakeSqlRunner
    {
        private readonly HttpClient _httpClient;
        private readonly string _endpoint;
        private readonly string _token;   

        public SnowflakeSqlRunner(SnowflakeConnectionParameters parameters)
        {
            _httpClient = new HttpClient();
            _httpClient.Timeout = TimeSpan.FromMinutes(30);

            // Build base URL from Account
            _endpoint = $"https://{parameters.Account}.snowflakecomputing.com/api/v2/statements";

            // For SQL API, auth is Bearer token (JWT or OAuth) or basic 
            _token = parameters.Password;
        }
        public SnowflakeSqlRunner(SnowflakeConnectionParameters parameters,string endpoint)
        {
            _httpClient = new HttpClient();

            // Build base URL from Account
            _endpoint = endpoint;

            // For SQL API, auth is Bearer token (JWT or OAuth) or basic 
            _token = parameters.Password;
        }

        public async Task<QueryModel> ExecuteQueryAsync(QueryRequestModel request, string warehouse, string database, string schema)
        {
            

            var cleanedQuery = request.Input.Trim().TrimEnd(';');

            
            var limitPattern = @"\s+LIMIT\s+\d+";
            cleanedQuery = Regex.Replace(cleanedQuery, limitPattern, "", RegexOptions.IgnoreCase);

            // Append simple LIMIT clause
            var finalQuery = $"{cleanedQuery} LIMIT {request.Limit}";


            //var requestBody = new
            //{
            //    statement = finalQuery,
            //    //database,
            //    //schema,
            //    warehouse,
            //    timeout = 60,
            //    resultSetMetaData = new { format = "json" }
            //};

            var requestJson = JsonSerializer.Serialize(new
            {
                statement = request.Input,
                warehouse = warehouse,
                timeout = 60
            });

            var apiRequest = new HttpRequestMessage(HttpMethod.Post, $"{_endpoint.TrimEnd('/')}")
            {
                Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
            };

            apiRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            apiRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            apiRequest.Headers.UserAgent.ParseAdd("Valuepulse/1.0");


            var response = await _httpClient.SendAsync(apiRequest);
            if (!response.IsSuccessStatusCode)
            {
                // THIS IS THE CRUCIAL PART
                var errorContent = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"Error: {response.StatusCode}");
                Console.WriteLine($"Error Details: {errorContent}");

                
                throw new HttpRequestException($"Request failed with status code {response.StatusCode}: {errorContent}");
            }
            var json = await response.Content.ReadAsStringAsync();

            using var doc = JsonDocument.Parse(json);
            var statementHandle = doc.RootElement.GetProperty("statementHandle").GetString();

            var result = await GetQueryResultFormatted(statementHandle!, finalQuery);

            result.StatementId = statementHandle;
            //result.ExecutionTimeMs = (DateTime.UtcNow - start).TotalMilliseconds;

            return result;
        }

        public async Task<QueryModel> GetQueryResultFormatted(string statementHandle, string originalInput)
        {
            JsonElement finalResult;

            while (true)
            {
                var pollRequest = new HttpRequestMessage(HttpMethod.Get, $"{_endpoint}/{statementHandle}");
                pollRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                pollRequest.Headers.UserAgent.ParseAdd("MySnowflakeClient/1.0");
                pollRequest.Headers.Accept.Clear();
                pollRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                var pollResponse = await _httpClient.SendAsync(pollRequest);
                var pollJson = await pollResponse.Content.ReadAsStringAsync();

                if (!pollResponse.IsSuccessStatusCode)
                {
                    Console.WriteLine($"Error: {pollResponse.StatusCode}");
                    Console.WriteLine($"Error Details: {pollJson}");
                    throw new HttpRequestException($"Request failed with status code {pollResponse.StatusCode}: {pollJson}");
                }

                using var pollDoc = JsonDocument.Parse(pollJson);
                var root = pollDoc.RootElement;

                // Handle both polling (with status) and final result (without status)
                if (root.TryGetProperty("status", out var statusElement))
                {
                    var status = statusElement.GetString();

                    if (status == "FAILED")
                    {
                        throw new Exception($"Snowflake query failed: {pollJson}");
                    }

                    if (status == "SUCCESS")
                    {
                        finalResult = root;
                        break;
                    }

                    // Otherwise still running — wait and retry
                    await Task.Delay(1000);
                }
                else
                {
                    // No "status" field — assume final result is already returned
                    finalResult = root.Clone();
                    break;
                }
            }

            // Parse columns
            var columns = new List<ColumnInfo>();
            foreach (var col in finalResult.GetProperty("resultSetMetaData").GetProperty("rowType").EnumerateArray())
            {
                columns.Add(new ColumnInfo
                {
                    Name = col.GetProperty("name").GetString(),
                    Type = col.GetProperty("type").GetString()
                });
            }

            // Parse rows
            var rows = new List<List<object>>();
            foreach (var row in finalResult.GetProperty("data").EnumerateArray())
            {
                var parsedRow = new List<object>();
                foreach (var item in row.EnumerateArray())
                {
                    parsedRow.Add(JsonElementToObject(item));
                }
                rows.Add(parsedRow);
            }

            // Return structured result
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
                JsonValueKind.Number => element.TryGetInt64(out long l) ? l : element.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => element.ToString()
            };
        }
    } 
}
