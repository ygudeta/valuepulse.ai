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
    public const string Product = "product", Enterprise = "enterprise", Web = "web", Connectors = "connectors", Decisions = "decisions",
        // a plain model answer with no sources: creative and general requests ("suggest a fun name for our team offsite")
        General = "general";

    /// <summary>Per chat (session id): its saved thread, and the turns the supervisor reads to keep follow-ups on the same route.</summary>
    public sealed class AutoSession
    {
        public string? ThreadId { get; set; }
        public bool HistoryLoaded { get; set; }
        /// <summary>The last question about work in this chat, in full, so "only mine" or "by person" keeps its filters.</summary>
        public string? LastWork { get; set; }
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
        /// <summary>How many data products the person may ask about (the router's choice set); the skip reason depends on it.</summary>
        public int UsableProducts { get; set; }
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
        General => "General knowledge",
        _ => target,
    };

    /// <summary>Decides where the question goes. Never throws: when the model can't be reached it falls back to enterprise search.</summary>
    /// <param name="apps">the person's connected apps ("Gmail (them@x.com)", ...): the connectors agent can read them</param>
    /// <param name="decisions">DecisionIQ scenarios the person can open (one line each): the decisions agent explains them</param>
    /// <param name="canUse">products the person may ask about (their grants / the company default); others are never offered</param>
    /// <param name="allowGeneral">the chat may answer creative / general requests from the model alone (not Work)</param>
    public async Task<Plan> PlanAsync(string question, AutoSession session, CancellationToken ct, IReadOnlyList<string>? apps = null, IReadOnlyList<string>? decisions = null,
        Func<long, Task<bool>>? canUse = null, bool allowGeneral = false)
    {
        var all = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == _user.CompanyId && (p.Status == null || p.Status.ToLower() != "archived"))
            .OrderByDescending(p => p.Kit == "360").ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.Kit, p.Note, p.ChatContext, p.Department })
            .Take(200)
            .ToListAsync(ct);
        var products = await OnlyUsableAsync(all, p => p.Id, canUse, 60);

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
        if (allowGeneral)
            sb.AppendLine("- general: answers from general knowledge alone, with no sources: creative and general requests that need none of the company's data, files or the web (\"suggest a fun name for our team offsite\", \"write a short thank-you note to the team\", \"give me ideas for an icebreaker\", \"how do I structure a good OKR\"). Never for a question about the company's figures, files, people or the outside world now.");
        sb.AppendLine();
        sb.AppendLine("Broadcast (two or three agents) only when one agent can't answer alone, e.g. \"how does our on-time rate compare with the industry average\" = product + web; \"what do we know about customer churn\" = product + enterprise. Otherwise route to exactly one agent.");
        sb.AppendLine("A follow-up (short, uses \"it\", \"that\", \"those\", \"which ones\", \"why\", \"by month\", \"the worst\", ...) keeps the previous route AND the same productId unless it clearly asks about something that product doesn't cover. Keeping the conversation with the same data product matters more than finding a slightly better-named one.");
        sb.AppendLine("Greetings, thanks and questions about PulseIQ itself go to enterprise.");
        sb.AppendLine("decisions only when the question is about an optimised plan, a scenario, a solver run or a what-if; a document called a plan (\"the Q4 fuel savings plan\") is enterprise.");
        sb.AppendLine($"Today is {DateTime.UtcNow:dddd d MMMM yyyy} (UTC). Data products hold the company's recorded (often historical or sample) data, not live events: a question about what is happening now, today or this week in the outside world (\"flight disruptions today across the U.S.\", \"latest news on ...\") needs web, plus the product only as company context.");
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
        sb.AppendLine("Answer with JSON only: {\"targets\": [\"product\"|\"enterprise\"|\"web\"" + (apps?.Count > 0 ? "|\"connectors\"" : "") + (decisions?.Count > 0 ? "|\"decisions\"" : "") + (allowGeneral ? "|\"general\"" : "") + ", ...], \"productId\": <id of the best data product, or null>, \"reason\": \"why, in at most 12 plain words a business user understands\", \"title\": \"a 3-6 word title for this chat\"}");

        var plan = new Plan { UsableProducts = products.Count };
        try
        {
            Task<string> Ask() => _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
            {
                CompanyId = _user.CompanyId,
                UserId = _user.UserId,
                SessionId = "pulseiq-" + Guid.NewGuid().ToString("N")[..12],
                ComponentId = "pulseiq-supervisor",
                ComponentName = "PulseIQ Supervisor",
                TierKey = "tier3",
            }, ct);
            string? raw;
            try { raw = await Ask(); }
            catch (Exception ex) when (ex is not OperationCanceledException && IsTransient(ex))
            {
                // a dropped connection (connection reset, timeout): one quick retry before falling back to search
                _log.LogInformation("PulseIQ supervisor: {Message}; retrying once.", ex.Message);
                await Task.Delay(400, ct);
                raw = await Ask();
            }
            var m = Regex.Match(raw ?? "", @"\{[\s\S]*\}");
            if (m.Success)
            {
                using var doc = JsonDocument.Parse(m.Value);
                var root = doc.RootElement;
                if (root.TryGetProperty("targets", out var targets) && targets.ValueKind == JsonValueKind.Array)
                    foreach (var t in targets.EnumerateArray())
                    {
                        var v = t.GetString()?.Trim().ToLowerInvariant();
                        if ((v == Product || v == Enterprise || v == Web || (v == Connectors && apps?.Count > 0) || (v == Decisions && decisions?.Count > 0) || (v == General && allowGeneral)) && !plan.Targets.Contains(v)) plan.Targets.Add(v);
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
        // the general answer stands alone (it has no sources to combine)
        if (plan.Targets.Contains(General) && plan.Targets.Count > 1) plan.Targets.Remove(General);
        if (plan.Targets.Count == 0) plan.Targets.Add(Enterprise);
        // product answers first, then internal knowledge, then the web
        plan.Targets = plan.Targets.OrderBy(t => t == Decisions ? 0 : t == Product ? 1 : t == Connectors ? 2 : t == Enterprise ? 3 : 4).ToList();
        if (string.IsNullOrWhiteSpace(plan.Title)) plan.Title = Clip(question, 60);
        return plan;
    }

    /// <summary>A network-level failure worth one retry (I/O, HTTP send, socket, timeout), not a bad request.</summary>
    public static bool IsTransient(Exception ex)
    {
        for (var e = (Exception?)ex; e != null; e = e.InnerException)
            if (e is System.IO.IOException or HttpRequestException or System.Net.Sockets.SocketException or TimeoutException
                || e.GetType().Name is "AnthropicIOException" or "AnthropicTimeoutException" or "AnthropicServiceUnavailableException" or "AnthropicInternalServerException")
                return true;
        return false;
    }

    /// <summary>
    /// The products the router may offer: only those the person may ask PulseIQ about (their effective access: General
    /// access, grants, role), checked BEFORE anything is retrieved; the others are never named to the model.
    /// </summary>
    public static async Task<List<T>> OnlyUsableAsync<T>(IEnumerable<T> items, Func<T, long> id, Func<long, Task<bool>>? canUse, int max)
    {
        var list = new List<T>();
        foreach (var p in items)
        {
            if (list.Count >= max) break;
            if (canUse == null || await canUse(id(p))) list.Add(p);
        }
        return list;
    }

    /// <summary>One answer from several agents' answers: what each found, agreements and differences, no new numbers.</summary>
    /// <param name="coverageNote">the product's data doesn't reach the asked period: said first, plainly</param>
    /// <param name="webFirst">the question is about the outside world now: lead with the web's facts</param>
    public async Task<string?> SynthesizeAsync(string question, IReadOnlyList<(string Label, string Text)> answers, CancellationToken ct,
        string? coverageNote = null, bool webFirst = false) =>
        (await SynthesizeWithTitleAsync(question, answers, ct, coverageNote, webFirst)).Body;

    /// <summary>
    /// <see cref="SynthesizeAsync"/> plus a headline for the whole combined answer (from the question and the synthesis,
    /// never a single source's chart title), so a web-first answer doesn't open with the product's headline.
    /// </summary>
    public async Task<(string? Title, string? Body)> SynthesizeWithTitleAsync(string question, IReadOnlyList<(string Label, string Text)> answers, CancellationToken ct,
        string? coverageNote = null, bool webFirst = false)
    {
        var usable = answers.Where(a => !string.IsNullOrWhiteSpace(a.Text)).ToList();
        if (usable.Count == 0) return (null, null);
        var sb = new StringBuilder();
        sb.AppendLine("Several sources answered the user's question. Their own answers are shown above in sections; write the closing \"Putting it together\" part in markdown for a business user.");
        sb.AppendLine("Rules: lead with the direct answer; use only facts and numbers that appear below (never invent or recompute beyond simple comparisons); say which source each key fact comes from in brackets, e.g. [US Airline Operations 360] or [Web]; keep the company's own figures and the web's facts apart (never blend them into one number); name any conflict between sources and say which source you rely on for what (e.g. the web for what is happening now, company data for your own operations); say when a source found nothing; 80-180 words; short paragraphs or bullets; no headings.");
        if (!string.IsNullOrWhiteSpace(coverageNote))
            sb.AppendLine($"Data coverage (say this plainly in your first sentence, before any company figure): {coverageNote} Never present the company figures as today's. This applies to every company source (data products, dashboards, KPIs, reports, files): they read the same recorded data, so never suggest one of them for live, current or up-to-date figures.");
        sb.AppendLine("Never suggest querying, exploring or requesting figures from a data product a source says the person can't access.");
        // a source's own plumbing ("Enterprise search says no flight operations results were provided") isn't a conflict
        sb.AppendLine("Never describe a source's internal inputs or workings (what it was or wasn't given, provided, passed or shown, its search results, prompts or tools), and never call that a conflict: a conflict is only two sources giving different facts about the business or the world. A source that found nothing is just \"found nothing on this\".");
        sb.AppendLine("When the company data gives the company's own figure and the web gives an outside benchmark for the same measure, COMPARE them directly in the first sentence: both numbers, the benchmark's period and source, which is higher and by how many percentage points or units. A slightly different definition (e.g. 14 vs 15 minutes) is a caveat to mention, not a reason to refuse the comparison; never say the comparison can't be made because the company data itself has no benchmark (the web supplied it). Only when no source gives a comparable outside figure, say so.");
        sb.AppendLine("The reader is the company's own staff: no consumer advice (never \"check your airline app\", \"before you travel\", \"contact your airline\"); suggest what the company could look at or do instead.");
        sb.AppendLine("Cite each key fact with its source label in square brackets exactly as given in the section headers' last part, e.g. [Acme Air Operations 360], [Web] or [Enterprise search]; one bracket per source, never a URL.");
        if (webFirst)
            sb.AppendLine("The question is about the outside world right now: lead with what the web found (with its dates), then what the company data adds as context.");
        sb.AppendLine("Start with one line \"TITLE: <a 3-8 word headline for the whole answer, from the question>\", then the markdown.");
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
            return SplitTitle(raw);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "PulseIQ synthesis failed; showing each source's answer.");
            return (null, null);
        }
    }

    /// <summary>"TITLE: Flight disruptions today\n..." → ("Flight disruptions today", the rest). Without the line: (null, all).</summary>
    public static (string? Title, string? Body) SplitTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, null);
        var text = raw.Trim();
        var m = Regex.Match(text, @"^\s*(?:\*\*)?title(?:\*\*)?\s*:\s*(.+?)\s*(?:\r?\n|$)", RegexOptions.IgnoreCase);
        if (!m.Success) return (null, text);
        var title = m.Groups[1].Value.Trim().Trim('*', '#', '"').Trim();
        var body = text[(m.Index + m.Length)..].Trim();
        return (title.Length == 0 ? null : Clip(title, 90), body.Length == 0 ? null : body);
    }

    /// <summary>
    /// A follow-up as a standalone question for the web and enterprise search ("and what about Denver?" → "flight
    /// disruptions today in Denver"), from the earlier QUESTIONS only. The original when it isn't a follow-up or the
    /// model can't help.
    /// </summary>
    public async Task<string> StandaloneAsync(string question, IReadOnlyList<string> earlierQuestions, CancellationToken ct)
    {
        if (earlierQuestions.Count == 0) return question;
        try
        {
            var raw = await _ai.GetChatCompletionAsync(PulseFanOut.StandalonePrompt(question, earlierQuestions), new AiModelRequestContext
            {
                CompanyId = _user.CompanyId,
                UserId = _user.UserId,
                SessionId = "pulseiq-" + Guid.NewGuid().ToString("N")[..12],
                ComponentId = "pulseiq-supervisor",
                ComponentName = "PulseIQ Supervisor",
                TierKey = "tier3",
            }, ct);
            return PulseFanOut.CleanStandalone(raw, question, earlierQuestions);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "PulseIQ could not rewrite the follow-up; searching with it as asked.");
            return question;
        }
    }

    /// <summary>
    /// The web's own question for a company question ("Is our on-time rate better than the U.S. average?" → "U.S.
    /// airline on-time arrival rate, latest month (BTS)"): the outside part only, no company pronouns or figures.
    /// The question with its pronouns taken out when the model can't help.
    /// </summary>
    public async Task<string> WebQuestionAsync(string question, string? domain, CancellationToken ct)
    {
        if (!PulseFanOut.NeedsWebRewrite(question)) return question;
        try
        {
            var raw = await _ai.GetChatCompletionAsync(PulseFanOut.WebQuestionPrompt(question, domain, DateTime.UtcNow), new AiModelRequestContext
            {
                CompanyId = _user.CompanyId,
                UserId = _user.UserId,
                SessionId = "pulseiq-" + Guid.NewGuid().ToString("N")[..12],
                ComponentId = "pulseiq-supervisor",
                ComponentName = "PulseIQ Supervisor",
                TierKey = "tier3",
            }, ct);
            return PulseFanOut.CleanWebQuestion(raw, question);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "PulseIQ could not write the web question; searching without the company's words.");
            return PulseFanOut.StripCompany(question);
        }
    }

    /// <summary>A creative / general request answered by the model alone (no company data, files or web).</summary>
    public async Task<string?> GeneralAnswerAsync(string question, IReadOnlyList<string> earlierQuestions, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are PulseIQ, a friendly assistant at work. Answer the request below directly from general knowledge, in markdown for a business user.");
        sb.AppendLine("It is a creative or general request: no company data, files or web search were used, so don't cite sources and don't mention searching. Be concise: for names, ideas or options give 5-8 short ones as a list, each with a few words on why; for a draft, write it; otherwise at most 150 words. No preamble.");
        if (earlierQuestions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Earlier in this chat:");
            foreach (var q in earlierQuestions.TakeLast(3)) sb.AppendLine($"- {Clip(q, 200)}");
        }
        sb.AppendLine();
        sb.AppendLine($"Request: {Clip(question, 2000)}");
        try
        {
            var raw = await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
            {
                CompanyId = _user.CompanyId,
                UserId = _user.UserId,
                SessionId = "pulseiq-" + Guid.NewGuid().ToString("N")[..12],
                ComponentId = "pulseiq-general",
                ComponentName = "PulseIQ General Answer",
                TierKey = "tier2",
            }, ct);
            return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "PulseIQ general answer failed.");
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
