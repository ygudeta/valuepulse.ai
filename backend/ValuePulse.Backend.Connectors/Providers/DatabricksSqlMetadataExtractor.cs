using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Mysqlx.Resultset;
using Polly;
using Polly.Retry;
using ValuePulse.Backend.Connectors.Helpers;

namespace ValuePulse.Backend.Connectors.Providers
{
    public class DatabricksSqlMetadataExtractor
    {
        private readonly HttpClient _http;
        private readonly string _baseUri;
        private readonly string _warehouseId;
        private readonly AsyncRetryPolicy<HttpResponseMessage> _httpRetryPolicy;
        private readonly Action<Exception, string> _logError;

        public DatabricksSqlMetadataExtractor(string baseUri, string patToken, string warehouseId, Action<Exception, string> logger = null)
        {
            _baseUri = EnsureHttpsUri(baseUri).TrimEnd('/');
            _warehouseId = warehouseId;

            _logError = logger ?? ((ex, msg) => {
                Console.Error.WriteLine($"[ERROR] {msg} | Reason: {ex.Message}");
            });

            _http = new HttpClient();
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", patToken);
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            _httpRetryPolicy = Policy
                .Handle<HttpRequestException>()
                .OrResult<HttpResponseMessage>(r =>
                    r.StatusCode >= HttpStatusCode.InternalServerError ||
                    r.StatusCode == HttpStatusCode.TooManyRequests)
                .WaitAndRetryAsync(3, retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)));
        }

        private static string EnsureHttpsUri(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri))
                throw new ArgumentException("Base URI cannot be null or empty.", nameof(uri));

            if (!uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                uri = "https://" + uri;
            }
            else if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                uri = "https://" + uri.Substring("http://".Length);
            }

            return uri;
        }

        #region --- Unity Catalog API-Based Metadata Extraction ---

        public async Task<List<DatabricksCatalog>> GetUnityCatalogsAsync(CancellationToken cancellationToken = default)
        {
            var response = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync($"{_baseUri}/api/2.1/unity-catalog/catalogs", cancellationToken));
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var catalogs = new List<DatabricksCatalog>();
            if (doc.RootElement.TryGetProperty("catalogs", out var arr))
            {
                foreach (var cat in arr.EnumerateArray())
                    if (cat.TryGetProperty("name", out var name))
                        catalogs.Add(new DatabricksCatalog { Name = name.GetString() });
            }
            return catalogs;
        }

        public async Task<List<DatabricksSchema>> GetUnitySchemasAsync(string catalogName, CancellationToken cancellationToken = default)
        {
            var response = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync($"{_baseUri}/api/2.1/unity-catalog/schemas?catalog_name={catalogName}", cancellationToken));
            response.EnsureSuccessStatusCode();
            var content = await response.Content.ReadAsStringAsync();
            using var jsonDoc = JsonDocument.Parse(content);
            var schemas = new List<DatabricksSchema>();
            if (jsonDoc.RootElement.TryGetProperty("schemas", out var arr))
            {
                foreach (var schema in arr.EnumerateArray())
                    schemas.Add(new DatabricksSchema { Name = schema.GetProperty("name").GetString() });
            }
            return schemas;
        }

        public async Task<List<DatabricksTable>> GetUnityTablesAsync(string catalog, string schema, CancellationToken cancellationToken = default)
        {
            var allTables = new List<DatabricksTable>();
            string nextPageToken = null;

            do
            {
                var requestUri = $"{_baseUri}/api/2.1/unity-catalog/tables?catalog_name={catalog}&schema_name={schema}";
                if (!string.IsNullOrEmpty(nextPageToken))
                {
                    requestUri += $"&page_token={nextPageToken}";
                }

                var response = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync(requestUri, cancellationToken));
                response.EnsureSuccessStatusCode();
                var content = await response.Content.ReadAsStringAsync();

                using (var jsonDoc = JsonDocument.Parse(content))
                {
                    var root = jsonDoc.RootElement;
                    if (root.TryGetProperty("tables", out var tablesArray))
                    {
                        foreach (var tableElement in tablesArray.EnumerateArray())
                        {
                            var table = new DatabricksTable
                            {
                                Name = tableElement.TryGetProperty("name", out var name) ? name.GetString() : null,
                                Schema = tableElement.TryGetProperty("schema_name", out var s) ? s.GetString() : schema,
                                Catalog = tableElement.TryGetProperty("catalog_name", out var c) ? c.GetString() : catalog,
                                TableType = tableElement.TryGetProperty("table_type", out var type) ? type.GetString() : "UNKNOWN"
                            };

                            if (!string.IsNullOrEmpty(table.Name))
                            {
                                allTables.Add(table);
                            }
                        }
                    }

                    nextPageToken = root.TryGetProperty("next_page_token", out var tokenElement) ? tokenElement.GetString() : null;
                }
            } while (!string.IsNullOrEmpty(nextPageToken) && !cancellationToken.IsCancellationRequested);

            return allTables;
        }

        public async Task<List<DatabricksColumn>> GetUnityColumnsAsync(DatabricksTable table, CancellationToken cancellationToken = default)
        {
            var response = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync($"{_baseUri}/api/2.1/unity-catalog/tables/{table.Catalog}.{table.Schema}.{table.Name}", cancellationToken));
            response.EnsureSuccessStatusCode();
            var content = await response.Content.ReadAsStringAsync();
            using var jsonDoc = JsonDocument.Parse(content);
            var columns = new List<DatabricksColumn>();
            if (jsonDoc.RootElement.TryGetProperty("columns", out var arr))
            {
                foreach (var col in arr.EnumerateArray())
                {
                    columns.Add(new DatabricksColumn
                    {
                        Name = col.GetProperty("name").GetString(),
                        Type = col.GetProperty("type_name").GetString(),
                        Nullable = col.GetProperty("nullable").GetBoolean()
                    });
                }
            }
            return columns;
        }

        public async Task PopulateTableDetailAsync(DatabricksTable table, CancellationToken cancellationToken = default)
        {
            // Only try to fetch row counts for standard Managed/External tables
            if (table.TableType != "MANAGED" && table.TableType != "EXTERNAL" && table.TableType != "MANAGED_TABLE" && table.TableType != "EXTERNAL_TABLE")
            {
                return;
            }

            try
            {
                var response = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync($"{_baseUri}/api/2.1/unity-catalog/tables/{table.Catalog}.{table.Schema}.{table.Name}", cancellationToken));
                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync();
                    using var jsonDoc = JsonDocument.Parse(content);
                    var root = jsonDoc.RootElement;
                    if (root.TryGetProperty("created_at", out var createdAtRaw) && createdAtRaw.TryGetInt64(out var unixMillis))
                        table.LastModified = DateTimeOffset.FromUnixTimeMilliseconds(unixMillis).UtcDateTime;

                    if (root.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
                    {
                        if (properties.TryGetProperty("spark.sql.statistics.numRows", out var rowCountProp) && long.TryParse(rowCountProp.GetString(), out var rc)) table.RowCount = rc;
                        if (properties.TryGetProperty("spark.sql.statistics.totalSize", out var sizeProp) && long.TryParse(sizeProp.GetString(), out var sz)) table.SizeInBytes = sz;
                    }
                }
            }
            catch (Exception ex)
            {
                _logError(ex, $"API call for table details failed for '{table.FullName}'. Will use SQL fallback.");
            }

            if (table.RowCount == null || table.SizeInBytes == null)
            {
                // Fallback for standard tables only
                try
                {
                    var rows = await RunQueryAsync($"DESCRIBE TABLE EXTENDED {table.FullName}", cancellationToken);
                    string stats = rows.FirstOrDefault(row => row.GetValueOrDefault("col_name") == "Statistics")?.GetValueOrDefault("data_type");
                    if (!string.IsNullOrWhiteSpace(stats))
                    {
                        var match = Regex.Match(stats, @"(\d+)\s+bytes,\s+(\d+)\s+rows");
                        if (match.Success)
                        {
                            if (long.TryParse(match.Groups[1].Value, out var size)) table.SizeInBytes = size;
                            if (long.TryParse(match.Groups[2].Value, out var rowCount)) table.RowCount = rowCount;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logError(ex, $"SQL fallback for table details failed for '{table.FullName}'");
                }
            }
        }

        public async Task PopulateStreamingTableDetailAsync(DatabricksTable table, CancellationToken cancellationToken = default)
        {
            try
            {
                var response = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync($"{_baseUri}/api/2.1/unity-catalog/tables/{table.Catalog}.{table.Schema}.{table.Name}", cancellationToken));
                response.EnsureSuccessStatusCode();
                var content = await response.Content.ReadAsStringAsync();

                using var jsonDoc = JsonDocument.Parse(content);
                var root = jsonDoc.RootElement;

                if (root.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
                {
                    var details = new DatabricksStreamingTableDetails();

                    // Manually parse properties for keys containing dots
                    // We iterate enumerator because Deserializing Dictionary<string,string> with dots in keys can be tricky with some serializers, 
                    // but manual iteration is safest.
                    foreach (var prop in properties.EnumerateObject())
                    {
                        if (prop.Name == "pipelines.dt.id") details.PipelineId = prop.Value.GetString();
                        if (prop.Name == "pipelines.dt.state") details.PipelineState = prop.Value.GetString();
                        if (prop.Name == "spark.databricks.delta.lastCommitTimestamp" && DateTime.TryParse(prop.Value.GetString(), out var ts))
                        {
                            details.LastCommitTimestamp = ts.ToUniversalTime();
                            table.LastModified = ts.ToUniversalTime();
                        }
                        if (prop.Name == "spark.databricks.delta.lastCommitVersion" && long.TryParse(prop.Value.GetString(), out var v))
                            details.LastCommitVersion = v;
                    }
                    table.StreamingDetails = details;
                }
            }
            catch (Exception ex)
            {
                _logError(ex, $"Failed to fetch streaming details for '{table.FullName}'");
            }
        }

        #endregion

        #region --- Common Operations ---

        public async Task<List<DatabricksConstraint>> GetConstraintsAsync(string catalog, string schema, string table, CancellationToken cancellationToken = default)
        {
            // Views and Streaming tables often don't support Information Schema queries the same way, 
            // or might fail if the table isn't fully materialized/accessible.
            // Wrap in try/catch to be safe.
            try
            {
                var sql = $@"
                    SELECT tc.constraint_name, tc.constraint_type, kcu.column_name, rc.unique_constraint_schema AS referenced_schema,
                           rc.unique_constraint_name AS referenced_table, kcu_ref.column_name AS referenced_column_name, rc.update_rule, rc.delete_rule
                    FROM {catalog}.information_schema.table_constraints tc
                    JOIN {catalog}.information_schema.key_column_usage kcu ON tc.constraint_catalog = kcu.constraint_catalog AND tc.constraint_schema = kcu.constraint_schema AND tc.constraint_name = kcu.constraint_name
                    LEFT JOIN {catalog}.information_schema.referential_constraints rc ON tc.constraint_catalog = rc.constraint_catalog AND tc.constraint_schema = rc.constraint_schema AND tc.constraint_name = rc.constraint_name
                    LEFT JOIN {catalog}.information_schema.key_column_usage kcu_ref ON rc.unique_constraint_catalog = kcu_ref.constraint_catalog AND rc.unique_constraint_schema = kcu_ref.constraint_schema AND rc.unique_constraint_name = kcu_ref.constraint_name AND kcu.position_in_unique_constraint = kcu_ref.ordinal_position
                    WHERE tc.table_catalog = '{catalog}' AND tc.table_schema = '{schema}' AND tc.table_name = '{table}'
                    ORDER BY tc.constraint_name, kcu.ordinal_position";

                var rows = await RunQueryAsync(sql, cancellationToken);
                var constraintsDict = new Dictionary<string, DatabricksConstraint>();

                foreach (var row in rows)
                {
                    var rowIgnoreCase = new Dictionary<string, string>(row, StringComparer.OrdinalIgnoreCase);
                    string constraintName = rowIgnoreCase.GetValueOrDefault("constraint_name");
                    if (string.IsNullOrEmpty(constraintName)) continue;

                    if (!constraintsDict.TryGetValue(constraintName, out var constraint))
                    {
                        constraint = new DatabricksConstraint { Name = constraintName, Type = rowIgnoreCase.GetValueOrDefault("constraint_type"), Schema = schema, Table = table };
                        if (constraint.Type == "FOREIGN KEY")
                        {
                            constraint.ForeignKeyDetails = new DatabricksForeignKeyDetails
                            {
                                UniqueConstraintSchema = rowIgnoreCase.GetValueOrDefault("referenced_schema"),
                                UniqueConstraintName = rowIgnoreCase.GetValueOrDefault("referenced_table"),
                                UpdateRule = rowIgnoreCase.GetValueOrDefault("update_rule"),
                                DeleteRule = rowIgnoreCase.GetValueOrDefault("delete_rule"),
                            };
                        }
                        constraintsDict[constraintName] = constraint;
                    }

                    string columnName = rowIgnoreCase.GetValueOrDefault("column_name");
                    if (!string.IsNullOrEmpty(columnName)) constraint.Columns.Add(columnName);

                    if (constraint.ForeignKeyDetails != null)
                    {
                        string referencedColumnName = rowIgnoreCase.GetValueOrDefault("referenced_column_name");
                        if (!string.IsNullOrEmpty(referencedColumnName)) constraint.ForeignKeyDetails.ReferencedColumns.Add(referencedColumnName);
                    }
                }
                return constraintsDict.Values.ToList();
            }
            catch
            {
                // If constraints fetch fails (common for some views/streams), return empty
                return new List<DatabricksConstraint>();
            }
        }

        /// <summary>
        /// Column-to-column lineage touching one schema, read in bulk from the Unity Catalog system table
        /// <c>system.access.column_lineage</c> (one row per read/write event). Rows without a target are plain reads
        /// and are skipped; each source→target column pair is returned once with when it was last seen.
        /// Throws when the system table is not enabled or readable; callers fall back to the REST column-lineage API.
        /// </summary>
        public async Task<List<DatabricksColumnFlow>> GetColumnLineageAsync(string catalog, string schema, int days = 365, CancellationToken cancellationToken = default)
        {
            static string Q(string v) => (v ?? "").Replace("\\", "\\\\").Replace("'", "\\'");
            var sql = $@"SELECT source_table_catalog, source_table_schema, source_table_name, source_column_name,
       target_table_catalog, target_table_schema, target_table_name, target_column_name,
       max(entity_type) AS entity_type, CAST(max(event_time) AS STRING) AS last_seen
FROM system.access.column_lineage
WHERE source_table_full_name IS NOT NULL AND target_table_full_name IS NOT NULL
  AND source_column_name IS NOT NULL AND target_column_name IS NOT NULL
  AND ((source_table_catalog = '{Q(catalog)}' AND source_table_schema = '{Q(schema)}')
    OR (target_table_catalog = '{Q(catalog)}' AND target_table_schema = '{Q(schema)}'))
  AND event_time >= current_timestamp() - INTERVAL {Math.Max(1, days)} DAYS
GROUP BY 1, 2, 3, 4, 5, 6, 7, 8";
            var rows = await RunQueryAsync(sql, cancellationToken);
            string V(Dictionary<string, string> r, string k) => r.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v : null;
            return rows.Select(r => new DatabricksColumnFlow
            {
                SourceCatalog = V(r, "source_table_catalog"), SourceSchema = V(r, "source_table_schema"), SourceTable = V(r, "source_table_name"), SourceColumn = V(r, "source_column_name"),
                TargetCatalog = V(r, "target_table_catalog"), TargetSchema = V(r, "target_table_schema"), TargetTable = V(r, "target_table_name"), TargetColumn = V(r, "target_column_name"),
                EntityType = V(r, "entity_type"), LastSeen = V(r, "last_seen"),
            }).Where(f => f.SourceTable != null && f.TargetTable != null).ToList();
        }

        /// <summary>Runs one read-only statement (the catalog-details sync passes it through its read-only guard first).</summary>
        public Task<List<Dictionary<string, string>>> QuerySqlAsync(string sql, CancellationToken cancellationToken = default) => RunQueryAsync(sql, cancellationToken);

        private async Task<List<Dictionary<string, string>>> RunQueryAsync(string sql, CancellationToken cancellationToken = default)
        {
            var statementBody = new { statement = sql, warehouse_id = _warehouseId };
            var content = new StringContent(JsonSerializer.Serialize(statementBody), Encoding.UTF8, "application/json");

            HttpResponseMessage postResponse = await _httpRetryPolicy.ExecuteAsync(() => _http.PostAsync($"{_baseUri}/api/2.0/sql/statements", content, cancellationToken));
            postResponse.EnsureSuccessStatusCode();

            var postResult = await postResponse.Content.ReadAsStringAsync();
            using var postDoc = JsonDocument.Parse(postResult);
            var statementId = postDoc.RootElement.GetProperty("statement_id").GetString();

            JsonElement finalDoc;
            var pollingDelay = TimeSpan.FromMilliseconds(500);
            var maxPollingDelay = TimeSpan.FromSeconds(10);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                HttpResponseMessage getResponse = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync($"{_baseUri}/api/2.0/sql/statements/{statementId}", cancellationToken));
                getResponse.EnsureSuccessStatusCode();
                var getResult = await getResponse.Content.ReadAsStringAsync();
                using var getDoc = JsonDocument.Parse(getResult);
                var root = getDoc.RootElement;
                var state = root.GetProperty("status").GetProperty("state").GetString();

                switch (state)
                {
                    case "SUCCEEDED":
                        finalDoc = root.Clone();
                        goto EndPolling;
                    case "FAILED":
                    case "CANCELED":
                    case "CLOSED":
                        var reason = root.GetProperty("status").TryGetProperty("error", out var err)
                            ? err.GetProperty("message").GetString()
                            : "Unknown Error";
                        throw new InvalidOperationException($"Query {statementId} failed with state '{state}'. Reason: {reason}");
                    case "PENDING":
                    case "RUNNING":
                        await Task.Delay(pollingDelay, cancellationToken);
                        pollingDelay = TimeSpan.FromMilliseconds(Math.Min(pollingDelay.TotalMilliseconds * 1.5, maxPollingDelay.TotalMilliseconds));
                        break;
                    default:
                        throw new NotSupportedException($"Query {statementId} returned an unknown state: {state}");
                }
            }

        EndPolling:
            // Statement Execution API: column names live in manifest.schema.columns; rows in result.data_array, in chunks
            JsonElement columnsElement = default;
            bool hasColumns = (finalDoc.TryGetProperty("manifest", out var manifest) && manifest.TryGetProperty("schema", out var mSchema) && mSchema.TryGetProperty("columns", out columnsElement))
                              || (finalDoc.TryGetProperty("result", out var legacy) && legacy.TryGetProperty("schema", out columnsElement));
            if (!hasColumns) return new List<Dictionary<string, string>>();
            var columnNames = columnsElement.EnumerateArray().Select(col => col.GetProperty("name").GetString()).ToList();

            var rows = new List<Dictionary<string, string>>();
            void AddRows(JsonElement resultNode)
            {
                if (!resultNode.TryGetProperty("data_array", out var dataArray) || dataArray.ValueKind != JsonValueKind.Array) return;
                foreach (var row in dataArray.EnumerateArray())
                {
                    var rowItems = row.EnumerateArray().ToList();
                    var rowDict = new Dictionary<string, string>();
                    for (int i = 0; i < columnNames.Count && i < rowItems.Count; i++)
                        rowDict[columnNames[i]] = rowItems[i].ValueKind == JsonValueKind.Null ? null : rowItems[i].ToString();
                    rows.Add(rowDict);
                }
            }

            if (!finalDoc.TryGetProperty("result", out var firstChunk)) return rows;
            AddRows(firstChunk);
            string nextLink = firstChunk.TryGetProperty("next_chunk_internal_link", out var link) ? link.GetString() : null;
            for (int guard = 0; !string.IsNullOrEmpty(nextLink) && guard < 200; guard++)
            {
                var chunkResponse = await _httpRetryPolicy.ExecuteAsync(() => _http.GetAsync($"{_baseUri}{nextLink}", cancellationToken));
                chunkResponse.EnsureSuccessStatusCode();
                using var chunkDoc = JsonDocument.Parse(await chunkResponse.Content.ReadAsStringAsync());
                AddRows(chunkDoc.RootElement);
                nextLink = chunkDoc.RootElement.TryGetProperty("next_chunk_internal_link", out var l2) ? l2.GetString() : null;
            }
            return rows;
        }
        #endregion
    }

    #region Data Transfer Objects

    /// <summary>One source column feeding one target column (from system.access.column_lineage).</summary>
    public class DatabricksColumnFlow
    {
        public string SourceCatalog { get; set; }
        public string SourceSchema { get; set; }
        public string SourceTable { get; set; }
        public string SourceColumn { get; set; }
        public string TargetCatalog { get; set; }
        public string TargetSchema { get; set; }
        public string TargetTable { get; set; }
        public string TargetColumn { get; set; }
        public string EntityType { get; set; }
        public string LastSeen { get; set; }
    }

    public class DatabricksCatalog
    {
        public string Name { get; set; }
        public List<DatabricksSchema> Schemas { get; set; } = new();
    }

    public class DatabricksSchema
    {
        public string Name { get; set; }
        public List<DatabricksTable> Tables { get; set; } = new();
    }

    public class DatabricksTable
    {
        public string Name { get; set; }
        public string FullName => $"`{Catalog}`.`{Schema}`.`{Name}`";
        public string Catalog { get; set; }
        public string Schema { get; set; }

        // Extended Properties
        public string TableType { get; set; } // MANAGED, EXTERNAL, VIEW, STREAMING_TABLE
        public DatabricksStreamingTableDetails StreamingDetails { get; set; }

        public long? RowCount { get; set; }
        public long? SizeInBytes { get; set; }
        public DateTime? LastModified { get; set; }
        public string Location { get; set; }
        public List<DatabricksColumn> Columns { get; set; } = new();
        public List<string> Constraints { get; set; } = new();
    }

    public class DatabricksStreamingTableDetails
    {
        public string PipelineId { get; set; }
        public string PipelineState { get; set; }
        public DateTime? LastCommitTimestamp { get; set; }
        public long? LastCommitVersion { get; set; }
    }

    public class DatabricksColumn : IColumnMetadata
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public bool Nullable { get; set; }

        string IColumnMetadata.DataType => Type;
        bool IColumnMetadata.IsNullable => Nullable;
    }

    public class DatabricksConstraint
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Schema { get; set; }
        public string Table { get; set; }
        public List<string> Columns { get; set; } = new();
        public DatabricksForeignKeyDetails ForeignKeyDetails { get; set; }
    }

    public class DatabricksForeignKeyDetails
    {
        public string UniqueConstraintSchema { get; set; }
        public string UniqueConstraintName { get; set; }
        public List<string> ReferencedColumns { get; set; } = new();
        public string MatchOption { get; set; }
        public string UpdateRule { get; set; }
        public string DeleteRule { get; set; }
    }

    #endregion
}