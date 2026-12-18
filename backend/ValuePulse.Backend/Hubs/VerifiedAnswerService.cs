using System.Text.Json.Serialization;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>A question the data team approved once: PulseIQ runs this SQL fresh for anyone who asks it.</summary>
public sealed class VerifiedAnswerDoc
{
    [JsonPropertyName("_key")] public string? Key { get; set; }
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("productId")] public long ProductId { get; set; }
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("phrasings")] public List<string> Phrasings { get; set; } = new();
    [JsonPropertyName("sql")] public string Sql { get; set; } = "";
    [JsonPropertyName("fingerprint")] public string? Fingerprint { get; set; }
    /// <summary>Tables the SQL reads (lower case), used to notice product changes.</summary>
    [JsonPropertyName("tables")] public List<string> Tables { get; set; } = new();
    [JsonPropertyName("approverId")] public long ApproverId { get; set; }
    [JsonPropertyName("approverName")] public string ApproverName { get; set; } = "";
    [JsonPropertyName("approvedAt")] public DateTime ApprovedAt { get; set; } = DateTime.UtcNow;
    /// <summary>verified | needs_review</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "verified";
    [JsonPropertyName("statusNote")] public string? StatusNote { get; set; }
    [JsonPropertyName("lastCheckedAt")] public DateTime? LastCheckedAt { get; set; }
    [JsonPropertyName("useCount")] public long UseCount { get; set; }
    /// <summary>answer | feedback | benchmark</summary>
    [JsonPropertyName("source")] public string? Source { get; set; }
}

public sealed class VerifiedRun
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    /// <summary>The caller is not allowed to read this data: not a fault of the verified answer.</summary>
    public bool AccessDenied { get; set; }
    public List<string> Columns { get; set; } = new();
    public List<List<object?>> Rows { get; set; } = new();
    public long RowCount { get; set; }
}

/// <summary>Verified answers: storage (document collection, no SQL migration), safe runs and matching.</summary>
public sealed class VerifiedAnswerService
{
    public const string Collection = "PulseIqVerified";
    private const int PreviewRows = 20;

    private readonly ArangoGraphService _graph;
    private readonly SqlExecutionTool _exec;
    private readonly SqlGlotClient _glot;
    private readonly ISessionManager _sessions;
    private readonly ILogger<VerifiedAnswerService> _logger;

    public VerifiedAnswerService(ArangoGraphService graph, SqlExecutionTool exec, SqlGlotClient glot, ISessionManager sessions, ILogger<VerifiedAnswerService> logger)
    {
        _graph = graph; _exec = exec; _glot = glot; _sessions = sessions; _logger = logger;
    }

    public async Task<List<VerifiedAnswerDoc>> ListAsync(long companyId, long productId)
    {
        await _graph.EnsureDocumentCollectionAsync(Collection);
        return await _graph.QueryAsync<VerifiedAnswerDoc>(
            "FOR v IN @@c FILTER v.companyId == @company AND v.productId == @product SORT v.approvedAt DESC RETURN v",
            new Dictionary<string, object> { { "@c", Collection }, { "company", companyId }, { "product", productId } });
    }

    public async Task<VerifiedAnswerDoc?> GetAsync(long companyId, long productId, string key) =>
        (await ListAsync(companyId, productId)).FirstOrDefault(v => v.Key == key);

    public async Task<VerifiedAnswerDoc> SaveAsync(VerifiedAnswerDoc doc, IEnumerable<string>? tables)
    {
        await _graph.EnsureDocumentCollectionAsync(Collection);
        doc.Key ??= Guid.NewGuid().ToString("N");
        doc.Question = Trim(doc.Question, 1000);
        doc.Sql = Trim(doc.Sql, 20000);
        doc.Phrasings = doc.Phrasings.Select(p => Trim(p.Trim(), 1000)).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
        doc.Fingerprint = VerifiedAnswerMatcher.Fingerprint(doc.Question);
        if (tables != null) doc.Tables = tables.Select(t => t.ToLowerInvariant()).Distinct().ToList();
        await _graph.UpsertVertexAsync(Collection, doc.Key, doc);
        return doc;
    }

    public Task DeleteAsync(string key) => _graph.DeleteDocumentAsync(Collection, key);

    public Task SetStatusAsync(string key, string status, string? note) =>
        _graph.UpsertVertexAsync(Collection, key, new Dictionary<string, object?> { { "status", status }, { "statusNote", note }, { "lastCheckedAt", DateTime.UtcNow } });

    /// <summary>Counts one served verified answer.</summary>
    public async Task CountUseAsync(VerifiedAnswerDoc doc) =>
        await _graph.UpsertVertexAsync(Collection, doc.Key!, new Dictionary<string, object> { { "useCount", doc.UseCount + 1 } });

    /// <summary>Verified entries of a product that match (or nearly match) the question. Only entries that are not in Needs review count.</summary>
    public async Task<(VerifiedAnswerDoc? Hit, VerifiedAnswerDoc? Near)> FindAsync(long companyId, long productId, string question)
    {
        var all = (await ListAsync(companyId, productId)).Where(v => v.Status == "verified").ToList();
        if (all.Count == 0) return (null, null);
        var m = VerifiedAnswerMatcher.Match(question, all.Select(v => (IReadOnlyList<string>)v.Phrasings.Prepend(v.Question).ToList()).ToList());
        return m.Kind switch { VerifiedMatchKind.Verified => (all[m.Index], null), VerifiedMatchKind.Near => (null, all[m.Index]), _ => (null, null) };
    }

    /// <summary>
    /// Runs the SQL as the person in <paramref name="context"/> (their own access), only when it is a read-only query, with
    /// no automatic repair: what runs is exactly what was approved.
    /// </summary>
    public async Task<VerifiedRun> RunAsync(string sql, OrchestrationContext context)
    {
        if (string.IsNullOrWhiteSpace(sql)) return new VerifiedRun { Error = "Write the SQL first." };
        var platform = context.Connection?.PlatformName ?? "";
        var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(platform.ToLowerInvariant()) ?? "postgres";
        try
        {
            if (!await _glot.QuerySafeAsync(sql, dialect)) return new VerifiedRun { Error = "Only read-only SELECT queries can be verified." };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Read-only check unavailable for a verified answer");
            return new VerifiedRun { Error = "The query couldn't be checked, so it wasn't run." };
        }
        try
        {
            var rich = await _exec.ExecuteAsync(new Dictionary<string, object> { { "sql", sql } }, context) as RichAgentResult;
            var qm = (rich?.MainOutput as SqlGenerationResult)?.QueryResult;
            if (qm == null || !qm.Success)
            {
                var err = qm?.ErrorMessage ?? "The query failed.";
                return new VerifiedRun { Error = err.Length > 400 ? err[..400] : err, AccessDenied = LooksLikeAccess(err) };
            }
            var rows = qm.Output?.Rows?.Data ?? new();
            return new VerifiedRun
            {
                Ok = true,
                Columns = qm.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new(),
                Rows = rows.Take(PreviewRows).Select(r => r.Cast<object?>().ToList()).ToList(),
                RowCount = rows.Count,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "A verified answer's SQL threw");
            return new VerifiedRun { Error = "The query could not be run.", AccessDenied = LooksLikeAccess(ex.Message) };
        }
    }

    private static bool LooksLikeAccess(string error) =>
        System.Text.RegularExpressions.Regex.IsMatch(error, @"permission denied|access denied|not authori[sz]ed|insufficient privilege|forbidden|unauthori[sz]ed", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A context for the signed-in person on a product, to run SQL with their own access (used by Preview and Re-check).</summary>
    public async Task<OrchestrationContext> ContextAsync(long companyId, long productId, long userId)
    {
        var request = new UserMessageRequest { SessionId = "verified-" + Guid.NewGuid().ToString("N")[..10], ProductId = productId, UserId = userId, TenantId = companyId };
        var context = await _sessions.GetActiveContextForRequestAsync(request, request.SessionId);
        context.SkipPersist = true;
        return context;
    }

    /// <summary>The tables a SQL statement reads (lower case, last name part), or empty when it cannot be parsed.</summary>
    public async Task<List<string>> TablesAsync(string sql, string? platform)
    {
        try
        {
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString((platform ?? "").ToLowerInvariant()) ?? "postgres";
            var meta = await _glot.ExtractMetadataAsync(new SQLRequest { Sql = sql, Dialect = dialect });
            return meta?.Tables?.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Split('.').Last().Trim('`', '"', '[', ']').ToLowerInvariant()).Distinct().ToList() ?? new();
        }
        catch { return new(); }
    }

    /// <summary>
    /// Product tables changed or removed: any verified answer reading a table that is no longer there goes to Needs review.
    /// Returns the entries flagged.
    /// </summary>
    public async Task<List<VerifiedAnswerDoc>> FlagMissingTablesAsync(long companyId, long productId, IReadOnlyCollection<string> currentTables)
    {
        var current = currentTables.Select(t => t.ToLowerInvariant()).ToHashSet();
        var flagged = new List<VerifiedAnswerDoc>();
        foreach (var v in (await ListAsync(companyId, productId)).Where(v => v.Status == "verified"))
        {
            var gone = v.Tables.Where(t => !current.Contains(t)).ToList();
            if (gone.Count == 0) continue;
            await SetStatusAsync(v.Key!, "needs_review", "A table it reads changed or was removed: " + string.Join(", ", gone));
            flagged.Add(v);
        }
        return flagged;
    }

    private static string Trim(string? s, int max) => string.IsNullOrEmpty(s) ? s ?? "" : s.Length <= max ? s : s[..max];
}
