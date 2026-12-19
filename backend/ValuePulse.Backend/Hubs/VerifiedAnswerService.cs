using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;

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
    /// <summary>
    /// The product's structure (repository, connection, assets, live semantics of its tables) when the answer was approved or
    /// last re-checked. A different value at serve time means the product changed: the entry is not served (Needs review).
    /// </summary>
    [JsonPropertyName("structureFingerprint")] public string? StructureFingerprint { get; set; }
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
    /// <summary>The result hit the run's row cap, so <see cref="RowCount"/> is "at least" this many, not the total.</summary>
    public bool RowCountCapped { get; set; }
}

/// <summary>What the chat does with a question: serve this verified entry, offer this one as Did you mean, or neither.</summary>
public sealed record VerifiedResolution(VerifiedAnswerDoc? Serve, VerifiedAnswerDoc? Near)
{
    public static readonly VerifiedResolution Nothing = new(null, null);
}

/// <summary>Verified answers: storage (document collection, no SQL migration), safe runs and matching.</summary>
public class VerifiedAnswerService
{
    public const string Collection = "PulseIqVerified";
    private const int PreviewRows = 20;

    /// <summary>Storage limits. Requests over them are refused (400) before anything runs; approved text is never cut.</summary>
    public const int MaxQuestion = 1000, MaxPhrasing = 1000, MaxPhrasings = 20, MaxSql = 20000;

    public const string CheckUnavailable = "The query couldn't be checked, so it wasn't run.";
    public const string ProductChanged = "The product's tables or metrics changed since this answer was verified. Re-check it before it is shown as verified again.";

    private readonly ArangoGraphService _graph;
    private readonly SqlExecutionTool _exec;
    private readonly SqlGlotClient _glot;
    private readonly ISessionManager _sessions;
    private readonly ValuePulse.Backend.API.Services.Collab.CollabMailService _mail;
    private readonly ILogger<VerifiedAnswerService> _logger;
    private readonly IServiceScopeFactory? _scopes;

    public VerifiedAnswerService(ArangoGraphService graph, SqlExecutionTool exec, SqlGlotClient glot, ISessionManager sessions, ValuePulse.Backend.API.Services.Collab.CollabMailService mail, ILogger<VerifiedAnswerService> logger, IServiceScopeFactory? scopes = null)
    {
        _graph = graph; _exec = exec; _glot = glot; _sessions = sessions; _mail = mail; _logger = logger; _scopes = scopes;
    }

    /// <summary>Why a create/update body is over the storage limits (refused, never truncated); null when it fits.</summary>
    public static string? TooLong(string? question, IReadOnlyCollection<string>? phrasings, string? sql)
    {
        if ((question?.Length ?? 0) > MaxQuestion) return $"The question is longer than {MaxQuestion} characters. Shorten it.";
        if ((sql?.Length ?? 0) > MaxSql) return $"The SQL is longer than {MaxSql} characters. Shorten it.";
        var listed = phrasings?.Where(p => !string.IsNullOrWhiteSpace(p)).ToList() ?? new();
        if (listed.Count > MaxPhrasings) return $"Add at most {MaxPhrasings} other phrasings.";
        if (listed.Any(p => p.Trim().Length > MaxPhrasing)) return $"Each phrasing can be at most {MaxPhrasing} characters.";
        return null;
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
        // what was previewed and approved is stored exactly: over the limits is refused, never cut
        if (TooLong(doc.Question, doc.Phrasings, doc.Sql) is { } tooLong) throw new ArgumentException(tooLong);
        await _graph.EnsureDocumentCollectionAsync(Collection);
        doc.Key ??= Guid.NewGuid().ToString("N");
        doc.Phrasings = doc.Phrasings.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        doc.Fingerprint = VerifiedAnswerMatcher.Fingerprint(doc.Question);
        doc.StructureFingerprint = await StructureFingerprintAsync(doc.CompanyId, doc.ProductId);
        if (tables != null) doc.Tables = tables.Select(t => t.ToLowerInvariant()).Distinct().ToList();
        await _graph.UpsertVertexAsync(Collection, doc.Key, doc);
        return doc;
    }

    /// <summary>Removes the entry only when key, company and product all match, in one query (no lookup-then-delete by key).</summary>
    public const string DeleteAql =
        "FOR v IN @@c FILTER v._key == @key AND v.companyId == @company AND v.productId == @product REMOVE v IN @@c RETURN OLD._key";

    /// <summary>Deletes the entry of this company and product; false when there is none (another company's or product's key).</summary>
    public virtual async Task<bool> DeleteAsync(long companyId, long productId, string key)
    {
        await _graph.EnsureDocumentCollectionAsync(Collection);
        var removed = await _graph.QueryAsync<string>(DeleteAql,
            new Dictionary<string, object> { { "@c", Collection }, { "key", key }, { "company", companyId }, { "product", productId } });
        return removed.Count > 0;
    }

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
    /// What the chat does with this question. With <paramref name="verifiedId"/> (the person chose a Did-you-mean suggestion)
    /// that entry is loaded, scoped to the company and product, and served when it is still verified; otherwise the question is
    /// matched. A matched entry is served only when the company's "Certified sources only" setting allows the product, the
    /// product's structure is the one the entry was approved on, and its SQL passes every read-only check. An entry that fails
    /// a check of its own (guard, parse, unsupported platform, changed product) goes to Needs review and is not served again;
    /// in every case the asker gets the normal answer instead.
    /// </summary>
    public virtual async Task<VerifiedResolution> ResolveAsync(long companyId, long productId, string? question, string? verifiedId, bool certifiedOnly, OrchestrationContext context)
    {
        VerifiedAnswerDoc? hit, near = null;
        if (!string.IsNullOrWhiteSpace(verifiedId))
        {
            var chosen = await GetAsync(companyId, productId, verifiedId.Trim());
            hit = chosen?.Status == "verified" ? chosen : null;
        }
        else (hit, near) = await FindAsync(companyId, productId, question ?? "");
        if (hit == null && near == null) return VerifiedResolution.Nothing;

        // "Certified sources only": a verified answer on an uncertified product is not served (nor offered); the normal
        // path applies the policy and gives its refusal
        if (certifiedOnly && !await ProductCertifiedAsync(companyId, productId)) return VerifiedResolution.Nothing;
        if (hit == null) return new VerifiedResolution(null, near);
        return await ServableAsync(hit, context) ? new VerifiedResolution(hit, null) : VerifiedResolution.Nothing;
    }

    /// <summary>True when the entry may be served now; a fault of the entry itself sends it to Needs review.</summary>
    private async Task<bool> ServableAsync(VerifiedAnswerDoc hit, OrchestrationContext context)
    {
        var current = await StructureFingerprintAsync(hit.CompanyId, hit.ProductId);
        if (current == null) return false; // the product could not be read: don't serve, but it's not the entry's fault
        if (!string.Equals(hit.StructureFingerprint, current, StringComparison.Ordinal))
        {
            await NeedsReviewAsync(hit, ProductChanged);
            return false;
        }
        var blocked = await ReadOnlyErrorAsync(hit.Sql, context);
        if (blocked == null) return true;
        // any block of the stored SQL (guard, strict parse, unsupported platform) is the entry's; an unavailable checker is not
        if (blocked != CheckUnavailable) await NeedsReviewAsync(hit, blocked);
        return false;
    }

    /// <summary>
    /// The product's structure now: kit, repository, connection, assets and their repositories, and the live semantics
    /// (measures, dimensions, relationships) of each of its tables. Null when it can't be read.
    /// </summary>
    public virtual async Task<string?> StructureFingerprintAsync(long companyId, long productId)
    {
        if (_scopes == null) return null;
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            var p = await db.Products.AsNoTracking().Where(x => x.Id == productId && x.CompanyId == companyId)
                .Select(x => new { x.Kit, x.RepositoryId, x.ConnectionId, x.Assets }).FirstOrDefaultAsync();
            if (p == null) return null;
            var assetIds = (p.Assets ?? new List<long>()).Where(a => a != productId).Distinct().ToList();
            var assets = await db.Products.AsNoTracking().Where(x => assetIds.Contains(x.Id) && x.CompanyId == companyId)
                .Select(x => new { x.Id, x.RepositoryId }).ToListAsync();
            var keys = new[] { p.RepositoryId }.Concat(assets.Select(a => a.RepositoryId))
                .Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? k[6..] : k!)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.Ordinal).ToList();
            var views = scope.ServiceProvider.GetService<ValuePulse.Backend.API.Service.ISemanticViewRepository>();
            var semantics = new List<string>();
            foreach (var k in keys)
            {
                var v = views == null ? null : await views.GetLatestViewForTableAsync($"Table/{k}");
                semantics.Add(k + "=" + (v == null ? "-" : ValuePulse.Backend.API.Service.OssieSemanticsService.LiveHash(v)));
            }
            return StructureFingerprint(p.Kit, p.RepositoryId, p.ConnectionId, assets.Select(a => (a.Id, a.RepositoryId)), semantics);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The product's structure could not be read for a verified answer");
            return null;
        }
    }

    /// <summary>A stable hash of a product's structure (order of assets and tables does not matter).</summary>
    public static string StructureFingerprint(string? kit, string? repositoryId, long? connectionId, IEnumerable<(long Id, string? RepositoryId)> assets, IEnumerable<string> semantics)
    {
        var text = string.Join("\n", new[]
        {
            "kit=" + (kit ?? "").Trim().ToLowerInvariant(),
            "repo=" + (repositoryId ?? "").Trim(),
            "conn=" + (connectionId?.ToString() ?? ""),
            "assets=" + string.Join(",", assets.OrderBy(a => a.Id).Select(a => a.Id + ":" + (a.RepositoryId ?? "").Trim())),
            "semantics=" + string.Join(",", semantics.OrderBy(x => x, StringComparer.Ordinal)),
        });
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..24].ToLowerInvariant();
    }

    /// <summary>The product and every asset behind it are certified (the same rule the certified-sources gate uses); false when unknown.</summary>
    public virtual async Task<bool> ProductCertifiedAsync(long companyId, long productId)
    {
        if (_scopes == null) return false;
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            var top = await db.Products.AsNoTracking().Where(x => x.Id == productId && x.CompanyId == companyId)
                .Select(x => new { x.Id, x.Assets, x.Status, x.CertificationJson }).FirstOrDefaultAsync();
            if (top == null) return false;
            var assetIds = (top.Assets ?? new List<long>()).Where(a => a != top.Id).Distinct().ToList();
            var assets = await db.Products.AsNoTracking().Where(x => assetIds.Contains(x.Id))
                .Select(x => new { x.Status, x.CertificationJson }).ToListAsync();
            if (assets.Count != assetIds.Count) return false;
            return new[] { (top.Status, top.CertificationJson) }.Concat(assets.Select(a => (a.Status, a.CertificationJson)))
                .All(x => CertifiedSourcesPolicy.IsCertifiedProduct(x.Status, CertifiedSourcesPolicy.CertificationStatusOf(x.CertificationJson)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Certification could not be checked for a verified answer; not serving it");
            return false;
        }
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
            var rich = await _exec.ExecuteAsync(new Dictionary<string, object> { { "sql", sql }, { SqlExecutionTool.ReadOnlyParam, true } }, context) as RichAgentResult;
            var qm = (rich?.MainOutput as SqlGenerationResult)?.QueryResult;
            if (qm == null || !qm.Success)
            {
                var err = qm?.ErrorMessage ?? "The query failed.";
                return new VerifiedRun { Error = err.Length > 400 ? err[..400] : err, AccessDenied = LooksLikeAccess(err) };
            }
            var rows = qm.Output?.Rows?.Data ?? new();
            var total = long.TryParse(qm.Output?.Rows?.Total, out var t) ? t : 0;
            return new VerifiedRun
            {
                Ok = true,
                Columns = qm.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new(),
                Rows = rows.Take(PreviewRows).Select(r => r.Cast<object?>().ToList()).ToList(),
                // the true total when the engine reported one beyond the rows returned; otherwise the rows returned, and at the
                // run's cap (SqlAgent.PageCap) the total is unknown, so it is labelled "at least N (capped)"
                RowCount = Math.Max(rows.Count, total),
                RowCountCapped = total <= rows.Count && rows.Count >= SqlAgent.PageCap,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "A verified answer's SQL threw");
            return new VerifiedRun { Error = "The query could not be run.", AccessDenied = LooksLikeAccess(ex.Message) };
        }
    }

    /// <summary>Why this SQL may not be run as a verified answer (empty, not read-only, or unchecked); null when it may.</summary>
    public virtual async Task<string?> ReadOnlyErrorAsync(string sql, OrchestrationContext context)
    {
        if (string.IsNullOrWhiteSpace(sql)) return "Write the SQL first.";
        // fail closed: only platforms whose run is read-only enforced (or explicitly guard-only) take verified SQL, and the
        // strict parse uses that platform's own dialect (never a default one)
        var platform = context.Connection?.PlatformName;
        if (ReadOnlySqlGuard.Check(sql, platform) is { } why) return why;
        if (ReadOnlyExecution.RefusalFor(platform) is { } unsupported) return unsupported;
        var dialect = ReadOnlyExecution.PlanFor(platform)!.Dialect;
        try
        {
            if (!await _glot.QuerySafeAsync(sql, dialect)) return "Only read-only SELECT queries can be verified.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Read-only check unavailable for a verified answer");
            return CheckUnavailable;
        }
        return null;
    }

    /// <summary>
    /// True when the SQL is anything but one plain read: more than one statement, a write (DML/DDL, SELECT INTO, writable CTE),
    /// a row lock (FOR UPDATE) or a function with side effects, wherever comments or quotes try to hide it (see
    /// <see cref="ReadOnlySqlGuard"/>). Verified SQL is served verbatim as each asker, so it must never write.
    /// </summary>
    public static bool WritesOrLocks(string sql) => ReadOnlySqlGuard.Check(sql) != null;

    public static bool LooksLikeAccess(string error) =>
        System.Text.RegularExpressions.Regex.IsMatch(error, @"permission denied|access denied|not authori[sz]ed|insufficient privilege|forbidden|unauthori[sz]ed", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// True when a database error says the approved SQL itself no longer fits the data: a missing or renamed column, table,
    /// schema or function, or a syntax/compile error. Only these send a served entry to Needs review; timeouts, outages,
    /// rate limits and other transient failures say nothing about the SQL, so the asker just gets the normal answer.
    /// </summary>
    public static bool LooksLikeStaleSql(string error) =>
        !string.IsNullOrWhiteSpace(error) && StaleSql.IsMatch(error);

    private static readonly System.Text.RegularExpressions.Regex StaleSql = new(
        // generic / Postgres / DuckDB / SQLite
        @"\b(column|relation|table|view|schema|function|operator|type|database)\b[^\n]{0,200}?\b(does not exist|doesn't exist|not found)\b" +
        @"|no such (column|table|function)|syntax error|parse error|parser error|binder error|catalog error" +
        // SQL Server
        @"|invalid (column|object) name|incorrect syntax|could not be bound|is not a recognized built-in function" +
        // MySQL
        @"|unknown (column|table|function)|error in your sql syntax" +
        // Oracle
        @"|ORA-00904|ORA-00942|ORA-00933|ORA-00936|invalid identifier" +
        // Snowflake / Databricks / BigQuery
        @"|sql compilation error|UNRESOLVED_COLUMN|UNRESOLVED_ROUTINE|TABLE_OR_VIEW_NOT_FOUND|PARSE_SYNTAX_ERROR|cannot resolve|unrecognized name|not found: (table|dataset|column)|no matching signature",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>A served entry's failed run sends it to Needs review only when the SQL looks stale and the asker isn't simply denied access.</summary>
    public static bool FailureFlagsEntry(string error) => !LooksLikeAccess(error) && LooksLikeStaleSql(error);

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
}
