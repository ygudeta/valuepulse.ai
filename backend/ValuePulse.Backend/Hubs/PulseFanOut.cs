using System.Globalization;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// PulseIQ's fan-out (Auto mode): after the supervisor names its candidates, every plausibly relevant source is asked
/// in parallel (the company's data, its files and knowledge incl. the wiki, the web, the person's apps) and a cheap,
/// deterministic gate skips the clearly irrelevant ones with a reason. It is also time-aware: a question about now
/// ("today", "right now", "this week", "live") is checked against how far the data product's data reaches, so sample
/// or stale data is never presented as today's; the web answers the current part and the product is company context.
/// Pure logic (no I/O) so the decisions are unit-tested.
/// </summary>
public static class PulseFanOut
{
    // sections of one answer, in reading order
    public const string DataSection = "data", KnowledgeSection = "knowledge", WebSection = "web";

    /// <summary>What the question's wording says about time and scope.</summary>
    public sealed record Signals(bool TimeBound, bool RealWorld, bool CompanyScoped, bool SmallTalk, bool KnowledgeCue, bool AppsCue, bool WebCue, bool Creative = false);

    /// <summary>How far a data product's data reaches (latest value of its main date column); Until null = unknown.</summary>
    public sealed class Coverage
    {
        public DateTime? Until { get; set; }
        /// <summary>The first recorded day, when known (profile min or a MIN query).</summary>
        public DateTime? From { get; set; }
        public string? Column { get; set; }
        public string? Table { get; set; }
    }

    public sealed class Decision
    {
        /// <summary>Sources to ask, in section order.</summary>
        public List<string> Targets { get; set; } = new();
        /// <summary>Sources not asked, each with a plain reason (shown as a chip; clicking it asks that source).</summary>
        public List<(string Target, string Reason)> Skipped { get; set; } = new();
        /// <summary>The question is about the outside world now: the web section comes first.</summary>
        public bool WebFirst { get; set; }
        /// <summary>The question asks about a period the product's data doesn't cover.</summary>
        public bool OutOfCoverage { get; set; }
    }

    private static readonly Regex TimeWords = new(
        @"\b(today|tonight|now|right now|at the moment|currently|current|this (morning|afternoon|evening|week|weekend|month)|latest news|breaking|live|real[- ]?time|as of now|so far today|happening|ongoing|yesterday)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex RealWorldWords = new(
        @"\b(across (the )?(u\.?s\.?a?\.?|united states|us|country|nation|world|europe|industry|globe)|nation\s?wide|country\s?wide|world\s?wide|globally|industry[- ]wide|in the (u\.?s\.?|united states|news|industry|market)|news|faa|government|weather|storm|hurricane|blizzard|competitors?|market|benchmark|industry average|public)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex CompanyWords = new(
        @"\b(our|ours|we|we're|my|mine|us(?!\.)|company'?s|internal|in (the|our) data|data product|dataset|this product)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex SmallTalkWords = new(
        @"^\s*(hi|hello|hey|thanks|thank you|thx|good (morning|afternoon|evening)|what can you do|who are you|help)\b[\s!.?]*$",
        RegexOptions.IgnoreCase);

    private static readonly Regex KnowledgeWords = new(
        @"\b(policy|policies|procedure|playbook|process|guideline|handbook|wiki|document|doc|docs|file|files|report|deck|slides|memo|notes|minutes|plan|strategy|definition|define|what does .+ mean|who owns|owner|dashboard|kpi|glossary|sop|runbook|contract|agreement|lease|leases)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex AppsWords = new(
        @"\b(email|emails|e-mail|inbox|mail|sent me|meeting|meetings|calendar|schedule|invite|slack|teams|message|messages|drive|onedrive|sharepoint|ticket|tickets|jira|thread)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex WebWords = new(
        @"\b(news|latest|benchmark|industry|competitor|competitors|market|regulation|regulations|law|public|internet|web|online|google|search the web|compare (with|to) (the )?(industry|market|average))\b",
        RegexOptions.IgnoreCase);

    // a creative or general request the model answers itself ("suggest a fun name for our team offsite")
    private static readonly Regex CreativeWords = new(
        @"^\s*(please\s+|can you\s+|could you\s+)?(suggest|brainstorm|come up with|think (of|up)|write( me)?|draft|compose|make up|invent|rephrase|reword|translate|summari[sz]e this|tell me a (joke|story)|give me (some |a few |\d+ )?(ideas|names|suggestions|tips|options|a name|a slogan|a tagline|a title)|help me (write|name|come up|think|brainstorm|word))\b",
        RegexOptions.IgnoreCase);

    // words that mean the company's recorded figures (then it is a data question, not a creative one)
    private static readonly Regex DataWords = new(
        @"\b(how many|how much|count|total|average|rate|percent|percentage|share|trend|revenue|sales|cost|flights?|cancell?ations?|cancell?ed|delays?|delayed|bookings?|passengers?|customers?|orders?|kpi|metric|by (month|week|day|airport|route|region))\b",
        RegexOptions.IgnoreCase);

    public static Signals Read(string? question)
    {
        var q = question ?? "";
        // "us" in "across the U.S." is the country, not the company
        var company = CompanyWords.IsMatch(Regex.Replace(q, @"\bu\.?s\.?a?\b\.?", " ", RegexOptions.IgnoreCase).Replace("U.S.", " "));
        return new Signals(
            TimeBound: TimeWords.IsMatch(q),
            RealWorld: RealWorldWords.IsMatch(q),
            CompanyScoped: company,
            SmallTalk: SmallTalkWords.IsMatch(q),
            KnowledgeCue: KnowledgeWords.IsMatch(q),
            AppsCue: AppsWords.IsMatch(q),
            WebCue: WebWords.IsMatch(q),
            Creative: CreativeWords.IsMatch(q) && !DataWords.IsMatch(q));
    }

    /// <summary>
    /// A creative / general request (a name, a slogan, a draft, ideas) that needs none of the company's data, files or
    /// the web: the model answers it plainly, with no sources (never "Nothing in the data products ... matches").
    /// </summary>
    public static bool IsGeneral(string? question)
    {
        var s = Read(question);
        return s.Creative && !s.KnowledgeCue && !s.AppsCue && !s.WebCue && !s.TimeBound && !s.RealWorld;
    }

    // what makes a question a DecisionIQ one: an optimised plan, a scenario, a solver run, a what-if
    private static readonly Regex DecisionWords = new(
        @"\b(optimi[sz]\w*|optimal|scenarios?|what[- ]ifs?|solver|decisioniq|re-?run|rerun|baseline|binding|constraints?|recovery plan|roster\w*|mip|infeasible|feasible)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex PlanWords = new(@"\b(plan|plans|planned|planning|assign\w*|schedul\w*|why was|why were|why did)\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// DecisionIQ answers only questions about an optimised plan, a scenario or a what-if. In a broadcast it needs one of
    /// those words ("the Q4 fuel savings plan" is a document, not a solver run); as the only source a plain plan /
    /// schedule question is enough (the supervisor chose it on purpose).
    /// </summary>
    public static bool WantsDecisions(string? question, bool only)
    {
        var q = question ?? "";
        return DecisionWords.IsMatch(q) || (only && PlanWords.IsMatch(q));
    }

    /// <summary>
    /// The data product a data question is really about, when the person can't use it: the inaccessible product whose
    /// name and description share the most of the question's words (at least two), and more than any product they can
    /// use. Null when a usable product fits as well, or nothing fits.
    /// </summary>
    public static long? BestLockedProduct(string? question, IEnumerable<(long Id, string Text)> usable, IEnumerable<(long Id, string Text)> locked)
    {
        if (Terms(question).Count == 0) return null;
        var bestUsable = usable.Select(u => MatchScore(question, u.Text)).DefaultIfEmpty(0).Max();
        var best = locked.Select(l => (l.Id, S: MatchScore(question, l.Text))).OrderByDescending(x => x.S).FirstOrDefault();
        return best.S >= 2 && best.S > bestUsable ? best.Id : null;
    }

    // the question's topic words, compared by their first five letters ("cancellations" ~ "cancelled")
    private static List<string> Terms(string? question) =>
        ValuePulse.Backend.API.Service.InternalSearchService.SearchTerms(question)
            .Where(t => t.Length >= 4 && !Regex.IsMatch(t, @"^(most|least|which|many|much|best|worst|highest|lowest|more|less|than|over|last|next|year|month|week|does|what|when|where|about|show|tell)$"))
            .Select(t => t[..Math.Min(5, t.Length)]).Distinct().ToList();

    /// <summary>How many of the question's topic words a text contains (by their first five letters).</summary>
    public static int MatchScore(string? question, string? text)
    {
        var terms = Terms(question);
        if (terms.Count == 0) return 0;
        var words = Regex.Split((text ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length >= 4).Select(w => w[..Math.Min(5, w.Length)]).ToHashSet();
        return terms.Count(words.Contains);
    }

    /// <summary>The score a data product needs to count as what the question is about: two topic words (one when it has only one).</summary>
    public static int MinMatch(string? question) => Math.Max(1, Math.Min(2, Terms(question).Count));

    // ------------------------------------------------------------ follow-ups for the web and search

    /// <summary>
    /// The prompt that turns a follow-up ("and what about Denver?") into a standalone question from the earlier
    /// QUESTIONS only (never an answer, so no company figure reaches the web).
    /// </summary>
    public static string StandalonePrompt(string question, IReadOnlyList<string> earlierQuestions)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Rewrite the user's follow-up as ONE standalone question that makes sense on its own, using the earlier questions of the chat for what it refers to (the topic, place, period).");
        sb.AppendLine("Rules: keep the follow-up's own intent and wording where possible; take only the topic, place, time or entity from the earlier questions; add no numbers, names or facts that aren't in the questions below; at most 30 words; return the question only, no quotes, no explanation.");
        sb.AppendLine();
        sb.AppendLine("Earlier questions (oldest first):");
        foreach (var q in earlierQuestions.TakeLast(4)) sb.AppendLine($"- {PulseSupervisor.Clip(q, 300)}");
        sb.AppendLine();
        sb.AppendLine($"Follow-up: {PulseSupervisor.Clip(question, 500)}");
        return sb.ToString();
    }

    /// <summary>
    /// The model's standalone question, or the original when it isn't usable: empty, too long, or holding a number that
    /// none of the person's questions had (a figure must never travel to the web).
    /// </summary>
    public static string CleanStandalone(string? rewritten, string question, IReadOnlyList<string> earlierQuestions)
    {
        var r = Regex.Replace((rewritten ?? "").Trim().Trim('"', '\'', '`'), @"^(standalone question|question)\s*:\s*", "", RegexOptions.IgnoreCase).Trim();
        r = r.Split('\n')[0].Trim();
        if (r.Length < 3 || r.Length > 300) return question;
        var known = string.Join(" ", earlierQuestions.Append(question));
        foreach (Match m in Regex.Matches(r, @"\d+(?:[.,]\d+)*"))
            if (!known.Contains(m.Value)) return question;
        return r;
    }

    // ------------------------------------------------------------ source pills in "Putting it together"

    /// <summary>
    /// The synthesis cites sources as "[Acme Air Operations 360]" / "[Web]". Each known label becomes a markdown link
    /// to the answer's section, "[Web](#source=web)", that the chat renders as a source pill (clicking it scrolls to
    /// that section); unknown brackets and real links stay as they are. Adjacent duplicates collapse to one.
    /// </summary>
    public static string SourcePills(string? markdown, IReadOnlyDictionary<string, string> labelToTarget)
    {
        if (string.IsNullOrEmpty(markdown) || labelToTarget.Count == 0) return markdown ?? "";
        var map = labelToTarget.Where(kv => !string.IsNullOrWhiteSpace(kv.Key))
            .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        // the generic words the model also uses for a source
        foreach (var (alias, target) in new[] { ("Web", PulseSupervisor.Web), ("The web", PulseSupervisor.Web), ("Enterprise search", PulseSupervisor.Enterprise), ("Files & knowledge", PulseSupervisor.Enterprise), ("Your data", PulseSupervisor.Product) })
            if (labelToTarget.Values.Contains(target)) map.TryAdd(alias, target);
        var outText = Regex.Replace(markdown, @"\[([^\[\]\n]{1,80})\](?!\()", m =>
        {
            var label = m.Groups[1].Value.Trim();
            // "Your data · X" headers may be echoed whole
            var key = map.ContainsKey(label) ? label : label.Contains('·') ? label.Split('·').Last().Trim() : label;
            return map.TryGetValue(key, out var t) ? $"[{label}](#source={t})" : m.Value;
        });
        return Regex.Replace(outText, @"(\[[^\]]+\]\(#source=\w+\))(\s*\1)+", "$1");
    }

    /// <summary>What a data product's analyst is told when the web is asked too (outside benchmarks are the web's part).</summary>
    /// <summary>For a question about now when the product's data stops before today.</summary>
    public const string ProductNoteOutOfCoverage = "The data doesn't reach today: don't filter to today's or the current date, and don't pick only the latest recorded day either. Use all dates in the data unless the question names a date (break it down by date, or for the place or item the question names, across all dates), and never call a recorded day \"today\".";

    /// <summary>
    /// <see cref="ProductNoteOutOfCoverage"/> with the data's own range ("Sep 1–7, 2026"), so a follow-up such as "and what
    /// about Denver?" is answered for the whole period, not just the last recorded day.
    /// </summary>
    public static string ProductNoteOutOfCoverageFor(Coverage? c)
    {
        if (c?.Until is not DateTime u) return ProductNoteOutOfCoverage;
        var range = CoverageRange(c.From, u);
        return $"The data doesn't reach today: it covers {range}. Don't filter to today's or the current date, and don't pick only the latest recorded day either. Use all dates in the data, {range}, unless the question names a date (break it down by date, or for the place or item the question names, across all dates), and never call a recorded day \"today\".";
    }

    /// <summary>"Sep 1–7, 2026", "Aug 28 – Sep 7, 2026", "Dec 1, 2025 – Jan 5, 2026", or "up to Sep 7, 2026" without a start.</summary>
    public static string CoverageRange(DateTime? from, DateTime until)
    {
        var ci = CultureInfo.InvariantCulture;
        if (from is not DateTime f || f.Date > until.Date) return $"up to {until.ToString("MMM d, yyyy", ci)}";
        if (f.Date == until.Date) return until.ToString("MMM d, yyyy", ci);
        if (f.Year != until.Year) return $"{f.ToString("MMM d, yyyy", ci)} – {until.ToString("MMM d, yyyy", ci)}";
        if (f.Month != until.Month) return $"{f.ToString("MMM d", ci)} – {until.ToString("MMM d, yyyy", ci)}";
        return $"{f.ToString("MMM d", ci)}–{until.Day}, {until.Year}";
    }

    public const string ProductNoteWithWeb = "A separate web search supplies outside benchmarks and industry figures for this question: answer with the company's own figures only, and don't say the data has no benchmark or can't make the comparison.";

    // ------------------------------------------------------------ the web's own question

    // the company's own words: "our", "we", "my" (not "U.S."); the web must never read them as a riddle ("which company is 'our'?")
    private static readonly Regex CompanyPronouns = new(@"\b(our|ours|we|we're|we've|my|mine|us(?!\.)|ourselves)\b", RegexOptions.IgnoreCase);

    /// <summary>The question speaks for the company ("Is OUR on-time rate better than the U.S. average?"): the web gets a public question instead.</summary>
    public static bool NeedsWebRewrite(string? question) => CompanyPronouns.IsMatch(Regex.Replace(question ?? "", @"\bu\.?s\.?a?\b\.?", " ", RegexOptions.IgnoreCase));

    /// <summary>
    /// The prompt that turns a company question into the public question the web answers: the outside benchmark or
    /// fact it needs, with no company pronouns and no company figures ("Is our on-time rate better than the U.S.
    /// average?" → "U.S. airline on-time arrival rate, latest month (BTS)").
    /// </summary>
    public static string WebQuestionPrompt(string question, string? domain, DateTime today)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("A company employee asked the question below. The company's own figures come from its data; the web search only supplies the OUTSIDE facts or benchmark needed to answer it.");
        sb.AppendLine("Rewrite it as ONE standalone public web search question for that outside part: no \"our\", \"we\", \"my\" or \"us\"; never a company figure; name the industry or market and the measure; ask for the latest dated figure and its authoritative source when it is a benchmark (e.g. \"U.S. airline on-time arrival rate, latest month (BTS)\").");
        sb.AppendLine("Don't name the company itself. At most 20 words. Return the question only, no quotes, no explanation.");
        if (!string.IsNullOrWhiteSpace(domain)) sb.AppendLine($"The company's industry (from its data product): {PulseSupervisor.Clip(domain, 120)}");
        sb.AppendLine($"Today: {today:d MMMM yyyy}");
        sb.AppendLine();
        sb.AppendLine($"Question: {PulseSupervisor.Clip(question, 500)}");
        return sb.ToString();
    }

    /// <summary>
    /// The model's public question, or the question with the company's pronouns taken out when it isn't usable: empty,
    /// too long, still speaking for the company, or holding a number the question didn't have (a figure never travels).
    /// </summary>
    public static string CleanWebQuestion(string? rewritten, string question)
    {
        var r = Regex.Replace((rewritten ?? "").Trim().Trim('"', '\'', '`'), @"^(web (search )?question|question|query)\s*:\s*", "", RegexOptions.IgnoreCase).Trim();
        r = r.Split('\n')[0].Trim().Trim('"', '\'', '`');
        var ok = r.Length >= 3 && r.Length <= 200 && !NeedsWebRewrite(r)
                 && Regex.Matches(r, @"\d+(?:[.,]\d+)*").All(m => question.Contains(m.Value) || Regex.IsMatch(m.Value, @"^(19|20)\d\d$"));
        return ok ? r : StripCompany(question);
    }

    /// <summary>The question without the company's pronouns: "Is our on-time rate better than the U.S. average?" → "Is the on-time rate better than the U.S. average?"</summary>
    public static string StripCompany(string question)
    {
        var q = Regex.Replace(question ?? "", @"\b(our|my)\s+", "the ", RegexOptions.IgnoreCase);
        q = Regex.Replace(q, @"\b(do|are|have|did|were|can|should)\s+we\b", "$1 companies", RegexOptions.IgnoreCase);
        q = Regex.Replace(q, @"\b(we|we're|we've|us(?!\.)|ours|mine|ourselves)\b", "", RegexOptions.IgnoreCase);
        q = Regex.Replace(q, @"\bthe the\b", "the", RegexOptions.IgnoreCase);
        return Regex.Replace(q, @"\s{2,}", " ").Replace(" ?", "?").Trim();
    }

    /// <summary>The data reaches the asked day (today): its latest date is today or later.</summary>
    public static bool Covers(Coverage? c, DateTime today) => c?.Until is DateTime u && u.Date >= today.Date;

    /// <summary>
    /// Which sources answer. <paramref name="planned"/> is the supervisor's choice (its product already passed the
    /// access check); a follow-up or small talk keeps it as is. Otherwise the gate adds every plausibly relevant source
    /// and lists the others as skipped, with the time rule on top: a question about now whose product data doesn't
    /// reach today (or whose reach is unknown) is also asked of the web, and a real-world question about now that isn't
    /// about the company puts the web first. <paramref name="pinnedProduct"/> (an @product) means product only.
    /// </summary>
    public static Decision Decide(string question, IReadOnlyList<string> planned, bool hasProduct, Coverage? coverage, DateTime today,
        bool webAllowed, bool appsConnected, bool followUp = false, bool pinnedProduct = false, int usableProducts = -1)
    {
        var s = Read(question);
        var d = new Decision();
        var want = planned.Distinct().ToList();
        var timeGap = s.TimeBound && hasProduct && want.Contains(PulseSupervisor.Product) && !Covers(coverage, today);
        d.OutOfCoverage = timeGap;

        if (pinnedProduct)
        {
            d.Targets = new List<string> { PulseSupervisor.Product };
            return d;
        }
        // a creative or general request: the model answers it, no sources and no chips (nothing was skipped)
        if (want.Contains(PulseSupervisor.General) || (!followUp && IsGeneral(question) && want.All(t => t == PulseSupervisor.Enterprise)))
        {
            if (!s.KnowledgeCue && !s.AppsCue && !(s.TimeBound && s.RealWorld))
            {
                d.Targets = new List<string> { PulseSupervisor.General };
                return d;
            }
            want.Remove(PulseSupervisor.General);
            if (want.Count == 0) want.Add(PulseSupervisor.Enterprise);
        }
        if (s.SmallTalk || followUp)
        {
            d.Targets = Order(want, false);
            return d;
        }

        void Add(string t) { if (!want.Contains(t)) want.Add(t); }
        void Skip(string t, string why) { if (!want.Contains(t) && d.Skipped.All(x => x.Target != t)) d.Skipped.Add((t, why)); }

        // the web: current events, the outside world, benchmarks; never for a question only about the company's own data
        var realWorldNow = s.TimeBound && s.RealWorld && !s.CompanyScoped;
        if (webAllowed)
        {
            if (timeGap || realWorldNow || (s.RealWorld && !s.CompanyScoped) || s.WebCue || (s.TimeBound && !s.CompanyScoped)) Add(PulseSupervisor.Web);
            else Skip(PulseSupervisor.Web, s.CompanyScoped ? "the question is about your company's own data" : "nothing in the question needs the public web");
        }
        else want.Remove(PulseSupervisor.Web);

        // the company's files and knowledge (WorkIQ files, wiki, dashboards, KPIs): when the question asks for documents,
        // definitions, owners or plans, is about the company without a data product to answer it, or is about now (a
        // playbook or status page may help). A plain metric question a product answers stays a data answer; the chip
        // still lets the person add the files section.
        if (s.KnowledgeCue || (s.CompanyScoped && !hasProduct) || s.TimeBound) Add(PulseSupervisor.Enterprise);
        else Skip(PulseSupervisor.Enterprise, hasProduct ? "the data product answers this; files and wiki weren't needed" : "nothing suggests your company's files or wiki cover this");

        // the person's own apps: only when the question points at mail, meetings, messages or files there
        if (appsConnected)
        {
            if (s.AppsCue) Add(PulseSupervisor.Connectors);
            else Skip(PulseSupervisor.Connectors, "nothing points at your email, calendar or messages");
        }
        else want.Remove(PulseSupervisor.Connectors);

        // the company's data: only through a product the supervisor matched (and the person may use)
        // the reason is true to the person: "you can use none" only when they have no usable product at all
        if (!want.Contains(PulseSupervisor.Product)) Skip(PulseSupervisor.Product, ProductSkipReason(s, usableProducts));

        d.WebFirst = realWorldNow && want.Contains(PulseSupervisor.Web);
        d.Targets = Order(want, d.WebFirst);
        return d;
    }

    /// <summary>
    /// Why the data product wasn't asked: none they can use (no usable product at all), the question asks for a
    /// document rather than figures, or none of their products covers the topic. -1 = unknown count (old wording).
    /// </summary>
    public static string ProductSkipReason(Signals s, int usableProducts) =>
        usableProducts == 0 ? "no data product you can use covers this"
        : s.KnowledgeCue ? "the question asks for documents or files, not figures from a data product"
        : usableProducts > 0 ? "none of the data products you can use covers this"
        : "no data product you can use covers this";

    /// <summary>Which section a source's answer belongs to.</summary>
    public static string Section(string target) => target switch
    {
        PulseSupervisor.Product or PulseSupervisor.Decisions => DataSection,
        PulseSupervisor.Enterprise or PulseSupervisor.Connectors => KnowledgeSection,
        _ => WebSection,
    };

    public static string SectionTitle(string section) => section switch
    {
        DataSection => "Your data",
        KnowledgeSection => "Files & knowledge",
        _ => "The web",
    };

    /// <summary>Sources in section order: your data, your files and knowledge, the web (the web first when the question is about the world now).</summary>
    public static List<string> Order(IEnumerable<string> targets, bool webFirst)
    {
        int Rank(string t) => (Section(t), webFirst) switch
        {
            (WebSection, true) => -1,
            (DataSection, _) => t == PulseSupervisor.Decisions ? 0 : 1,
            (KnowledgeSection, _) => t == PulseSupervisor.Enterprise ? 2 : 3,
            _ => 4,
        };
        return targets.Distinct().Select((t, i) => (t, i)).OrderBy(x => Rank(x.t)).ThenBy(x => x.i).Select(x => x.t).ToList();
    }

    /// <summary>Sections of one answer in reading order, without the empty ones.</summary>
    public static List<string> Sections(IEnumerable<(string Target, bool HasContent)> answers, bool webFirst) =>
        Order(answers.Where(a => a.HasContent).Select(a => a.Target), webFirst).Select(Section).Distinct().ToList();

    /// <summary>
    /// The plain sentence about the data's reach, when the question is about now: "Your company data (X) runs to 14 Mar
    /// 2025, so it can't show today." Null when the data reaches today or the question isn't about now.
    /// </summary>
    public static string? CoverageNote(string? productName, Coverage? c, DateTime today, bool timeBound)
    {
        if (!timeBound || Covers(c, today)) return null;
        var name = string.IsNullOrWhiteSpace(productName) ? "the data product" : productName;
        return c?.Until is DateTime u
            ? $"Your company data ({name}) runs to {u.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}, so it can't show today. Its figures below describe that period, not now."
            : $"PulseIQ couldn't tell how recent your company data ({name}) is, so it may not show today. Check the dates in its figures before reading them as current.";
    }

    // ------------------------------------------------------------ asking one more source ("Also search the web: …")

    private static readonly (string Target, string Prefix)[] Reruns =
    {
        (PulseSupervisor.Web, "Also search the web:"),
        (PulseSupervisor.Enterprise, "Also search company files and wiki:"),
        (PulseSupervisor.Connectors, "Also check my apps:"),
        (PulseSupervisor.Product, "Also check company data:"),
    };

    /// <summary>The follow-up a skipped-source chip sends: readable in the chat, and recognised by <see cref="ParseRerun"/>.</summary>
    public static string RerunPrompt(string target, string question) =>
        (Reruns.FirstOrDefault(r => r.Target == target).Prefix ?? "Also search the web:") + " " + (question ?? "").Trim();

    /// <summary>A skipped-source chip's follow-up: the one source to ask and the original question (the web gets only that).</summary>
    public static (string Target, string Question)? ParseRerun(string? query)
    {
        var q = (query ?? "").Trim();
        foreach (var (target, prefix) in Reruns)
            if (q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && q.Length > prefix.Length + 1)
                return (target, q[prefix.Length..].Trim());
        return null;
    }

    /// <summary>A short follow-up ("by month", "why?", "which ones") keeps the previous route instead of fanning out.</summary>
    public static bool LooksLikeFollowUp(string? question, int earlierTurns)
    {
        if (earlierTurns == 0) return false;
        var q = (question ?? "").Trim();
        var words = Regex.Split(q, @"\s+").Count(w => w.Length > 0);
        return words <= 5 || Regex.IsMatch(q, @"^(and|also|what about|how about|why|which|those|that|it|them|same|now (show|split|break)|split|break|by |per |only |filter|sort|top|bottom|show (me )?(that|those|it|them))\b", RegexOptions.IgnoreCase);
    }
}
