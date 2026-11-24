using Microsoft.AspNetCore.Mvc;
using MySqlX.XDevAPI;
using Newtonsoft.Json;
using System;
using System.Buffers.Text;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Controllers;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace ValuePulse.Backend.API.Utility
{
    public class AirflowJobRequest
    {
        public long ConnectionId { get; set; }
    }

    public class AirflowJobResponse
    {
        public string Message { get; set; }
        public string DagRunId { get; set; }
    }


    public class AirflowApiClient
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private readonly string _username;
        private readonly string _password;
        private readonly ILogger<AirflowApiClient> _logger;

        //public AirflowApiClient(ILogger<AirflowApiClient> logger, string baseUrl = "http://localhost:8080/api/v1", string username = "airflow", string password = "airflow")
        //{
        //    _logger = logger;

        //    _baseUrl = baseUrl;
        //    _username = username;
        //    _password = password;

        //    _httpClient = new HttpClient();

        //    var credentials = Encoding.ASCII.GetBytes($"{_username}:{_password}");
        //    _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentials));
        //    _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        //}

        /// <summary>Airflow REST API (v1) from configuration: Airflow:BaseUrl, Airflow:Username, Airflow:Password.</summary>
        public AirflowApiClient(ILogger<AirflowApiClient> logger, Microsoft.Extensions.Configuration.IConfiguration configuration)
            : this(logger,
                configuration["Airflow:BaseUrl"] ?? "http://localhost:8080/api/v1",
                configuration["Airflow:Username"] ?? "airflow",
                configuration["Airflow:Password"] ?? "")
        {
        }

        public AirflowApiClient(ILogger<AirflowApiClient> logger, string baseUrl, string username, string password)
        {
            _logger = logger;

            _baseUrl = baseUrl;
            _username = username;
            _password = password;

            _httpClient = new HttpClient();

            var credentials = Encoding.ASCII.GetBytes($"{_username}:{_password}");
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentials));
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        public async Task TriggerDagRun(string dagId, long connectionId)
        {
            string url = $"{_baseUrl}/dags/{dagId}/dagRuns";

            var payload = new
            {
                conf = new
                {
                    connectionId = connectionId
                }
            };

            var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync(url, content);

            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"✅ DAG triggered successfully: {result}");
            }
            else
            {
                var error = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"❌ Failed to trigger DAG: {response.StatusCode} - {error}");
            }
        }

        public async Task TriggerConnectionRun(string dagId, List<long> connectionIds)
        {
            string url = $"{_baseUrl}/dags/{dagId}/dagRuns";

            //var payload = new AirflowDagTriggerPayload
            //{
            //    Conf = new DagRunConf(connectionIds)
            //};

            var payload = new
            {
                conf = new
                {
                    connectionIds = connectionIds
                }
            };

            var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync(url, content);

            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"✅ DAG triggered successfully: {result}");
            }
            else
            {
                var error = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"❌ Failed to trigger DAG: {response.StatusCode} - {error}");
            }
        }

        public async Task DeleteConnectionAndStopDagRuns(string dagId, string connectionId)
        {
             
            var dagRunsUrl = $"dags/{dagId}/dagRuns?state=running";
            var response = await _httpClient.GetAsync(dagRunsUrl);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Failed to get DAG runs: {StatusCode}", response.StatusCode);
                //return StatusCode((int)response.StatusCode);
            }

            var content = await response.Content.ReadAsStringAsync();
            var dagRuns = JsonDocument.Parse(content).RootElement.GetProperty("dag_runs");

            foreach (var dagRun in dagRuns.EnumerateArray())
            {
                var runId = dagRun.GetProperty("dag_run_id").GetString();
                if (!runId.Contains(connectionId)) continue;

                // Optional: You could list all task instances first
                var taskId = "check_connection"; // Replace with your actual task ID
                var killUrl = $"dags/{dagId}/dagRuns/{runId}/taskInstances/{taskId}/setState";

                var killPayload = new
                {
                    state = "failed",
                    include_upstream = true,
                    include_downstream = true
                };

                var killResponse = await _httpClient.PostAsync(
                    killUrl,
                    new StringContent(JsonSerializer.Serialize(killPayload), Encoding.UTF8, "application/json")
                );

                if (!killResponse.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Failed to kill task {TaskId} for DAG run {RunId}: {StatusCode}", taskId, runId, killResponse.StatusCode);
                }
            }

            // Now you can delete the connection from your DB
            // await _connectionService.DeleteAsync(connectionId);

            //return Ok(new { message = $"Stopped DAGs for connection {connectionId}" });
        }

        public async Task<List<string>> GetActiveDagIdsAsync()
        {
            var response = await _httpClient.GetAsync($"{_baseUrl}/dags?only_active=true");
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var root = JsonSerializer.Deserialize<JsonDocument>(json);
            return root.RootElement.GetProperty("dags")
                        .EnumerateArray()
                        .Select(d => d.GetProperty("dag_id").GetString())
                        .ToList();
        }

        public async Task<List<DagRunInfo>> GetDagRunsAsync(string dagId, int limit = 5)
        {
            var response = await _httpClient.GetAsync($"{_baseUrl}/dags/{dagId}/dagRuns?order_by=-execution_date&limit={limit}");
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var root = JsonSerializer.Deserialize<JsonDocument>(json);
            return root.RootElement.GetProperty("dag_runs")
                        .EnumerateArray()
                        .Select(run => new DagRunInfo
                        {
                            RunId = run.GetProperty("dag_run_id").GetString(),
                            ExecutionDate = run.GetProperty("execution_date").GetDateTime(),
                            State = run.GetProperty("state").GetString(),
                            StartDate = run.GetProperty("start_date").GetDateTime(),
                            EndDate = run.GetProperty("end_date").GetDateTime(),
                            RunType = run.GetProperty("run_type").GetString()
                        })
                        .ToList();
        }

        public async Task<List<TaskInstanceInfo>> GetTaskInstancesAsync(string dagId, string dagRunId)
        {
            var response = await _httpClient.GetAsync($"{_baseUrl}/dags/{dagId}/dagRuns/{dagRunId}/taskInstances");
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var root = JsonSerializer.Deserialize<JsonDocument>(json);
            return root.RootElement.GetProperty("task_instances")
                        .EnumerateArray()
                        .Select(task => new TaskInstanceInfo
                        {
                            TaskId = task.GetProperty("task_id").GetString(),
                            State = task.GetProperty("state").GetString(),
                            TryNumber = task.GetProperty("try_number").GetInt32(),
                            StartDate = task.GetProperty("start_date").GetDateTime(),
                            EndDate = task.GetProperty("end_date").GetDateTime(),
                            Duration = task.GetProperty("duration").GetDouble()
                        })
                        .ToList();
        }

        public async Task<string> GetTaskLogsAsync(string dagId, string dagRunId, string taskId, int tryNumber = 1)
        {
            var response = await _httpClient.GetAsync($"{_baseUrl}/dags/{dagId}/dagRuns/{dagRunId}/taskInstances/{taskId}/logs/{tryNumber}");
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }
    }



}

public class DagRunInfo
{
    public string RunId { get; set; }
    public DateTime ExecutionDate { get; set; }
    public string State { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string RunType { get; set; }
}

public class TaskInstanceInfo
{
    public string TaskId { get; set; }
    public string State { get; set; }
    public int TryNumber { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public double Duration { get; set; }
}
