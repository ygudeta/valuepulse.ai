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
public class VerifiedAnswerService
{
    public const string Collection = "PulseIqVerified";
    private const int PreviewRows = 20;

    private readonly ArangoGraphService _graph;
    private readonly SqlExecutionTool _exec;
    private readonly SqlGlotClient _glot;
    private readonly ISessionManager _sessions;
    private readonly ValuePulse.Backend.API.Services.Collab.CollabMailService _mail;
    private readonly ILogger<VerifiedAnswerService> _logger;

    public VerifiedAnswerService(ArangoGraphService graph, SqlExecutionTool exec, SqlGlotClient glot, ISessionManager sessions, ValuePulse.Backend.API.Services.Collab.CollabMailService mail, ILogger<VerifiedAnswerService> logger)
    {
        _graph = graph; _exec = exec; _glot = glot; _sessions = sessions; _mail = mail; _logger = logger;
    }

    public virtual async Task<List<VerifiedAnswerDoc>> ListAsync(long companyId, long productId)
    {
        await _graph.EnsureDocumentCollectionAsync(Collection);
        return await _graph.QueryAsync<VerifiedAnswerDoc>(
            "FOR v IN @@c FILTER v.companyId == @company AND v.productId == @product SORT v.approvedAt DESC RETURN v",
            new Dictionary<string, object> { { "@c", Collection }, { "company", companyId }, { "product", productId } });
    }

    public virtual async Task<VerifiedAnswerDoc?> GetAsync(long companyId, long productId, string key) =>
        (await ListAsync(companyId, productId)).FirstOrDefault(v => v.Key == key);

    public virtual async Task<VerifiedAnswerDoc> SaveAsync(VerifiedAnswerDoc doc, IEnumerable<string>? tables)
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

    public virtual Task DeleteAsync(string key) => _graph.DeleteDocumentAsync(Collection, key);

    public virtual Task SetStatusAsync(string key, string status, string? note) =>
        _graph.UpsertVertexAsync(Collection, key, new Dictionary<string, object?> { { "status", status }, { "statusNote", note }, { "lastCheckedAt", DateTime.UtcNow } });

    /// <summary>
    /// Adds one to the stored use count in a single server-side update. The count is read and written inside the same query under
    /// an exclusive collection lock, so concurrent asks each add exactly one (never a stale snapshot + 1 that overwrites another).
    /// </summary>
    public const string CountUseAql =
        "FOR v IN @@c FILTER v._key == @key UPDATE v WITH { useCount: (v.useCount || 0) + 1 } IN @@c OPTIONS { exclusive: true } RETURN NEW.useCount";

    /// <summary>Counts one served verified answer.</summary>
    public virtual async Task CountUseAsync(VerifiedAnswerDoc doc)
    {
        if (string.IsNullOrEmpty(doc.Key)) return;
        await _graph.QueryAsync<long>(CountUseAql, new Dictionary<string, object> { { "@c", Collection }, { "key", doc.Key } });
    }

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
    public virtual async Task<VerifiedRun> RunAsync(string sql, OrchestrationContext context)
    {
        if (await ReadOnlyErrorAsync(sql, context) is { } blocked) return new VerifiedRun { Error = blocked };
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

    /// <summary>Why this SQL may not be run as a verified answer (empty, not read-only, or unchecked); null when it may.</summary>
    public async Task<string?> ReadOnlyErrorAsync(string sql, OrchestrationContext context)
    {
        if (string.IsNullOrWhiteSpace(sql)) return "Write the SQL first.";
        if (WritesOrLocks(sql)) return "Only read-only SELECT queries can be verified.";
        var platform = context.Connection?.PlatformName ?? "";
        var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(platform.ToLowerInvariant()) ?? "postgres";
        try
        {
            if (!await _glot.QuerySafeAsync(sql, dialect)) return "Only read-only SELECT queries can be verified.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Read-only check unavailable for a verified answer");
            return "The query couldn't be checked, so it wasn't run.";
        }
        return null;
    }

    private static readonly System.Text.RegularExpressions.Regex WriteTokens = new(
        @"\b(into|create|alter|drop|truncate|insert|update|delete|merge|grant|revoke|call|exec|execute|copy|vacuum|lock|set|nextval|setval|pg_sleep|pg_terminate_backend|pg_cancel_backend|lo_import|lo_export|dblink\w*|pg_read_file|pg_write_file)\b|\bfor\s+(update|share|no\s+key\s+update|key\s+share)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// True when the SQL (ignoring comments and quoted text) holds anything but a plain read: SELECT INTO, CREATE TABLE AS,
    /// row locks (FOR UPDATE), or functions with side effects. Verified SQL is served verbatim as each asker, so it must never write.
    /// </summary>
    public static bool WritesOrLocks(string sql)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(sql, @"/\*.*?\*/|--[^\n]*", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"'(?:[^']|'')*'|""(?:[^""]|"""")*""|`[^`]*`|\[[^\]]*\]", " ");
        return WriteTokens.IsMatch(s);
    }

    public static bool LooksLikeAccess(string error) =>
        System.Text.RegularExpressions.Regex.IsMatch(error, @"permission denied|access denied|not authori[sz]ed|insufficient privilege|forbidden|unauthori[sz]ed", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A context for the signed-in person on a product, to run SQL with their own access (used by Preview and Re-check).</summary>
    public virtual async Task<OrchestrationContext> ContextAsync(long companyId, long productId, long userId)
    {
        var request = new UserMessageRequest { SessionId = "verified-" + Guid.NewGuid().ToString("N")[..10], ProductId = productId, UserId = userId, TenantId = companyId };
        var context = await _sessions.GetActiveContextForRequestAsync(request, request.SessionId);
        context.SkipPersist = true;
        return context;
    }

    /// <summary>The tables a SQL statement reads (lower case, last name part), or empty when it cannot be parsed.</summary>
    public virtual async Task<List<string>> TablesAsync(string sql, string? platform)
    {
        try
        {
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString((platform ?? "").ToLowerInvariant()) ?? "postgres";
            var meta = await _glot.ExtractMetadataAsync(new SQLRequest { Sql = sql, Dialect = dialect });
            return meta?.Tables?.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Split('.').Last().Trim('`', '"', '[', ']').ToLowerInvariant()).Distinct().ToList() ?? new();
        }
        catch { return new(); }
    }

    /// <summary>Marks an entry Needs review and tells the person who approved it (in their CollabIQ inbox), once per change.</summary>
    public virtual async Task NeedsReviewAsync(VerifiedAnswerDoc v, string? note)
    {
        var already = v.Status == "needs_review";
        await SetStatusAsync(v.Key!, "needs_review", note);
        if (already) return;
        try
        {
            var address = await _mail.AddressAsync(v.CompanyId, v.ApproverId, CancellationToken.None);
            if (address == null) return;
            var html = $"<p>The verified answer <b>{System.Net.WebUtility.HtmlEncode(v.Question)}</b> needs review and is not being served as verified.</p>"
                + $"<p>{System.Net.WebUtility.HtmlEncode(note ?? "")}</p><p>Open the product's Verified answers tab and use Re-check or edit it.</p>";
            await _mail.SendAsync(v.CompanyId, v.ApproverId, new ValuePulse.Backend.API.Services.Collab.CollabSendInput { Automated = true, To = new() { address }, Subject = "Verified answer needs review", Html = html }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Needs-review notice for a verified answer was not sent");
        }
    }

    /// <summary>
    /// The product's tables or metrics changed: every verified answer on it goes to Needs review (we cannot tell which still
    /// hold, so none keeps the badge until re-checked) and its approver is told. Returns the entries flagged.
    /// </summary>
    public async Task<List<VerifiedAnswerDoc>> FlagProductChangedAsync(long companyId, long productId, string reason)
    {
        var flagged = new List<VerifiedAnswerDoc>();
        foreach (var v in (await ListAsync(companyId, productId)).Where(v => v.Status == "verified"))
        {
            await NeedsReviewAsync(v, reason);
            flagged.Add(v);
        }
        return flagged;
    }

    private static string Trim(string? s, int max) => string.IsNullOrEmpty(s) ? s ?? "" : s.Length <= max ? s : s[..max];
}
