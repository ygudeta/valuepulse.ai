using System.Security.Claims;
using System.Text.Json.Serialization;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>A reader's rating of one PulseIQ answer (Monitor).</summary>
public sealed class AnswerFeedbackDoc
{
    [JsonPropertyName("_key")] public string? Key { get; set; }
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("productId")] public long ProductId { get; set; }
    [JsonPropertyName("userId")] public long UserId { get; set; }
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("answer")] public string? Answer { get; set; }
    [JsonPropertyName("sql")] public string? Sql { get; set; }
    [JsonPropertyName("metric")] public string? Metric { get; set; }
    [JsonPropertyName("figures")] public AnswerFiguresDto? Figures { get; set; }
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    /// <summary>up | down</summary>
    [JsonPropertyName("rating")] public string Rating { get; set; } = "up";
    [JsonPropertyName("comment")] public string? Comment { get; set; }
    /// <summary>new | reviewed</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "new";
    [JsonPropertyName("inBenchmark")] public bool InBenchmark { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>The saved thread and answer this rating is about (what the Insights view links to); null for ratings given before this was kept.</summary>
    [JsonPropertyName("threadId")] public string? ThreadId { get; set; }
    [JsonPropertyName("answerId")] public string? AnswerId { get; set; }
}

/// <summary>A question with the answer the data team accepted (Benchmark): re-asked to catch regressions.</summary>
public sealed class BenchmarkItemDoc
{
    [JsonPropertyName("_key")] public string? Key { get; set; }
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("productId")] public long ProductId { get; set; }
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("metric")] public string? Metric { get; set; }
    [JsonPropertyName("expectedAnswer")] public string? ExpectedAnswer { get; set; }
    [JsonPropertyName("expectedSql")] public string? ExpectedSql { get; set; }
    [JsonPropertyName("expected")] public AnswerFiguresDto? Expected { get; set; }
    [JsonPropertyName("createdBy")] public long CreatedBy { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>pass | fail | error | running | null (never run)</summary>
    [JsonPropertyName("lastStatus")] public string? LastStatus { get; set; }
    [JsonPropertyName("lastNote")] public string? LastNote { get; set; }
    [JsonPropertyName("lastRunAt")] public DateTime? LastRunAt { get; set; }
    [JsonPropertyName("lastFigures")] public AnswerFiguresDto? LastFigures { get; set; }
    [JsonPropertyName("lastMetric")] public string? LastMetric { get; set; }
}

/// <summary>
/// PulseIQ answer feedback (👍/👎 with a comment, reviewed in Monitor) and the Benchmark: accepted questions with their
/// expected figures, re-asked through the full agent to check the answers still hold.
/// </summary>
public sealed class PulseIqFeedbackService
{
    public const string FeedbackCollection = "PulseIqFeedback";
    public const string BenchmarkCollection = "PulseIqBenchmark";

    private readonly ArangoGraphService _graph;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PulseIqFeedbackService> _logger;

    public PulseIqFeedbackService(ArangoGraphService graph, IServiceScopeFactory scopes, ILogger<PulseIqFeedbackService> logger)
    {
        _graph = graph;
        _scopes = scopes;
        _logger = logger;
    }

    // ---------------------------------------------------------------- feedback (Monitor)

    public async Task<AnswerFeedbackDoc> SaveFeedbackAsync(AnswerFeedbackDoc doc)
    {
        await _graph.EnsureDocumentCollectionAsync(FeedbackCollection);
        doc.Key ??= Guid.NewGuid().ToString("N");
        doc.Question = Trim(doc.Question, 1000);
        doc.Answer = Trim(doc.Answer, 4000);
        doc.Comment = Trim(doc.Comment, 2000);
        doc.Rating = doc.Rating == "down" ? "down" : "up";
        await _graph.UpsertVertexAsync(FeedbackCollection, doc.Key, doc);
        return doc;
    }

    public async Task<List<AnswerFeedbackDoc>> ListFeedbackAsync(long companyId, long productId, string? rating, int limit = 200)
    {
        await _graph.EnsureDocumentCollectionAsync(FeedbackCollection);
        return await _graph.QueryAsync<AnswerFeedbackDoc>(
            @"FOR f IN @@c FILTER f.companyId == @company AND f.productId == @product AND (@rating == null OR f.rating == @rating)
              SORT f.createdAt DESC LIMIT @limit RETURN f",
            new Dictionary<string, object> { { "@c", FeedbackCollection }, { "company", companyId }, { "product", productId }, { "rating", (object?)rating! }, { "limit", limit } });
    }

    public async Task MarkReviewedAsync(string key, bool reviewed) =>
        await _graph.UpsertVertexAsync(FeedbackCollection, key, new Dictionary<string, object> { { "status", reviewed ? "reviewed" : "new" } });

    // ---------------------------------------------------------------- benchmark

    public async Task<BenchmarkItemDoc> AddBenchmarkAsync(BenchmarkItemDoc item, string? feedbackKey)
    {
        await _graph.EnsureDocumentCollectionAsync(BenchmarkCollection);
        item.Key ??= Guid.NewGuid().ToString("N");
        item.Question = Trim(item.Question, 1000);
        item.ExpectedAnswer = Trim(item.ExpectedAnswer, 4000);
        await _graph.UpsertVertexAsync(BenchmarkCollection, item.Key, item);
        if (!string.IsNullOrWhiteSpace(feedbackKey))
            await _graph.UpsertVertexAsync(FeedbackCollection, feedbackKey, new Dictionary<string, object> { { "inBenchmark", true } });
        return item;
    }

    public async Task<List<BenchmarkItemDoc>> ListBenchmarkAsync(long companyId, long productId)
    {
        await _graph.EnsureDocumentCollectionAsync(BenchmarkCollection);
        return await _graph.QueryAsync<BenchmarkItemDoc>(
            "FOR b IN @@c FILTER b.companyId == @company AND b.productId == @product SORT b.createdAt DESC RETURN b",
            new Dictionary<string, object> { { "@c", BenchmarkCollection }, { "company", companyId }, { "product", productId } });
    }

    public Task DeleteBenchmarkAsync(string key) => _graph.DeleteDocumentAsync(BenchmarkCollection, key);

    /// <summary>
    /// Re-asks every benchmark question of a product through the full agent, in the background, one at a time, as the
    /// user who started the run. Each item is marked running, then pass / fail / error with what differed.
    /// </summary>
    public async Task<int> StartRunAsync(long companyId, long productId, ClaimsPrincipal user)
    {
        var items = await ListBenchmarkAsync(companyId, productId);
        foreach (var i in items) await SetStatusAsync(i.Key!, "running", null, null, null);
        var principal = new ClaimsPrincipal(user.Identities.Select(x => x.Clone()));
        _ = Task.Run(async () =>
        {
            foreach (var item in items)
            {
                try { await RunOneAsync(item, companyId, productId, principal); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Benchmark item {Key} failed to run.", item.Key);
                    await SetStatusAsync(item.Key!, "error", "The question could not be answered.", null, null);
                }
            }
        });
        return items.Count;
    }

    private async Task RunOneAsync(BenchmarkItemDoc item, long companyId, long productId, ClaimsPrincipal user)
    {
        using var scope = _scopes.CreateScope();
        // the services read the user from the HTTP context: give this background scope the user who started the run
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = user, RequestServices = scope.ServiceProvider };
        var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
        var orchestrator = scope.ServiceProvider.GetRequiredService<AgentOrchestrator>();
        var userId = long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0;

        var request = new UserMessageRequest
        {
            SessionId = "benchmark-" + Guid.NewGuid().ToString("N")[..10],
            Message = item.Question,
            ProductId = productId,
            UserId = userId,
            TenantId = companyId,
        };
        var context = await sessions.GetActiveContextForRequestAsync(request, request.SessionId);
        context.Message = item.Question;
        context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = item.Question });
        context.ResolvedConceptLabels = new List<string>();
        context.AnswerBasis = null;
        context.SkipPersist = true;

        var result = await orchestrator.ProcessAsync(context);
        var figures = context.AnswerBasis?.Figures;
        var got = figures == null ? null : new AnswerFiguresDto
        {
            Measure = figures.Measure, Format = figures.Format, Rows = figures.Rows, Total = figures.Total, Average = figures.Average,
            Min = figures.Min, Max = figures.Max, MinLabel = figures.MinLabel, MaxLabel = figures.MaxLabel, Top5Share = figures.Top5Share,
        };
        var (status, note) = result.Success ? Compare(item.Expected, got) : ("error", "The agent could not answer the question.");
        await SetStatusAsync(item.Key!, status, note, got, context.AnswerBasis?.Metric);
    }

    /// <summary>
    /// The answer holds when it covers the same number of rows and its total (or average, for a rate) and its highest
    /// value are within 1% of the accepted answer.
    /// </summary>
    public static (string Status, string Note) Compare(AnswerFiguresDto? expected, AnswerFiguresDto? got)
    {
        if (expected == null) return ("pass", "No expected figures were saved; the question was answered.");
        if (got == null) return ("fail", "The new answer has no comparable figures (no ranking or breakdown).");
        var diffs = new List<string>();
        static bool Close(double? a, double? b) => a == null || b == null || Math.Abs(a.Value - b.Value) <= Math.Max(1e-9, Math.Abs(a.Value) * 0.01);
        string F(double? v) => v == null ? "–" : v.Value.ToString(Math.Abs(v.Value) >= 100 ? "#,##0" : "0.####", System.Globalization.CultureInfo.InvariantCulture);
        if (expected.Rows != got.Rows) diffs.Add($"rows {expected.Rows} → {got.Rows}");
        if (expected.Total != null && !Close(expected.Total, got.Total)) diffs.Add($"total {F(expected.Total)} → {F(got.Total)}");
        else if (expected.Total == null && !Close(expected.Average, got.Average)) diffs.Add($"average {F(expected.Average)} → {F(got.Average)}");
        if (!Close(expected.Max, got.Max)) diffs.Add($"highest {F(expected.Max)} → {F(got.Max)}");
        return diffs.Count == 0 ? ("pass", "Same rows, total and highest value as the accepted answer.") : ("fail", "Changed: " + string.Join("; ", diffs));
    }

    private Task SetStatusAsync(string key, string status, string? note, AnswerFiguresDto? figures, string? metric)
    {
        var patch = new Dictionary<string, object?> { { "lastStatus", status }, { "lastNote", note } };
        if (status != "running")
        {
            patch["lastRunAt"] = DateTime.UtcNow;
            patch["lastFigures"] = figures;
            patch["lastMetric"] = metric;
        }
        return _graph.UpsertVertexAsync(BenchmarkCollection, key, patch);
    }

    private static string Trim(string? s, int max) => string.IsNullOrEmpty(s) ? s ?? "" : s.Length <= max ? s : s[..max];
}
