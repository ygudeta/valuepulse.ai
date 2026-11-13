using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Net.Http.Json;
using System.Linq;
using ValuePulse.Backend.Models.Graph.DTO;
using System.Collections.Concurrent;

namespace ValuePulse.Backend.Connectors.Lineage
{
    public class DatabricksLineageClient : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUri;
        private bool _disposed;

        private readonly ConcurrentDictionary<string, string> _nameCache = new();
        private readonly ConcurrentDictionary<string, List<TableInfo>> _jobTableCache = new();

        private readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        private const string TableLineageEndpoint = "/api/2.0/lineage-tracking/table-lineage";
        private const string ColumnLineageEndpoint = "/api/2.0/lineage-tracking/column-lineage";

        public DatabricksLineageClient(string baseUri, string patToken)
        {
            _baseUri = EnsureHttpsStrict(baseUri).TrimEnd('/');

            _httpClient = new HttpClient();
            if (string.IsNullOrWhiteSpace(patToken)) throw new ArgumentException("Token cannot be empty.");
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", patToken.Trim());
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        [Obsolete("warehouseId is unused. Use the two-parameter constructor instead.")]
        public DatabricksLineageClient(string baseUri, string patToken, string warehouseId)
            : this(baseUri, patToken) { }

        public void Dispose()
        {
            if (!_disposed)
            {
                _httpClient?.Dispose();
                _disposed = true;
            }
        }

        private static string EnsureHttpsStrict(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri)) return "";
            if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return "https://" + uri.Substring(7);
            if (!uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "https://" + uri;
            return uri;
        }

        /// <summary>
        /// Column lineage for one column from the REST lineage-tracking API (GET column-lineage): the columns it is
        /// computed from (upstream) and the columns computed from it (downstream). Used when the
        /// system.access.column_lineage table is not available.
        /// </summary>
        public async Task<List<ColumnLineageEntry>> GetColumnLineageAsync(string qualifiedTableName, string columnName, CancellationToken cancellationToken = default)
        {
            var (catalog, schema, table) = ParseQualifiedName(qualifiedTableName.Replace("`", "").Trim());
            var url = $"{_baseUri}{ColumnLineageEndpoint}?table_name={Uri.EscapeDataString($"{catalog}.{schema}.{table}")}&column_name={Uri.EscapeDataString(columnName)}";
            var response = await _httpClient.GetAsync(url, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return new List<ColumnLineageEntry>();
            response.EnsureSuccessStatusCode();
            var root = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, cancellationToken);
            var self = new ColumnInfo { Name = columnName, TableInfo = new TableInfo { CatalogName = catalog, SchemaName = schema, Name = table } };
            ColumnInfo Col(JsonElement e) => new ColumnInfo
            {
                Name = GetStringSafe(e, "name"),
                TableInfo = new TableInfo { CatalogName = GetStringSafe(e, "catalog_name"), SchemaName = GetStringSafe(e, "schema_name"), Name = GetStringSafe(e, "table_name") }
            };
            var result = new List<ColumnLineageEntry>();
            if (TryGetPropertyIgnoreCase(root, "upstream_cols", out var ups) && ups.ValueKind == JsonValueKind.Array)
                foreach (var e in ups.EnumerateArray())
                    result.Add(new ColumnLineageEntry { SourceColumn = Col(e), TargetColumn = self, Direction = "upstream", LastSeen = GetStringSafe(e, "lineage_timestamp") });
            if (TryGetPropertyIgnoreCase(root, "downstream_cols", out var downs) && downs.ValueKind == JsonValueKind.Array)
                foreach (var e in downs.EnumerateArray())
                    result.Add(new ColumnLineageEntry { SourceColumn = self, TargetColumn = Col(e), Direction = "downstream", LastSeen = GetStringSafe(e, "lineage_timestamp") });
            return result.Where(r => !string.IsNullOrEmpty(r.SourceColumn.Name) && !string.IsNullOrEmpty(r.TargetColumn.Name)).ToList();
        }

        public async Task<TableLineageResponse> GetTableLineageWithColumnsNewAsync(string qualifiedTableName, bool includeEntityLineage = true)
        {
            var cleanName = qualifiedTableName.Replace("`", "").Trim();
            var (catalog, schema, table) = ParseQualifiedName(cleanName);
            var fullTableName = $"{catalog}.{schema}.{table}";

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

            var tableQueryString = $"?table_name={Uri.EscapeDataString(fullTableName)}&include_entity_lineage={includeEntityLineage.ToString().ToLower()}";
            var tableUrl = $"{_baseUri}{TableLineageEndpoint}{tableQueryString}";

            var tableResponse = await _httpClient.GetAsync(tableUrl);

            if (tableResponse.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            tableResponse.EnsureSuccessStatusCode();

            var root = await tableResponse.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions);

            // ---------------------
            // 1. Parse Upstreams
            // ---------------------
            if (TryGetPropertyIgnoreCase(root, "upstreams", out var upstreams))
            {
                foreach (var element in upstreams.EnumerateArray())
                {
                    var refItem = ParseTableOrFile(element) ?? new LineageTableReference();
                    await ExtractEntityLineageForRefAsync(element, refItem, lineageResponse);
                    refItem.SourceType = DetermineSourceType(refItem);

                    if (refItem.SourceType != null)
                        lineageResponse.Upstreams.Add(refItem);
                }
            }

            // ---------------------
            // 2. Parse Downstreams
            // ---------------------
            if (TryGetPropertyIgnoreCase(root, "downstreams", out var downstreams))
            {
                foreach (var element in downstreams.EnumerateArray())
                {
                    var refItem = ParseTableOrFile(element) ?? new LineageTableReference();
                    await ExtractEntityLineageForRefAsync(element, refItem, lineageResponse);
                    refItem.SourceType = DetermineSourceType(refItem);

                    if (refItem.SourceType != null)
                        lineageResponse.Downstreams.Add(refItem);
                }
            }

            // ---------------------
            // 3. Resolve job/pipeline-only nodes to find the real tables behind them
            // ---------------------
            await ResolveJobOnlyNodesAsync(lineageResponse.Upstreams);
            await ResolveJobOnlyNodesAsync(lineageResponse.Downstreams);

            return lineageResponse;
        }

        // -----------------------------------------------------------------
        //  Job / Pipeline resolution -- traces through intermediary nodes
        // -----------------------------------------------------------------

        /// <summary>
        /// For each entry that is a job-only or pipeline-only node (no tableInfo),
        /// attempts to resolve the underlying source/target tables by inspecting the
        /// Databricks Jobs and Pipelines APIs.
        /// </summary>
        private async Task ResolveJobOnlyNodesAsync(List<LineageTableReference> refs)
        {
            if (refs == null) return;

            var resolved = new List<LineageTableReference>();

            for (int i = refs.Count - 1; i >= 0; i--)
            {
                var refItem = refs[i];
                if (refItem.TableInfo != null || refItem.FileInfo != null)
                    continue;

                var tables = new List<TableInfo>();

                foreach (var pipeline in refItem.PipelineInfos)
                {
                    var pipelineTables = await GetPipelineSourceTablesAsync(pipeline.PipelineId);
                    tables.AddRange(pipelineTables);
                }

                if (!tables.Any())
                {
                    foreach (var job in refItem.JobInfos)
                    {
                        var jobTables = await GetJobSourceTablesAsync(job.JobId);
                        tables.AddRange(jobTables);
                    }
                }

                if (tables.Any())
                {
                    refs.RemoveAt(i);

                    foreach (var tableInfo in tables)
                    {
                        var newRef = new LineageTableReference
                        {
                            TableInfo = tableInfo,
                            SourceType = "table",
                            JobInfos = new List<JobInfo>(refItem.JobInfos),
                            PipelineInfos = new List<PipelineInfo>(refItem.PipelineInfos),
                            NotebookInfos = new List<NotebookInfo>(refItem.NotebookInfos),
                            DashboardInfos = new List<DashboardInfo>(refItem.DashboardInfos),
                            QueryInfos = new List<QueryInfo>(refItem.QueryInfos)
                        };
                        resolved.Add(newRef);
                    }
                }
            }

            refs.AddRange(resolved);
        }

        /// <summary>
        /// Calls the Jobs API to inspect a job's task list and extract any
        /// pipeline_task references, which can in turn resolve to source tables.
        /// </summary>
        private async Task<List<TableInfo>> GetJobSourceTablesAsync(string jobId)
        {
            if (_jobTableCache.TryGetValue($"job:{jobId}", out var cached)) return cached;

            var result = new List<TableInfo>();

            try
            {
                var response = await _httpClient.GetAsync($"{_baseUri}/api/2.1/jobs/get?job_id={jobId}");
                if (!response.IsSuccessStatusCode)
                {
                    _jobTableCache[$"job:{jobId}"] = result;
                    return result;
                }

                var root = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions);

                if (TryGetPropertyIgnoreCase(root, "settings", out var settings) &&
                    TryGetPropertyIgnoreCase(settings, "tasks", out var tasks))
                {
                    foreach (var task in tasks.EnumerateArray())
                    {
                        if (TryGetPropertyIgnoreCase(task, "pipeline_task", out var pipelineTask))
                        {
                            var pipelineId = GetStringSafe(pipelineTask, "pipeline_id");
                            if (pipelineId != null)
                            {
                                var pipelineTables = await GetPipelineSourceTablesAsync(pipelineId);
                                result.AddRange(pipelineTables);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Permissions or cross-workspace issues -- return empty
            }

            _jobTableCache[$"job:{jobId}"] = result;
            return result;
        }

        /// <summary>
        /// Calls the Pipelines API for a DLT pipeline and extracts source table names
        /// from the pipeline spec (catalog, target_schema, and dataset definitions).
        /// </summary>
        private async Task<List<TableInfo>> GetPipelineSourceTablesAsync(string pipelineId)
        {
            if (_jobTableCache.TryGetValue($"pipeline:{pipelineId}", out var cached)) return cached;

            var result = new List<TableInfo>();

            try
            {
                var response = await _httpClient.GetAsync($"{_baseUri}/api/2.0/pipelines/{pipelineId}");
                if (!response.IsSuccessStatusCode)
                {
                    _jobTableCache[$"pipeline:{pipelineId}"] = result;
                    return result;
                }

                var root = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions);

                if (TryGetPropertyIgnoreCase(root, "spec", out var spec))
                {
                    var catalog = GetStringSafe(spec, "catalog") ?? "hive_metastore";
                    var targetSchema = GetStringSafe(spec, "target") ?? GetStringSafe(spec, "target_schema") ?? "default";

                    if (TryGetPropertyIgnoreCase(spec, "tables", out var tables))
                    {
                        foreach (var table in tables.EnumerateArray())
                        {
                            var name = GetStringSafe(table, "name");
                            var sourceCatalog = GetStringSafe(table, "source_catalog_name") ?? catalog;
                            var sourceSchema = GetStringSafe(table, "source_schema_name") ?? targetSchema;

                            if (!string.IsNullOrEmpty(name))
                            {
                                result.Add(new TableInfo
                                {
                                    CatalogName = sourceCatalog,
                                    SchemaName = sourceSchema,
                                    Name = name
                                });
                            }
                        }
                    }

                    if (!result.Any() && !string.IsNullOrEmpty(targetSchema))
                    {
                        var pipelineName = GetStringSafe(root, "name") ?? pipelineId;
                        if (TryGetPropertyIgnoreCase(spec, "libraries", out var libraries))
                        {
                            foreach (var lib in libraries.EnumerateArray())
                            {
                                if (TryGetPropertyIgnoreCase(lib, "notebook", out var notebook))
                                {
                                    var path = GetStringSafe(notebook, "path");
                                    if (!string.IsNullOrEmpty(path))
                                    {
                                        var tableName = System.IO.Path.GetFileNameWithoutExtension(path);
                                        result.Add(new TableInfo
                                        {
                                            CatalogName = catalog,
                                            SchemaName = targetSchema,
                                            Name = tableName
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Permissions or cross-workspace issues -- return empty
            }

            _jobTableCache[$"pipeline:{pipelineId}"] = result;
            return result;
        }

        // -----------------------------------------------------------------
        //  SourceType determination (shared by upstream + downstream)
        // -----------------------------------------------------------------

        private static string DetermineSourceType(LineageTableReference refItem)
        {
            if (refItem.TableInfo != null) return "table";
            if (refItem.FileInfo != null) return "file";
            if (refItem.DashboardInfos.Any()) return "dashboard";
            if (refItem.NotebookInfos.Any() && !refItem.JobInfos.Any() && !refItem.PipelineInfos.Any()) return "notebook";
            if (refItem.PipelineInfos.Any() && !refItem.JobInfos.Any()) return "pipeline";
            if (refItem.JobInfos.Any() || refItem.NotebookInfos.Any() || refItem.PipelineInfos.Any()) return "job";
            return null;
        }

        // -----------------------------------------------------------------
        //  Name Resolution Helpers
        // -----------------------------------------------------------------

        private async Task<string> GetPipelineNameAsync(string pipelineId)
        {
            if (_nameCache.TryGetValue($"pipeline:{pipelineId}", out var cachedName)) return cachedName;

            try
            {
                var response = await _httpClient.GetAsync($"{_baseUri}/api/2.0/pipelines/{pipelineId}");
                if (response.IsSuccessStatusCode)
                {
                    var root = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions);
                    if (TryGetPropertyIgnoreCase(root, "name", out var nameProp))
                    {
                        var name = nameProp.GetString();
                        _nameCache[$"pipeline:{pipelineId}"] = name;
                        return name;
                    }
                }
            }
            catch
            {
            }

            return pipelineId;
        }

        private async Task<string> GetJobNameAsync(string jobId)
        {
            if (_nameCache.TryGetValue($"job:{jobId}", out var cachedName)) return cachedName;

            try
            {
                var response = await _httpClient.GetAsync($"{_baseUri}/api/2.1/jobs/get?job_id={jobId}");
                if (!response.IsSuccessStatusCode) return null;

                var root = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions);
                if (TryGetPropertyIgnoreCase(root, "settings", out var settings) &&
                    TryGetPropertyIgnoreCase(settings, "name", out var nameProp))
                {
                    var name = nameProp.GetString();
                    _nameCache[$"job:{jobId}"] = name;
                    return name;
                }
            }
            catch
            {
            }

            return null;
        }

        // -----------------------------------------------------------------
        //  Entity extraction (Jobs, Pipelines, Notebooks, Dashboards, Queries)
        // -----------------------------------------------------------------

        private async Task ExtractEntityLineageForRefAsync(JsonElement element, LineageTableReference refItem, TableLineageResponse globalResponse)
        {
            // 1. Jobs
            if (TryGetPropertyIgnoreCase(element, "jobInfos", out var jobs) || TryGetPropertyIgnoreCase(element, "job_infos", out jobs))
            {
                foreach (var job in jobs.EnumerateArray())
                {
                    var id = GetStringSafe(job, "job_id") ?? GetStringSafe(job, "id");

                    long? workspaceId = null;
                    if (TryGetPropertyIgnoreCase(job, "workspace_id", out var wsProp) && wsProp.ValueKind == JsonValueKind.Number)
                        workspaceId = wsProp.GetInt64();

                    if (id != null)
                    {
                        var name = await GetJobNameAsync(id);
                        if (name == null) name = workspaceId.HasValue ? "External Job" : $"Job {id}";

                        var jobInfo = new JobInfo
                        {
                            JobId = id,
                            JobName = name,
                            Url = $"{_baseUri}#job/{id}"
                        };

                        refItem.JobInfos.Add(jobInfo);
                        globalResponse.Jobs.Add(jobInfo);
                    }
                }
            }

            // 2. Pipelines (DLT)
            if (TryGetPropertyIgnoreCase(element, "pipelineInfos", out var pipelines) || TryGetPropertyIgnoreCase(element, "pipeline_infos", out pipelines))
            {
                foreach (var pipe in pipelines.EnumerateArray())
                {
                    var id = GetStringSafe(pipe, "pipeline_id") ?? GetStringSafe(pipe, "id");
                    if (id != null)
                    {
                        var name = await GetPipelineNameAsync(id);
                        var pipeInfo = new PipelineInfo { PipelineId = id, PipelineName = name, Url = $"{_baseUri}/pipelines/{id}" };

                        refItem.PipelineInfos.Add(pipeInfo);
                        globalResponse.Pipelines.Add(pipeInfo);
                    }
                }
            }

            // 3. Notebooks
            if (TryGetPropertyIgnoreCase(element, "notebookInfos", out var notebooks) || TryGetPropertyIgnoreCase(element, "notebook_infos", out notebooks))
            {
                foreach (var nb in notebooks.EnumerateArray())
                {
                    var id = GetStringSafe(nb, "notebook_id") ?? GetStringSafe(nb, "id");
                    if (id != null)
                    {
                        var path = GetStringSafe(nb, "notebook_path") ?? GetStringSafe(nb, "path");
                        var nbInfo = new NotebookInfo
                        {
                            NotebookId = id,
                            Path = path,
                            Url = $"{_baseUri}#notebook/{id}"
                        };
                        refItem.NotebookInfos.Add(nbInfo);
                        globalResponse.Notebooks.Add(nbInfo);
                    }
                }
            }

            // 4. Dashboards
            if (TryGetPropertyIgnoreCase(element, "dashboardInfos", out var dashboards) || TryGetPropertyIgnoreCase(element, "dashboard_infos", out dashboards))
            {
                foreach (var db in dashboards.EnumerateArray())
                {
                    var id = GetStringSafe(db, "dashboard_id") ?? GetStringSafe(db, "id");
                    if (id != null)
                    {
                        var name = GetStringSafe(db, "dashboard_name") ?? GetStringSafe(db, "name") ?? id;
                        var dbInfo = new DashboardInfo
                        {
                            DashboardId = id,
                            DashboardName = name,
                            Url = $"{_baseUri}/sql/dashboards/{id}"
                        };

                        refItem.DashboardInfos.Add(dbInfo);
                        globalResponse.Dashboards.Add(dbInfo);
                    }
                }
            }

            // 5. Queries
            if (TryGetPropertyIgnoreCase(element, "queryInfos", out var queries) || TryGetPropertyIgnoreCase(element, "query_infos", out queries))
            {
                foreach (var q in queries.EnumerateArray())
                {
                    var id = GetStringSafe(q, "query_id") ?? GetStringSafe(q, "id");
                    if (id != null)
                    {
                        var queryInfo = new QueryInfo
                        {
                            QueryId = id,
                            QueryText = GetStringSafe(q, "query_text"),
                            EndTime = GetStringSafe(q, "end_time") ?? GetStringSafe(q, "endTime")
                        };

                        refItem.QueryInfos.Add(queryInfo);
                        globalResponse.Queries.Add(queryInfo);
                    }
                }
            }
        }

        // -----------------------------------------------------------------
        //  JSON Parsing Helpers
        // -----------------------------------------------------------------

        private LineageTableReference ParseTableOrFile(JsonElement element)
        {
            var refItem = new LineageTableReference();
            bool hasData = false;

            if (TryGetPropertyIgnoreCase(element, "tableInfo", out var tableInfo) ||
                TryGetPropertyIgnoreCase(element, "table_info", out tableInfo))
            {
                var catalog = GetStringSafe(tableInfo, "catalog_name") ?? GetStringSafe(tableInfo, "catalogName");
                var schema = GetStringSafe(tableInfo, "schema_name") ?? GetStringSafe(tableInfo, "schemaName");
                var name = GetStringSafe(tableInfo, "name");

                if (!string.IsNullOrEmpty(name))
                {
                    refItem.TableInfo = new TableInfo
                    {
                        CatalogName = string.IsNullOrWhiteSpace(catalog) ? "hive_metastore" : catalog,
                        SchemaName = schema ?? "default",
                        Name = name
                    };
                    hasData = true;
                }
            }
            else if (TryGetPropertyIgnoreCase(element, "fileInfo", out var fileInfo) ||
                     TryGetPropertyIgnoreCase(element, "file_info", out fileInfo))
            {
                try
                {
                    refItem.FileInfo = JsonSerializer.Deserialize<FileInfoDto>(fileInfo.GetRawText(), _jsonOptions);
                    hasData = true;
                }
                catch { }
            }

            return hasData ? refItem : null;
        }

        private bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                value = default;
                return false;
            }

            if (element.TryGetProperty(propertyName, out value)) return true;

            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private string GetStringSafe(JsonElement element, string propertyName)
        {
            if (TryGetPropertyIgnoreCase(element, propertyName, out var prop))
            {
                if (prop.ValueKind == JsonValueKind.String)
                    return prop.GetString();

                if (prop.ValueKind == JsonValueKind.Number)
                    return prop.GetRawText();
            }
            return null;
        }

        private (string catalog, string schema, string table) ParseQualifiedName(string fullName)
        {
            var parts = fullName.Split('.');
            if (parts.Length != 3) throw new ArgumentException($"Expected format: catalog.schema.table, got: {fullName}");
            return (parts[0], parts[1], parts[2]);
        }
    }
}
