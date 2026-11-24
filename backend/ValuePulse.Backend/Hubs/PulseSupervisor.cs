using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// PulseIQ's supervisor (Auto mode on the PulseIQ page). One cheap model call reads the question, the recent turns and
/// the company's data products, then either routes the question to one agent (a data product's analyst, enterprise
/// search or web search) or broadcasts it to several when the answer needs more than one, e.g. an internal KPI
/// compared with an industry benchmark. A broadcast's answers are merged by <see cref="SynthesizeAsync"/>.
/// </summary>
public sealed class PulseSupervisor
{
    public const string Product = "product", Enterprise = "enterprise", Web = "web", Connectors = "connectors", Decisions = "decisions";

    /// <summary>Per chat (session id): its saved thread, and the turns the supervisor reads to keep follow-ups on the same route.</summary>
    public sealed class AutoSession
    {
        public string? ThreadId { get; set; }
        public bool HistoryLoaded { get; set; }
        public List<(string Question, string Route)> Turns { get; } = new();
        public DateTime Touched { get; set; } = DateTime.UtcNow;
    }

    public sealed class Plan
    {
        public List<string> Targets { get; set; } = new();
        public long? ProductId { get; set; }
        public string? ProductName { get; set; }
        public string? Reason { get; set; }
        public string? Title { get; set; }
        public bool Broadcast => Targets.Count > 1;
    }

    private static readonly ConcurrentDictionary<string, AutoSession> Sessions = new();

    private readonly OpenAIService _ai;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly ILogger<PulseSupervisor> _log;

    public PulseSupervisor(OpenAIService ai, AppDbContext db, ICurrentUserContext user, ILogger<PulseSupervisor> log)
    {
        _ai = ai; _db = db; _user = user; _log = log;
    }

    public static AutoSession SessionFor(string sessionId)
    {
        // chats left open for a day are dropped (the thread itself is saved)
        if (Sessions.Count > 2000)
            foreach (var old in Sessions.Where(s => s.Value.Touched < DateTime.UtcNow.AddDays(-1)).Select(s => s.Key).ToList())
                Sessions.TryRemove(old, out _);
        var s = Sessions.GetOrAdd(sessionId ?? Guid.NewGuid().ToString("N"), _ => new AutoSession());
        s.Touched = DateTime.UtcNow;
        return s;
    }

    /// <summary>a route as the supervisor reads it in the chat history (with the product's id, so follow-ups stay on it)</summary>
    public static string HistoryRoute(IEnumerable<string> targets, string? productId, string? productName) =>
        string.Join(" + ", targets.Select(t => t == Product ? $"product (productId {productId}, {productName})" : t));

    public static string Label(string target, string? productName = null) => target switch
    {
        Product => string.IsNullOrWhiteSpace(productName) ? "Data product" : productName!,
        Enterprise => "Enterprise search",
        Web => "Web",
        Connectors => "Your apps",
        Decisions => "DecisionIQ",
        _ => target,
    };

    /// <summary>Decides where the question goes. Never throws: when the model can't be reached it falls back to enterprise search.</summary>
    /// <param name="apps">the person's connected apps ("Gmail (them@x.com)", ...): the connectors agent can read them</param>
    /// <param name="decisions">DecisionIQ scenarios the person can open (one line each): the decisions agent explains them</param>
    /// <param name="canUse">products the person may ask about (their grants / the company default); others are never offered</param>
    public async Task<Plan> PlanAsync(string question, AutoSession session, CancellationToken ct, IReadOnlyList<string>? apps = null, IReadOnlyList<string>? decisions = null,
        Func<long, Task<bool>>? canUse = null)
    {
        var all = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == _user.CompanyId && (p.Status == null || p.Status.ToLower() != "archived"))
            .OrderByDescending(p => p.Kit == "360").ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.Kit, p.Note, p.ChatContext, p.Department })
            .Take(200)
            .ToListAsync(ct);
        var products = all.Take(0).ToList();
        foreach (var p in all)
        {
            if (products.Count >= 60) break;
            if (canUse == null || await canUse(p.Id)) products.Add(p);
        }

        var sb = new StringBuilder();
        sb.AppendLine("You are the supervisor of PulseIQ, a company's AI analyst. Decide which agents answer the user's question.");
        sb.AppendLine();
        sb.AppendLine("Agents:");
        sb.AppendLine("- product: a data product's analyst. Writes SQL over the product's governed tables and answers with numbers, trends, rankings, breakdowns and charts. Use it for any question about the company's own metrics, KPIs, operations, customers, sales, finance or performance that one of the products below covers.");
        sb.AppendLine("- enterprise: searches the company's catalog and knowledge (data products, dashboards, tables, columns, glossary terms, KPI definitions, documents, owners) AND the person's WorkIQ files (documents, spreadsheets, decks and PDFs they own or that were shared with them, including inside shared folders). Use it to FIND things or explain what an internal asset, file or term means, e.g. \"which dashboard shows churn\", \"who owns the flight table\", \"what does on-time mean\", \"tell me about the Fleet review file\".");
        sb.AppendLine("- web: searches the public internet. Use it for news, competitors, markets, regulations, industry benchmarks, public facts and anything outside the company.");
        if (apps?.Count > 0)
            sb.AppendLine($"- connectors: reads the person's OWN connected apps: {string.Join(", ", apps)}. Use it for questions about their email, inbox, messages, files and documents in those apps (a question about a named file or document goes to enterprise AND connectors, since it may live in WorkIQ or in their apps), meetings and calendar, tickets, issues or pages there (\"what did Abel send me about the budget\", \"what meetings do I have tomorrow\", \"find the Q3 deck in my Drive\"). ALSO add it to a broadcast whenever the question is about a person, customer, partner, deal, project or topic that their email or files may mention (\"what's going on with Delta?\", \"anything new on the budget?\", \"what do we know about SkyWest?\"), so nothing they already have is missed.");
        if (decisions?.Count > 0)
            sb.AppendLine($"- decisions: DecisionIQ, the company's optimisation scenarios and their solver runs ({string.Join("; ", decisions.Take(12))}). Use it for questions about an optimised PLAN or schedule: what a scenario/run saved vs the baseline, which decision rules or limits bound, why someone/something was planned a certain way in the optimized roster or recovery plan, where a plan was published, and what-ifs (\"what if demand rises 10%\", \"rerun with 12h rest\"). Not for plain historical metrics (that is product).");
        sb.AppendLine();
        sb.AppendLine("Broadcast (two or three agents) only when one agent can't answer alone, e.g. \"how does our on-time rate compare with the industry average\" = product + web; \"what do we know about customer churn\" = product + enterprise. Otherwise route to exactly one agent.");
        sb.AppendLine("A follow-up (short, uses \"it\", \"that\", \"those\", \"which ones\", \"why\", \"by month\", \"the worst\", ...) keeps the previous route AND the same productId unless it clearly asks about something that product doesn't cover. Keeping the conversation with the same data product matters more than finding a slightly better-named one.");
        sb.AppendLine("Greetings, thanks and questions about PulseIQ itself go to enterprise.");
        sb.AppendLine();
        sb.AppendLine("Data products (id | name | kind | department | what it covers):");
        if (products.Count == 0) sb.AppendLine("(none: never choose product)");
        foreach (var p in products)
        {
            var about = string.Join(" ", new[] { p.ChatContext, p.Note }.Where(t => !string.IsNullOrWhiteSpace(t)));
            about = Regex.Replace(about, @"\s+", " ").Trim();
            if (about.Length > 220) about = about[..220] + "…";
            sb.AppendLine($"{p.Id} | {p.Name} | {(p.Kit == "360" ? "360 (spans several datasets)" : "single dataset")} | {p.Department} | {about}");
        }
        if (session.Turns.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Earlier in this chat:");
            foreach (var t in session.Turns.TakeLast(4))
                sb.AppendLine($"- \"{Clip(t.Question, 200)}\" → {t.Route}");
        }
        sb.AppendLine();
        sb.AppendLine($"Question: {Clip(question, 2000)}");
        sb.AppendLine();
        sb.AppendLine("Answer with JSON only: {\"targets\": [\"product\"|\"enterprise\"|\"web\"" + (apps?.Count > 0 ? "|\"connectors\"" : "") + (decisions?.Count > 0 ? "|\"decisions\"" : "") + ", ...], \"productId\": <id of the best data product, or null>, \"reason\": \"why, in at most 12 plain words a business user understands\", \"title\": \"a 3-6 word title for this chat\"}");

        var plan = new Plan();
        try
        {
            var raw = await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
            {
                CompanyId = _user.CompanyId,
                UserId = _user.UserId,
                SessionId = "pulseiq-" + Guid.NewGuid().ToString("N")[..12],
                ComponentId = "pulseiq-supervisor",
                ComponentName = "PulseIQ Supervisor",
                TierKey = "tier3",
            }, ct);
            var m = Regex.Match(raw ?? "", @"\{[\s\S]*\}");
            if (m.Success)
            {
                using var doc = JsonDocument.Parse(m.Value);
                var root = doc.RootElement;
                if (root.TryGetProperty("targets", out var targets) && targets.ValueKind == JsonValueKind.Array)
                    foreach (var t in targets.EnumerateArray())
                    {
                        var v = t.GetString()?.Trim().ToLowerInvariant();
                        if ((v == Product || v == Enterprise || v == Web || (v == Connectors && apps?.Count > 0) || (v == Decisions && decisions?.Count > 0)) && !plan.Targets.Contains(v)) plan.Targets.Add(v);
                    }
                if (root.TryGetProperty("productId", out var pid))
                {
                    if (pid.ValueKind == JsonValueKind.Number && pid.TryGetInt64(out var id)) plan.ProductId = id;
                    else if (pid.ValueKind == JsonValueKind.String && long.TryParse(pid.GetString(), out var sid)) plan.ProductId = sid;
                }
                plan.Reason = root.TryGetProperty("reason", out var r) ? r.GetString() : null;
                plan.Title = root.TryGetProperty("title", out var ti) ? ti.GetString() : null;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "PulseIQ supervisor could not plan; using enterprise search.");
        }

        // a product route needs a product the company has
        var chosen = plan.ProductId is long cid ? products.FirstOrDefault(p => p.Id == cid) : null;
        if (plan.Targets.Contains(Product) && chosen == null)
        {
            plan.Targets.Remove(Product);
            plan.ProductId = null;
        }
        plan.ProductName = chosen?.Name;
        if (!plan.Targets.Contains(Product)) plan.ProductId = null;
        if (plan.Targets.Count == 0) plan.Targets.Add(Enterprise);
        // product answers first, then internal knowledge, then the web
        plan.Targets = plan.Targets.OrderBy(t => t == Decisions ? 0 : t == Product ? 1 : t == Connectors ? 2 : t == Enterprise ? 3 : 4).ToList();
        if (string.IsNullOrWhiteSpace(plan.Title)) plan.Title = Clip(question, 60);
        return plan;
    }

    /// <summary>One answer from several agents' answers: what each found, agreements and differences, no new numbers.</summary>
    public async Task<string?> SynthesizeAsync(string question, IReadOnlyList<(string Label, string Text)> answers, CancellationToken ct)
    {
        var usable = answers.Where(a => !string.IsNullOrWhiteSpace(a.Text)).ToList();
        if (usable.Count == 0) return null;
        var sb = new StringBuilder();
        sb.AppendLine("Several agents answered the user's question from different sources. Write ONE answer in markdown for a business user.");
        sb.AppendLine("Rules: lead with the direct answer; use only facts and numbers that appear below (never invent or recompute beyond simple comparisons); say which source each key fact comes from in brackets, e.g. [Airline 360] or [Web]; point out when sources disagree or one found nothing; 80-180 words; short paragraphs or bullets; no headings.");
        sb.AppendLine();
        sb.AppendLine($"Question: {Clip(question, 2000)}");
        foreach (var a in usable)
        {
            sb.AppendLine();
            sb.AppendLine($"=== {a.Label} ===");
            sb.AppendLine(Clip(a.Text, 7000));
        }
        try
        {
            var raw = await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
            {
                CompanyId = _user.CompanyId,
                UserId = _user.UserId,
                SessionId = "pulseiq-" + Guid.NewGuid().ToString("N")[..12],
                ComponentId = "pulseiq-synthesis",
                ComponentName = "PulseIQ Answer Synthesis",
                TierKey = "tier2",
            }, ct);
            return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "PulseIQ synthesis failed; showing each source's answer.");
            return null;
        }
    }

    /// <summary>The readable text of an answer's chunks (markdown and html as text, other chunks as compact JSON).</summary>
    public static string TextOf(IEnumerable<FormatCompoundBaseDto>? chunks)
    {
        if (chunks == null) return "";
        var sb = new StringBuilder();
        foreach (var c in chunks)
        {
            switch (c)
            {
                case FormatMarkdownDto md: sb.AppendLine(md.Data); break;
                case FormatHtmlDto html: sb.AppendLine(Regex.Replace(html.Data ?? "", "<[^>]+>", " ")); break;
                default:
                    try { sb.AppendLine(Clip(JsonSerializer.Serialize<object>(c), 2500)); } catch { /* skip */ }
                    break;
            }
            if (sb.Length > 9000) break;
        }
        return Regex.Replace(sb.ToString(), @"[ \t]+", " ").Trim();
    }

    public static string Clip(string? s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s[..n] + "…";
}
