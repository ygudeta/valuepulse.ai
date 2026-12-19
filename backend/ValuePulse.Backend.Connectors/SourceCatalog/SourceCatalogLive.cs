using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Google.Cloud.BigQuery.V2;
using Snowflake.Data.Client;
using ValuePulse.Backend.Connectors.Providers;

namespace ValuePulse.Backend.Connectors.SourceCatalog;

/// <summary>Databricks SQL warehouse as a read source (the statements API the metadata refresh already uses).</summary>
public sealed class DatabricksSourceSql : ISourceSql
{
    private readonly DatabricksSqlMetadataExtractor _x;
    public DatabricksSourceSql(DatabricksSqlMetadataExtractor x) { _x = x; }
    public async Task<List<Dictionary<string, string?>>> QueryAsync(string sql, CancellationToken ct) =>
        (await _x.QuerySqlAsync(sql, ct)).Select(r => r.ToDictionary(kv => kv.Key.ToLowerInvariant(), kv => (string?)kv.Value)).ToList();
}

/// <summary>Snowflake as a read source: opens a session per statement, reads the rows and closes it.</summary>
public sealed class SnowflakeSourceSql : ISourceSql
{
    private readonly string _connectionString;
    public SnowflakeSourceSql(string connectionString) { _connectionString = connectionString; }

    public async Task<List<Dictionary<string, string?>>> QueryAsync(string sql, CancellationToken ct)
    {
        var rows = new List<Dictionary<string, string?>>();
        using var conn = new SnowflakeDbConnection(_connectionString);
        await conn.OpenAsync(ct);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var row = new Dictionary<string, string?>();
            for (var i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i).ToLowerInvariant()] = reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i));
            rows.Add(row);
        }
        return rows;
    }
}

/// <summary>BigQuery API reads for the catalog sync (metadata only: tables, dataset access, Dataplex entries).</summary>
public sealed class BigQueryCatalogApi : IBigQueryCatalogApi
{
    private readonly BigQueryClient _client;
    private readonly GoogleCredential _credential;
    private readonly string _project;
    private readonly string? _dataset;
    private readonly string _location;

    public BigQueryCatalogApi(string projectId, string serviceAccountJson, string? dataset, string? location)
    {
        _project = projectId; _dataset = string.IsNullOrWhiteSpace(dataset) ? null : dataset;
        _location = string.IsNullOrWhiteSpace(location) ? "us" : location.ToLowerInvariant();
        _credential = GoogleCredential.FromJson(serviceAccountJson).CreateScoped("https://www.googleapis.com/auth/cloud-platform");
        _client = new BigQueryClientBuilder { ProjectId = projectId, Credential = _credential }.Build();
    }

    private IEnumerable<string> Datasets() =>
        _dataset != null ? new[] { _dataset }
        : _client.ListDatasets(_project).Select(d => d.Reference.DatasetId).Where(d => !d.Equals("information_schema", StringComparison.OrdinalIgnoreCase));

    public Task<List<BigQueryTableInfo>> ListTablesAsync(CancellationToken ct)
    {
        var list = new List<BigQueryTableInfo>();
        foreach (var ds in Datasets())
            foreach (var t in _client.ListTables(_project, ds))
            {
                ct.ThrowIfCancellationRequested();
                var full = _client.GetTable(_project, ds, t.Reference.TableId);
                var cols = new Dictionary<string, string>();
                void Walk(IEnumerable<Google.Apis.Bigquery.v2.Data.TableFieldSchema>? fields, string prefix)
                {
                    foreach (var f in fields ?? Enumerable.Empty<Google.Apis.Bigquery.v2.Data.TableFieldSchema>())
                    {
                        var name = prefix + f.Name;
                        if (!string.IsNullOrWhiteSpace(f.Description)) cols[name] = f.Description;
                        Walk(f.Fields, name + ".");
                    }
                }
                Walk(full.Schema?.Fields, "");
                list.Add(new BigQueryTableInfo(ds, t.Reference.TableId, full.Resource?.Description,
                    (IReadOnlyDictionary<string, string>)(full.Resource?.Labels ?? new Dictionary<string, string>()), cols));
            }
        return Task.FromResult(list);
    }

    public Task<List<BigQueryGrant>> ListDatasetAccessAsync(CancellationToken ct)
    {
        var list = new List<BigQueryGrant>();
        foreach (var ds in Datasets())
            foreach (var a in _client.GetDataset(_project, ds).Resource.Access ?? new List<Google.Apis.Bigquery.v2.Data.Dataset.AccessData>())
            {
                var who = a.UserByEmail ?? a.GroupByEmail ?? a.Domain ?? a.SpecialGroup ?? a.IamMember;
                if (who != null && a.Role != null) list.Add(new BigQueryGrant(ds, who, a.Role));
            }
        return Task.FromResult(list);
    }

    public async Task<List<BigQueryAspect>> ListAspectsAsync(IReadOnlyList<BigQueryTableInfo> tables, CancellationToken ct)
    {
        var result = new List<BigQueryAspect>();
        if (tables.Count == 0) return result;
        var token = await _credential.UnderlyingCredential.GetAccessTokenForRequestAsync(cancellationToken: ct);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var first = true;
        int denied = 0, failed = 0;
        foreach (var t in tables)
        {
            var entry = $"projects/{_project}/locations/{_location}/entryGroups/@bigquery/entries/bigquery.googleapis.com/projects/{_project}/datasets/{t.Dataset}/tables/{t.Table}";
            var url = $"https://dataplex.googleapis.com/v1/projects/{_project}/locations/{_location}:lookupEntry?view=ALL&entry={Uri.EscapeDataString(entry)}";
            using var resp = await http.GetAsync(url, ct);
            if (first && (resp.StatusCode == HttpStatusCode.Forbidden || resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.BadRequest))
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                if (body.Contains("SERVICE_DISABLED", StringComparison.OrdinalIgnoreCase) || body.Contains("has not been used", StringComparison.OrdinalIgnoreCase))
                    throw new DataplexNotEnabledException("Dataplex API is disabled");
                if (resp.StatusCode == HttpStatusCode.Forbidden) throw new HttpRequestException("403 permission denied on Dataplex");
            }
            first = false;
            if (resp.StatusCode == HttpStatusCode.NotFound) continue; // an entry Dataplex has not harvested yet: nothing to read for that table
            if (resp.StatusCode == HttpStatusCode.Forbidden) { denied++; continue; }
            if (!resp.IsSuccessStatusCode) { failed++; continue; }
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("aspects", out var aspects) || aspects.ValueKind != JsonValueKind.Object) continue;
            foreach (var a in aspects.EnumerateObject())
            {
                var type = a.Value.TryGetProperty("aspectType", out var at) ? at.GetString() ?? a.Name : a.Name;
                var name = type.Split('/').Last();
                if (name == "schema") continue; // the column list is already read
                var column = a.Name.Contains('@') ? a.Name.Split('@')[1].Replace("Schema.", "") : null;
                var data = a.Value.TryGetProperty("data", out var d) ? d.GetRawText() : null;
                result.Add(new BigQueryAspect(t.Dataset, t.Table, column, name, data));
            }
        }
        if (denied > 0 || failed > 0) throw new DataplexPartialException(result, denied, failed);
        return result;
    }
}
