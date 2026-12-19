using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>Where a Deep research step looks: a data product, the person's own documents and meetings, or the web.</summary>
public sealed class ResearchSource
{
    public const string Product = "product", Files = "files", Web = "web";
    public const string FilesName = "My documents and meetings", WebName = "The web";

    /// <summary>product | files | web</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = Product;
    [JsonPropertyName("productId")] public long? ProductId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

/// <summary>One step of an editable research plan. A web step's question IS its search query (shown before Run).</summary>
public sealed class ResearchStep
{
    public const string Waiting = "waiting", Running = "running", Done = "done", Failed = "failed", Skipped = "skipped";

    [JsonPropertyName("title")] public string Title { get; set; } = "";
    /// <summary>headline | breakdown | trend | driver | cross_check | coverage | documents | web</summary>
    [JsonPropertyName("purpose")] public string Purpose { get; set; } = "";
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("source")] public ResearchSource Source { get; set; } = new();
    /// <summary>The query that leaves this machine for a web step (empty for other steps).</summary>
    [JsonPropertyName("query")] public string? Query { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = Waiting;
    /// <summary>Why a step failed or was skipped, in plain words.</summary>
    [JsonPropertyName("note")] public string? Note { get; set; }
}

/// <summary>A research plan and, once it runs, the state of each step. Lives in memory for the length of a session.</summary>
public sealed class ResearchPlanState
{
    public const string Planned = "planned", Approved = "approved", Running = "running", Finished = "done";

    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("phase")] public string Phase { get; set; } = Planned;
    [JsonPropertyName("max")] public int Max { get; set; } = ResearchLimits.MaxSteps;
    [JsonPropertyName("steps")] public List<ResearchStep> Steps { get; set; } = new();
    /// <summary>Every web query sent out for this research (the record the privacy test reads).</summary>
    [JsonPropertyName("outbound")] public List<string> OutboundQueries { get; set; } = new();
    [JsonPropertyName("savedUrl")] public string? SavedUrl { get; set; }

    [JsonIgnore] public long UserId { get; set; }
    [JsonIgnore] public long CompanyId { get; set; }
    [JsonIgnore] public string SessionId { get; set; } = "";
    [JsonIgnore] public long? ProductId { get; set; }
    [JsonIgnore] public string? ReportMarkdown { get; set; }
    [JsonIgnore] public string ReportTitle { get; set; } = "";
    [JsonIgnore] public DateTime Created { get; set; } = DateTime.UtcNow;
    [JsonIgnore] public object Gate { get; } = new();
}

public static class ResearchLimits
{
    public const int MaxSteps = 8;
    public static readonly TimeSpan StepTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Runs one step with a time limit that really stops it: the work gets a token that is cancelled when the limit passes
    /// (or the run is cancelled), and it is handed down to the SQL and the source searches. Returns at the limit even if
    /// the work has not noticed yet; a timed-out step's result is never used.
    /// </summary>
    public static async Task<(T? Value, bool TimedOut)> RunWithTimeoutAsync<T>(Func<CancellationToken, Task<T>> work, TimeSpan timeout, CancellationToken run = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(run);
        cts.CancelAfter(timeout);
        Task<T> task;
        try { task = work(cts.Token); }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { return (default, true); }
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cts.Token.Register(() => stopped.TrySetResult()))
            await Task.WhenAny(task, stopped.Task);
        if (task.IsCompletedSuccessfully) return (task.Result, false);
        if (!cts.IsCancellationRequested) return (await task, false); // a fault of its own: the caller handles it
        _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return (default, true);
    }
}

/// <summary>
/// Plans by id, owner only. In memory: a plan only matters for the run the person is about to start and the report they
/// may save right after; it is kept for <see cref="Lifetime"/> and lost on a restart (the person is told it expired).
/// </summary>
public sealed class DeepResearchStore
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    public const string ExpiredMessage = "This research plan has expired (plans are kept for 12 hours, and not across a server restart). Ask the question again to start a new plan.";

    private readonly ConcurrentDictionary<string, ResearchPlanState> _plans = new();

    /// <summary>How many plans are held (for tests and diagnostics).</summary>
    public int Count => _plans.Count;

    /// <summary>Drops plans older than <see cref="Lifetime"/>. Runs on every add and every read.</summary>
    private void Sweep()
    {
        var now = DateTime.UtcNow;
        foreach (var old in _plans.Where(p => now - p.Value.Created > Lifetime).Select(p => p.Key).ToList())
            _plans.TryRemove(old, out _);
    }

    public ResearchPlanState Add(ResearchPlanState plan)
    {
        Sweep();
        _plans[plan.Id] = plan;
        return plan;
    }

    /// <summary>The plan, only for the person it was made for (null when unknown, expired or someone else's).</summary>
    public ResearchPlanState? Get(string id, long userId)
    {
        Sweep();
        return _plans.TryGetValue(id ?? "", out var p) && p.UserId == userId ? p : null;
    }

    /// <summary>The newest approved plan of this chat session that has not started; marks it running.</summary>
    public ResearchPlanState? TakeApproved(long userId, string sessionId)
    {
        Sweep();
        var plan = _plans.Values.Where(p => p.UserId == userId && p.SessionId == sessionId && p.Phase == ResearchPlanState.Approved)
            .OrderByDescending(p => p.Created).FirstOrDefault();
        if (plan == null) return null;
        lock (plan.Gate)
        {
            if (plan.Phase != ResearchPlanState.Approved) return null;
            plan.Phase = ResearchPlanState.Running;
        }
        return plan;
    }
}

/// <summary>What a plan may name: only data products the person can ask PulseIQ about, plus their own files and the web.</summary>
public sealed class DeepResearchAccess
{
    private readonly AppDbContext _db;
    private readonly IResourceAccessEvaluator _access;

    public DeepResearchAccess(AppDbContext db, IResourceAccessEvaluator access) { _db = db; _access = access; }

    /// <summary>The data products this person can use (never the ones they can't, not even their names).</summary>
    public async Task<List<ResearchSource>> ProductsAsync(long companyId, ClaimsPrincipal user, CancellationToken ct)
    {
        using var quiet = AccessEventLog.Quiet(); // listing what's usable is not an access
        var all = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == companyId && (p.Status == null || p.Status.ToLower() != "archived"))
            .OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).Take(2000).ToListAsync(ct);
        // one batched check for every product (the same rule as the single check)
        var allowed = await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, all.Select(p => p.Id.ToString()).ToList(), new[] { "productAIChat" }, user, ct);
        return all.Where(p => allowed.TryGetValue(p.Id.ToString(), out var keys) && keys.TryGetValue("productAIChat", out var ok) && ok)
            .Select(p => new ResearchSource { Kind = ResearchSource.Product, ProductId = p.Id, Name = p.Name ?? $"Product {p.Id}" }).ToList();
    }

    public async Task<List<ResearchSource>> SourcesAsync(long companyId, ClaimsPrincipal user, CancellationToken ct)
    {
        var list = await ProductsAsync(companyId, user, ct);
        list.Add(new ResearchSource { Kind = ResearchSource.Files, Name = ResearchSource.FilesName });
        list.Add(new ResearchSource { Kind = ResearchSource.Web, Name = ResearchSource.WebName });
        return list;
    }

    /// <summary>
    /// Is this one source usable by the person? Files and the web always are as a source: every document and meeting
    /// passage a files step finds is checked on its own (DeepResearchPassageAccess) before it can be used.
    /// </summary>
    public async Task<bool> CanUseAsync(ResearchSource source, long companyId, ClaimsPrincipal? user, CancellationToken ct)
    {
        if (source.Kind is ResearchSource.Files or ResearchSource.Web) return true;
        if (source.Kind != ResearchSource.Product || source.ProductId is not long id || user == null) return false;
        // one scoped DbContext is not thread-safe: checks from steps that run in parallel take turns
        await _gate.WaitAsync(ct);
        try
        {
            if (!await _db.Products.AsNoTracking().AnyAsync(p => p.Id == id && p.CompanyId == companyId, ct)) return false;
            using var quiet = AccessEventLog.Quiet();
            return await _access.HasProductPermissionAsync(id, "productAIChat", user, ct);
        }
        finally { _gate.Release(); }
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
}

/// <summary>Rules of Deep research that don't need a database: limits, the web query, which figures may be shown.</summary>
public static class DeepResearchRules
{
    public const int MaxQueryChars = 200;

    /// <summary>
    /// The web search query for a step: ONLY the step's own wording (the person's plan text), clipped. Never text taken
    /// from documents, meetings or query results, so nothing private leaves in a search.
    /// </summary>
    public static string WebQuery(ResearchStep step)
    {
        var q = System.Text.RegularExpressions.Regex.Replace(step.Question ?? "", @"\s+", " ").Trim();
        return q.Length <= MaxQueryChars ? q : q[..MaxQueryChars].TrimEnd();
    }

    /// <summary>Normalises a plan from the client: trims, caps, fills the web query. Returns an error for a bad shape.</summary>
    public static string? Check(List<ResearchStep>? steps)
    {
        if (steps == null || steps.Count == 0) return "A plan needs at least one step.";
        if (steps.Count > ResearchLimits.MaxSteps) return $"A plan can have at most {ResearchLimits.MaxSteps} steps. Remove {steps.Count - ResearchLimits.MaxSteps} to run it.";
        foreach (var s in steps)
        {
            if (string.IsNullOrWhiteSpace(s.Question)) return "Every step needs a question.";
            if (s.Source == null || s.Source.Kind is not (ResearchSource.Product or ResearchSource.Files or ResearchSource.Web)) return "Every step needs a source.";
            if (s.Source.Kind == ResearchSource.Product && s.Source.ProductId is not > 0) return "A data step needs a data product.";
        }
        return null;
    }

    public static void Tidy(ResearchStep s, int number)
    {
        s.Title = string.IsNullOrWhiteSpace(s.Title) ? $"Step {number}" : s.Title.Trim()[..Math.Min(s.Title.Trim().Length, 80)];
        s.Question = s.Question.Trim();
        s.Status = ResearchStep.Waiting;
        s.Note = null;
        if (s.Source.Kind != ResearchSource.Product) s.Source.ProductId = null;
        s.Source.Name = s.Source.Kind switch { ResearchSource.Files => ResearchSource.FilesName, ResearchSource.Web => ResearchSource.WebName, _ => s.Source.Name };
        s.Query = s.Source.Kind == ResearchSource.Web ? WebQuery(s) : null;
        if (string.IsNullOrWhiteSpace(s.Purpose)) s.Purpose = s.Source.Kind == ResearchSource.Files ? "documents" : s.Source.Kind == ResearchSource.Web ? "web" : "breakdown";
    }

    /// <summary>
    /// Can a key figure ("$99.1M", "19.0%", "18,946") be tied to a step's result: equal, to the precision shown, to a
    /// cell, or to a total, average, minimum, maximum or row count of a column? Warehouse figures count only as the stated
    /// statistic of a named column (or the row count), never as any number that happens to be in that text; when the
    /// figure's label names one of those columns, only that column's statistics count.
    /// </summary>
    public static bool Traceable(string value, IReadOnlyList<IReadOnlyList<object?>> rows, string? warehouseFigures = null, string? label = null)
    {
        if (!TryParse(value, out var shown, out var tolerance, out var percent)) return false;
        var stats = WarehouseFigures(warehouseFigures);
        var named = stats.Where(f => f.Column != "" && NamesColumn(label, f.Column)).ToList();
        var extra = (named.Count > 0 ? named : stats).Select(f => f.Value);
        foreach (var candidate in Candidates(rows).Concat(extra))
        {
            if (Math.Abs(candidate - shown) <= tolerance) return true;
            if (percent && Math.Abs(candidate * 100 - shown) <= tolerance) return true;
        }
        return false;
    }

    /// <summary>One statistic of the warehouse figures: column ("" for the row count), statistic, value.</summary>
    public sealed record WarehouseFigure(string Column, string Statistic, double Value);

    /// <summary>
    /// The labelled statistics in the warehouse figures text ("Computed in the warehouse over the FULL result (750 rows, ...):
    /// hero_count: total 750, average 250, min 3, max 387, top 5 rows hold 700 (93.3%); ..."). Stray numbers in the
    /// surrounding words ("top 20", "e.g.") are not statistics.
    /// </summary>
    public static List<WarehouseFigure> WarehouseFigures(string? text)
    {
        var list = new List<WarehouseFigure>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        const string Num = @"(-?\d[\d,]*(?:\.\d+)?)";
        static double D(string x) => double.Parse(x.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture);
        var rowsCount = System.Text.RegularExpressions.Regex.Match(text, $@"FULL result \({Num} rows");
        if (rowsCount.Success) list.Add(new("", "rows", D(rowsCount.Groups[1].Value)));
        // "name: total X, average Y, min Z, max W[, top 5 rows hold T (P%)]" (a composite: "name (a + b per row): total ...")
        var body = System.Text.RegularExpressions.Regex.Match(text, @"no row limit\):\s*(.*)").Groups[1].Value;
        if (body == "") body = text;
        foreach (var part in body.Split(';'))
        {
            var m = System.Text.RegularExpressions.Regex.Match(part, $@"^\s*([^:]+?)(?:\s*\([^)]*\))?:\s*total {Num}");
            if (!m.Success) continue;
            var column = m.Groups[1].Value.Trim();
            foreach (System.Text.RegularExpressions.Match st in System.Text.RegularExpressions.Regex.Matches(part, $@"\b(total|average|min|max) {Num}"))
                list.Add(new(column, st.Groups[1].Value, D(st.Groups[2].Value)));
            var top = System.Text.RegularExpressions.Regex.Match(part, $@"top 5 rows hold {Num} \({Num}%\)");
            if (top.Success)
            {
                list.Add(new(column, "top5", D(top.Groups[1].Value)));
                list.Add(new(column, "top5share", D(top.Groups[2].Value) / 100));
            }
        }
        return list;
    }

    /// <summary>Does a figure's label name this column ("Total heroes" names hero_count; "Average powers per hero" names avg_powers)?</summary>
    internal static bool NamesColumn(string? label, string column)
    {
        static HashSet<string> Words(string? x) => System.Text.RegularExpressions.Regex.Matches((x ?? "").ToLowerInvariant(), @"[a-z]+")
            .Select(m => m.Value).Where(w => w.Length > 2 && w is not ("total" or "count" or "number" or "the" or "and" or "per" or "with" or "average" or "avg" or "sum" or "all"))
            .Select(w => w.EndsWith("ies") ? w[..^3] + "y" : w.EndsWith("es") && w.Length > 4 ? w[..^2] : w.EndsWith('s') ? w[..^1] : w).ToHashSet();
        var a = Words(label);
        var b = Words(column);
        return a.Count > 0 && b.Count > 0 && b.All(w => a.Any(x => x == w || x.EndsWith(w) || w.EndsWith(x)));
    }

    private static IEnumerable<double> Candidates(IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        yield return rows.Count;
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        for (var c = 0; c < width; c++)
        {
            var col = new List<double>();
            foreach (var r in rows)
                if (c < r.Count && r[c] != null && double.TryParse(Convert.ToString(r[c], CultureInfo.InvariantCulture)?.Replace(",", "").TrimEnd('%'),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    col.Add(d);
            foreach (var d in col) yield return d;
            if (col.Count > 1)
            {
                yield return col.Sum();
                yield return col.Average();
                yield return col.Min();
                yield return col.Max();
                yield return col.Count;
            }
        }
    }

    internal static bool TryParse(string value, out double number, out double tolerance, out bool percent)
    {
        number = 0; tolerance = 0; percent = false;
        var m = System.Text.RegularExpressions.Regex.Match(value ?? "", @"(-?)\$?\s*(-?)(\d[\d,]*(?:\.(\d+))?)\s*([KMBkmb]|bn)?\s*(%)?");
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[3].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var mantissa)) return false;
        var scale = m.Groups[5].Value.ToLowerInvariant() switch { "k" => 1e3, "m" => 1e6, "b" or "bn" => 1e9, _ => 1.0 };
        var decimals = m.Groups[4].Success ? m.Groups[4].Value.Length : 0;
        number = mantissa * scale * (m.Groups[1].Value == "-" || m.Groups[2].Value == "-" ? -1 : 1);
        tolerance = 0.5001 * Math.Pow(10, -decimals) * scale;
        percent = m.Groups[6].Success;
        return true;
    }
}
