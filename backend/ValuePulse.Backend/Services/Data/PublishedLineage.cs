using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.Data;

/// <summary>
/// Lineage of what ValuePulse itself writes (Explorer "Save to source", DecisionIQ "Publish plan", workbooks in WorkIQ):
/// source tables → the producer (a DecisionIQ run, an Explorer query) → the written table or file, with column flows.
/// Kept apart from the platforms' own lineage (Unity Catalog, BigQuery/Snowflake query history) so a platform refresh
/// never removes it; tables are matched by full name, so it shows before the new table is in the catalog and after.
/// </summary>
public sealed class PublishedLineageDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    /// <summary>table | view | file</summary>
    [JsonPropertyName("targetKind")] public string TargetKind { get; set; } = "table";
    /// <summary>The written object's full name as the catalog names it (lower-cased copy in targetKey).</summary>
    [JsonPropertyName("target")] public string Target { get; set; } = "";
    [JsonPropertyName("targetKey")] public string TargetKey { get; set; } = "";
    [JsonPropertyName("targetUrl")] public string? TargetUrl { get; set; }
    [JsonPropertyName("connectionId")] public long? ConnectionId { get; set; }
    /// <summary>decisioniq | explorer | workiq</summary>
    [JsonPropertyName("producerKind")] public string ProducerKind { get; set; } = "";
    [JsonPropertyName("producerId")] public string ProducerId { get; set; } = "";
    [JsonPropertyName("producerName")] public string ProducerName { get; set; } = "";
    [JsonPropertyName("producerUrl")] public string? ProducerUrl { get; set; }
    /// <summary>e.g. "run 7fd4… · HiGHS · ontology v6 · via Spark"</summary>
    [JsonPropertyName("detail")] public string? Detail { get; set; }
    [JsonPropertyName("sources")] public List<string> Sources { get; set; } = new();
    /// <summary>lower-cased sources, for lookups</summary>
    [JsonPropertyName("sourceKeys")] public List<string> SourceKeys { get; set; } = new();
    [JsonPropertyName("columns")] public List<PublishedColumnFlow> Columns { get; set; } = new();
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;
}

public sealed class PublishedColumnFlow
{
    [JsonPropertyName("sourceTable")] public string SourceTable { get; set; } = "";
    [JsonPropertyName("sourceColumn")] public string SourceColumn { get; set; } = "";
    [JsonPropertyName("targetColumn")] public string TargetColumn { get; set; } = "";
    /// <summary>true: computed from the source (by the solver or an expression), not copied</summary>
    [JsonPropertyName("derived")] public bool Derived { get; set; }
}

public sealed class PublishedLineageService
{
    public const string Collection = "PublishedLineage";
    private static bool _ready;
    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly ILogger<PublishedLineageService> _log;

    public PublishedLineageService(ArangoGraphService arango, AppDbContext db, ILogger<PublishedLineageService> log)
    { _arango = arango; _db = db; _log = log; }

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        _ready = true;
    }

    public static string KeyOf(string fullName) => fullName.Replace("`", "").Replace("\"", "").Trim().ToLowerInvariant();

    /// <summary>One record per (target, producer): a newer write by the same producer replaces it.</summary>
    public async Task RecordAsync(PublishedLineageDoc doc)
    {
        try
        {
            await EnsureAsync();
            doc.TargetKey = KeyOf(doc.Target);
            doc.Sources = doc.Sources.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            doc.SourceKeys = doc.Sources.Select(KeyOf).ToList();
            doc.Key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{doc.CompanyId}|{doc.TargetKey}|{doc.ProducerKind}|{doc.ProducerId}")))[..32].ToLowerInvariant();
            await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // lineage is best effort: the write itself already succeeded
            _log.LogWarning(ex, "Could not record lineage for {Target}", LogSafe.Clean(doc.Target));
        }
    }

    /// <summary>Records written into <paramref name="fullName"/> (its upstream) and those reading it (its downstream).</summary>
    public async Task<(List<PublishedLineageDoc> Into, List<PublishedLineageDoc> From)> ForAsync(long companyId, string fullName)
    {
        try
        {
            await EnsureAsync();
            var key = KeyOf(fullName);
            var into = await _arango.QueryAsync<PublishedLineageDoc>(
                "FOR d IN @@c FILTER d.companyId == @co AND d.targetKey == @k SORT d.at DESC RETURN d",
                new Dictionary<string, object> { { "@c", Collection }, { "co", companyId }, { "k", key } });
            var from = await _arango.QueryAsync<PublishedLineageDoc>(
                "FOR d IN @@c FILTER d.companyId == @co AND @k IN d.sourceKeys SORT d.at DESC LIMIT 50 RETURN d",
                new Dictionary<string, object> { { "@c", Collection }, { "co", companyId }, { "k", key } });
            return (into, from);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Published lineage lookup failed for {Table}", LogSafe.Clean(fullName));
            return (new(), new());
        }
    }

    /// <summary>Queues a metadata refresh of the connection so a table ValuePulse just created gets into the catalog.</summary>
    public async Task RefreshCatalogAsync(long connectionId, long companyId)
    {
        try
        {
            var active = await _db.JobExecutions.AnyAsync(j => j.ConnectionId == connectionId
                && (j.Status == ValuePulse.Backend.Models.API.Enum.JobStatus.Queued || j.Status == ValuePulse.Backend.Models.API.Enum.JobStatus.Running));
            if (active) return;
            var connection = await _db.Connections.FirstOrDefaultAsync(c => c.Id == connectionId && c.CompanyId == companyId);
            if (connection == null) return;
            var job = new ValuePulse.Backend.Models.DB.JobExecution
            {
                ConnectionId = connectionId, CompanyId = companyId, JobName = $"Metadata Extraction for Connection {connection.Name}",
                Status = ValuePulse.Backend.Models.API.Enum.JobStatus.Queued, HangfireJobId = "pending",
                JobType = ValuePulse.Backend.Models.DB.JobType.MetadataExtraction, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            _db.JobExecutions.Add(job);
            await _db.SaveChangesAsync();
            var request = new ValuePulse.Backend.API.ControllerModels.MetadataExtractionRequest { ConnectionId = connection.Id, Platform = connection.PlatformName };
            job.HangfireJobId = Hangfire.BackgroundJob.Enqueue<ValuePulse.Backend.API.Service.JobExecutionService>(
                s => s.RunMetadataExtractionJob(job.Id, request, CancellationToken.None));
            job.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Could not queue a catalog refresh for connection {Connection}", connectionId);
        }
    }
}
