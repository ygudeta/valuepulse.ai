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
}

/// <summary>Plans by id, owner only. In memory: a plan only matters for the run the person is about to start.</summary>
public sealed class DeepResearchStore
{
    private readonly ConcurrentDictionary<string, ResearchPlanState> _plans = new();

    public ResearchPlanState Add(ResearchPlanState plan)
    {
        foreach (var old in _plans.Where(p => DateTime.UtcNow - p.Value.Created > TimeSpan.FromHours(12)).Select(p => p.Key).ToList())
            _plans.TryRemove(old, out _);
        _plans[plan.Id] = plan;
        return plan;
    }

    /// <summary>The plan, only for the person it was made for.</summary>
    public ResearchPlanState? Get(string id, long userId) =>
        _plans.TryGetValue(id ?? "", out var p) && p.UserId == userId ? p : null;

    /// <summary>The newest approved plan of this chat session that has not started; marks it running.</summary>
    public ResearchPlanState? TakeApproved(long userId, string sessionId)
    {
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

    /// <summary>Is this one source usable by the person? Files and the web always are (the files search filters itself).</summary>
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
    /// cell, or to a total, average, minimum, maximum or row count of a column?
    /// </summary>
    public static bool Traceable(string value, IReadOnlyList<IReadOnlyList<object?>> rows, string? warehouseFigures = null)
    {
        if (!TryParse(value, out var shown, out var tolerance, out var percent)) return false;
        var extra = System.Text.RegularExpressions.Regex.Matches(warehouseFigures ?? "", @"-?\d[\d,]*(?:\.\d+)?")
            .Select(m => double.TryParse(m.Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN)
            .Where(d => !double.IsNaN(d));
        foreach (var candidate in Candidates(rows).Concat(extra))
        {
            if (Math.Abs(candidate - shown) <= tolerance) return true;
            if (percent && Math.Abs(candidate * 100 - shown) <= tolerance) return true;
        }
        return false;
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
