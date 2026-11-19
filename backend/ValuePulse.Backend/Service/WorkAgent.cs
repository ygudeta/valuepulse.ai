using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;

namespace ValuePulse.Backend.API.Service;

// ---- the document a Work request produces (sent to the chat as JSON, built as .pptx / .docx / .pdf) ----

public sealed class WorkDoc
{
    /// <summary>deck | document</summary>
    public string Kind { get; set; } = "deck";
    /// <summary>pptx | docx | pdf (what the person asked for; any of them can still be downloaded)</summary>
    public string Format { get; set; } = "pptx";
    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }
    public string? Date { get; set; }
    /// <summary>documents: the executive summary</summary>
    public string? Summary { get; set; }
    public List<WorkSlide> Slides { get; set; } = new();
    public List<WorkSection> Sections { get; set; } = new();
    public List<WorkSource> Sources { get; set; } = new();
    /// <summary>where the research came from ("the web", "Financial 360", "Gmail" …)</summary>
    public List<string> Researched { get; set; } = new();
    public double Seconds { get; set; }
}

public sealed class WorkSlide
{
    /// <summary>cover | bullets | stats | columns | steps | table | quote | closing</summary>
    public string Layout { get; set; } = "bullets";
    /// <summary>a small label above the title (the section)</summary>
    public string? Kicker { get; set; }
    public string Title { get; set; } = "";
    public string? Lead { get; set; }
    public List<string>? Bullets { get; set; }
    public List<WorkStat>? Stats { get; set; }
    public List<WorkColumn>? Columns { get; set; }
    public List<WorkStep>? Steps { get; set; }
    public WorkTable? Table { get; set; }
    public string? Quote { get; set; }
    public WorkChart? Chart { get; set; }
    public string? Notes { get; set; }
}

/// <summary>a native, editable chart: categories along one axis, 1-3 series of numbers</summary>
public sealed class WorkChart
{
    /// <summary>column | bar | line</summary>
    public string Type { get; set; } = "column";
    /// <summary>what the numbers are in, shown in the chart's title line ("$B", "%", "flights")</summary>
    public string? Unit { get; set; }
    public string? Title { get; set; }
    public List<string> Categories { get; set; } = new();
    public List<WorkSeries> Series { get; set; } = new();
}
public sealed class WorkSeries { public string Name { get; set; } = ""; public List<double?> Values { get; set; } = new(); }

public sealed class WorkStat { public string Value { get; set; } = ""; public string Label { get; set; } = ""; public string? Note { get; set; } }
public sealed class WorkColumn { public string Heading { get; set; } = ""; public List<string> Bullets { get; set; } = new(); }
public sealed class WorkStep { public string Title { get; set; } = ""; public string? Text { get; set; } }
public sealed class WorkTable { public List<string> Columns { get; set; } = new(); public List<List<string>> Rows { get; set; } = new(); }
public sealed class WorkSection { public string Heading { get; set; } = ""; public string Markdown { get; set; } = ""; }
public sealed class WorkSource { public int N { get; set; } public string Title { get; set; } = ""; public string? Url { get; set; } public string? Site { get; set; } }

public sealed class WorkPlan
{
    public string Kind { get; set; } = "deck";
    public string Format { get; set; } = "pptx";
    public string Title { get; set; } = "";
    public string? Audience { get; set; }
    public List<string> Questions { get; set; } = new();
    public bool NeedsWeb { get; set; } = true;
}

/// <summary>
/// Work mode: a request for a deck or a report is planned (format, storyline, research questions), researched by the
/// hub (web, company sources, data products, connected apps), then written here as a structured document that the
/// chat previews and <see cref="WorkFiles"/> builds as native PowerPoint / Word (PDF is rendered in the browser).
/// </summary>
public sealed class WorkAgent
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly OpenAIService _ai;
    private readonly ICurrentUserContext _user;
    private readonly ILogger<WorkAgent> _log;

    public WorkAgent(OpenAIService ai, ICurrentUserContext user, ILogger<WorkAgent> log)
    {
        _ai = ai; _user = user; _log = log;
    }

    /// <summary>The format from the switch, or from the request's own words ("a deck", "as a PDF").</summary>
    public static (string Kind, string Format)? FormatOf(string query, string? hint)
    {
        switch ((hint ?? "").ToLowerInvariant())
        {
            case "slides": case "pptx": case "deck": return ("deck", "pptx");
            case "document": case "docx": case "doc": return ("document", "docx");
            case "pdf": return (Regex.IsMatch(query, @"\b(deck|slides?|presentation)\b", RegexOptions.IgnoreCase) ? "deck" : "document", "pdf");
        }
        var q = query.ToLowerInvariant();
        var pdf = Regex.IsMatch(q, @"\bpdf\b");
        if (Regex.IsMatch(q, @"\b(deck|slides?|slideshow|presentation|pptx?|powerpoint|keynote)\b")) return ("deck", pdf ? "pdf" : "pptx");
        if (Regex.IsMatch(q, @"\b(docx?|word|memo|report|brief|white ?paper|document|write[- ]?up|proposal|plan|one[- ]pager|newsletter|summary)\b")) return ("document", pdf ? "pdf" : "docx");
        if (pdf) return ("document", "pdf");
        return null;
    }

    private Task<string> AskAsync(string prompt, string component, string name, string tier, CancellationToken ct) =>
        _ai.GetChatCompletionAsync(prompt, new AiModelRequestContext
        {
            CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = component + "-" + Guid.NewGuid().ToString("N")[..10],
            ComponentId = component, ComponentName = name, TierKey = tier,
        }, ct);

    private static string? JsonObjectIn(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var a = raw.IndexOf('{'); var b = raw.LastIndexOf('}');
        return a >= 0 && b > a ? raw[a..(b + 1)] : null;
    }

    public async Task<WorkPlan> PlanAsync(string query, string? hint, IReadOnlyList<string> history, CancellationToken ct)
    {
        var fmt = FormatOf(query, hint);
        var p = new StringBuilder();
        p.AppendLine("Plan a business deliverable someone asked for. Reply with JSON only:");
        p.AppendLine("{\"kind\":\"deck|document\",\"format\":\"pptx|docx|pdf\",\"title\":\"<a crisp title, max 8 words>\",\"audience\":\"<who it is for>\",\"questions\":[\"<3-5 specific web research questions that together cover the deliverable; include the year or 'latest' for current facts>\"],\"needsWeb\":true|false}");
        p.AppendLine("needsWeb is false only when the request is purely about the person's own company data, email, files or calendar.");
        p.AppendLine("Default: a deck (pptx) for presentations, pitches, readouts and reviews; a document (docx) for reports, memos, briefs and plans; pdf only if asked.");
        if (fmt != null) p.AppendLine($"The format is fixed: kind={fmt.Value.Kind}, format={fmt.Value.Format}.");
        p.AppendLine($"Today is {DateTime.Now:MMMM d, yyyy}.");
        if (history.Count > 0) p.AppendLine("Earlier in this chat: " + string.Join(" | ", history.TakeLast(3).Select(h => PulseSupervisorClip(h, 200))));
        p.AppendLine();
        p.AppendLine("Request: " + query);
        var plan = new WorkPlan();
        try
        {
            var json = JsonObjectIn(await AskAsync(p.ToString(), "pulseiq-work-planner", "PulseIQ Work Planner", "tier2", ct));
            if (json != null) plan = JsonSerializer.Deserialize<WorkPlan>(json, Json) ?? plan;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Work plan failed"); }
        if (fmt != null) (plan.Kind, plan.Format) = fmt.Value;
        if (plan.Kind is not ("deck" or "document")) plan.Kind = "deck";
        if (plan.Format is not ("pptx" or "docx" or "pdf")) plan.Format = plan.Kind == "deck" ? "pptx" : "docx";
        if (string.IsNullOrWhiteSpace(plan.Title)) plan.Title = PulseSupervisorClip(query, 60);
        plan.Questions = plan.Questions.Where(q => !string.IsNullOrWhiteSpace(q)).Take(4).ToList();
        if (plan.Questions.Count == 0) plan.Questions.Add(query);
        return plan;
    }

    /// <summary>"a two-page brief", "one-pager", "10 slides", "short deck" → the length asked for</summary>
    public static (int? Pages, int? Slides, bool Short) LengthOf(string query)
    {
        var q = query.ToLowerInvariant();
        int? Num(string w) => int.TryParse(w, out var n) ? n : w switch
        {
            "one" or "single" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8,
            "nine" => 9, "ten" => 10, "eleven" => 11, "twelve" => 12, "fifteen" => 15, "twenty" => 20, _ => null,
        };
        int? pages = Regex.IsMatch(q, @"\bone[- ]?pager\b") ? 1 : null;
        var pm = Regex.Match(q, @"\b(\d{1,2}|one|single|two|three|four|five|six|seven|eight|nine|ten)[- ]pages?\b");
        if (pm.Success) pages = Num(pm.Groups[1].Value);
        int? slides = null;
        var sm = Regex.Match(q, @"\b(\d{1,2}|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty)[- ](?:slides?|slide deck|page deck)\b");
        if (sm.Success) slides = Num(sm.Groups[1].Value);
        return (pages, slides, Regex.IsMatch(q, @"\b(short|brief|quick|concise|summary)\b"));
    }

    private static string PulseSupervisorClip(string? s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s[..n] + "…";

    public async Task<WorkDoc?> WriteAsync(string query, WorkPlan plan, string notes, List<WorkSource> sources, CancellationToken ct)
    {
        var p = new StringBuilder();
        var deck = plan.Kind == "deck";
        p.AppendLine(deck
            ? "You are a senior strategy consultant writing a presentation deck from research notes."
            : "You are a senior analyst writing a polished business report from research notes.");
        p.AppendLine($"Today is {DateTime.Now:MMMM d, yyyy}. Audience: {plan.Audience ?? "business leaders"}.");
        p.AppendLine("Rules: use ONLY facts and numbers from the notes; never invent figures, names or dates. If the notes lack something important, say so plainly rather than guessing.");
        p.AppendLine("Cite facts with the source numbers in square brackets right after them, like [3] or [2][5], using only the numbers listed under Sources. Company data (data products, enterprise search, connected apps) can be stated without a number.");
        p.AppendLine("If the request asks for a length (pages, slides, words, 'short', 'one-pager'), that wins over the defaults below: a page is about 450 words; a one-pager is 3 short sections.");
        p.AppendLine(WorkStyle.Writing);
        p.AppendLine(deck ? WorkStyle.Deck : WorkStyle.Document);
        p.AppendLine();
        if (deck)
        {
            p.AppendLine("Reply with JSON only:");
            p.AppendLine("{\"title\":\"...\",\"subtitle\":\"<one line>\",\"slides\":[ ... ]}");
            var len = LengthOf(query);
            p.AppendLine((len.Slides is int n
                ? $"Make exactly {Math.Clamp(n, 3, 25)} slides including the cover (a sources slide is added after them)."
                : len.Short ? "Make 6-8 slides." : "Make 8-12 slides.") + " Tell one storyline the titles alone can carry. Each slide object has \"layout\", \"title\", optional \"lead\" (one sentence under the title, only when it adds something), optional \"kicker\" (see the rules), and \"notes\", plus the fields of its layout:");
            p.AppendLine("- cover: the first slide only. Title plus a one-line subtitle in lead. Nothing else.");
            p.AppendLine("- stats: \"stats\":[{\"value\":\"$4.2B\",\"label\":\"Q3 2026 revenue\",\"note\":\"Up 12% year over year [2]\"}] 2-4 items, value at most 7 characters. The executive summary right after the cover when there are key numbers.");
            p.AppendLine("- chart: \"chart\":{\"type\":\"column|bar|line\",\"title\":\"Net profit by region, 2026\",\"unit\":\"$B\",\"categories\":[...],\"series\":[{\"name\":\"2026\",\"values\":[9.4,9.6,...]}]} plus \"bullets\" (1-3 short takeaways beside it). USE A CHART whenever the notes hold 3-12 comparable numbers (over time or across categories). Values are plain numbers in the unit (31% -> 31 with unit \"%\"), every one from the notes; 1-3 series; column for time and comparisons, bar (horizontal) for rankings sorted largest first, line for 6+ time points.");
            p.AppendLine("- bullets: \"bullets\":[2-4 items, each at most 15 words].");
            p.AppendLine("- columns: \"columns\":[{\"heading\":\"...\",\"bullets\":[2-3 short items]}] 2-3 columns (options, segments, before and after).");
            p.AppendLine("- steps: \"steps\":[{\"title\":\"...\",\"text\":\"<at most 12 words>\"}] 3-5 items (a timeline, process or roadmap).");
            p.AppendLine("- table: \"table\":{\"columns\":[...],\"rows\":[[...]]} at most 5 columns and 6 rows, short cells, numbers with units.");
            p.AppendLine("- statement: \"quote\":\"<the one point the audience must remember, at most 20 words>\" on an accent slide. Use exactly once, at the turn of the story. title = a 2-4 word label.");
            p.AppendLine("- closing: the last slide. title like \"Recommendations\" or \"Next steps\"; \"bullets\" = 3-5 actions, each starting with what changes, who decides and when if known.");
            p.AppendLine("Mix the layouts: at least one chart or table when the notes have numbers; never two of the same layout in a row; at most 3 bullets slides. Do not add a sources slide (it is added for you).");
        }
        else
        {
            p.AppendLine("Reply with JSON only:");
            p.AppendLine("{\"title\":\"...\",\"subtitle\":\"<one line>\",\"summary\":\"<executive summary: 3-5 sentences with the key numbers>\",\"sections\":[{\"heading\":\"...\",\"markdown\":\"...\"}]}");
            var len = LengthOf(query);
            p.AppendLine((len.Pages is int pg
                ? $"LENGTH IS FIXED: {pg} page{(pg == 1 ? "" : "s")}, so at most {Math.Max(250, pg * 400 - 150)} words in total including the summary, in {Math.Clamp(pg + 1, 2, 7)} sections. Count your words."
                : len.Short ? "Write 3-5 sections (about 600-900 words in total)." : "Write 5-8 sections (about 1,200-2,000 words in total).")
                + " Go from context to findings to recommendations. Section markdown may use paragraphs, '### ' subheadings, '- ' bullets with **bold lead-ins**, and at most two small markdown tables in the whole report. Do not add a sources section (it is added for you). The last section is \"Recommendations\" or \"Next steps\".");
        }
        p.AppendLine();
        p.AppendLine($"Request: {query}");
        p.AppendLine($"Working title: {plan.Title}");
        p.AppendLine();
        p.AppendLine("Research notes:");
        p.AppendLine(notes.Length > 60000 ? notes[..60000] : notes);
        p.AppendLine();
        p.AppendLine("Sources:");
        foreach (var s in sources) p.AppendLine($"[{s.N}] {s.Site} — {s.Title}");

        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var raw = await AskAsync(p.ToString() + (attempt > 0 ? "\nYour previous reply was not valid JSON. Reply with the JSON object only." : ""),
                    "pulseiq-work-writer", "PulseIQ Work Writer", "tier1", ct);
                var json = JsonObjectIn(raw);
                if (json == null) continue;
                var doc = JsonSerializer.Deserialize<WorkDoc>(json, Json);
                if (doc == null || (deck ? doc.Slides.Count == 0 : doc.Sections.Count == 0)) continue;
                doc.Kind = plan.Kind; doc.Format = plan.Format;
                if (string.IsNullOrWhiteSpace(doc.Title)) doc.Title = plan.Title;
                doc.Date = DateTime.Now.ToString("MMMM d, yyyy");
                // only the sources the document cites, renumbered 1..n in the order they appear
                var used = Regex.Matches(json, @"\[(\d{1,2})\]").Select(m => int.Parse(m.Groups[1].Value)).Distinct()
                    .Where(n => sources.Any(s => s.N == n)).ToList();
                var map = used.Select((n, i) => (n, i + 1)).ToDictionary(x => x.n, x => x.Item2);
                doc.Sources = used.Select(n => sources.First(s => s.N == n)).Select(s => new WorkSource { N = map[s.N], Title = s.Title, Url = s.Url, Site = s.Site }).ToList();
                Renumber(doc, map);
                Polish(doc);
                if (deck) Tidy(doc);
                return doc;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Work writer attempt {Attempt} failed", attempt); }
        }
        return null;
    }

    /// <summary>[7] → [1] etc. everywhere text can be (a citation to an unknown source is dropped)</summary>
    private static void Renumber(WorkDoc d, Dictionary<int, int> map)
    {
        string? R(string? t) => t == null ? null : Regex.Replace(t, @"\[(\d{1,2})\]", m => map.TryGetValue(int.Parse(m.Groups[1].Value), out var n) ? $"[{n}]" : "");
        d.Summary = R(d.Summary); d.Subtitle = R(d.Subtitle);
        foreach (var s in d.Sections) s.Markdown = R(s.Markdown) ?? "";
        foreach (var s in d.Slides)
        {
            s.Title = R(s.Title) ?? ""; s.Lead = R(s.Lead); s.Quote = R(s.Quote); s.Notes = R(s.Notes);
            s.Bullets = s.Bullets?.Select(b => R(b) ?? "").ToList();
            s.Stats?.ForEach(x => { x.Note = R(x.Note); x.Label = R(x.Label) ?? ""; });
            s.Columns?.ForEach(c => c.Bullets = c.Bullets.Select(b => R(b) ?? "").ToList());
            s.Steps?.ForEach(x => x.Text = R(x.Text));
            if (s.Table != null) s.Table.Rows = s.Table.Rows.Select(r => r.Select(c => R(c) ?? "").ToList()).ToList();
        }
    }

    /// <summary>the house punctuation everywhere the model wrote text; titles and headings without trailing periods or colons</summary>
    private static void Polish(WorkDoc d)
    {
        string? C(string? t) => WorkStyle.Clean(t);
        var colon = (d.Title ?? "").IndexOf(':');
        if (colon > 8 && string.IsNullOrWhiteSpace(d.Subtitle))
        {
            var rest = d.Title![(colon + 1)..].Trim();
            d.Subtitle = rest.Length > 0 ? char.ToUpperInvariant(rest[0]) + rest[1..] : null;
            d.Title = d.Title[..colon];
        }
        else if (colon > 8 && d.Title![(colon + 1)..].Trim().Length > 0) d.Title = d.Title[..colon];
        d.Title = WorkStyle.Title(d.Title); d.Subtitle = C(d.Subtitle); d.Summary = C(d.Summary);
        var cover = d.Slides.FirstOrDefault(x => x.Layout == "cover");
        if (cover != null && cover.Title.Contains(':')) { cover.Title = d.Title; cover.Lead ??= d.Subtitle; }
        foreach (var s in d.Sections) { s.Heading = WorkStyle.Title(s.Heading); s.Markdown = C(s.Markdown) ?? ""; }
        foreach (var s in d.Slides)
        {
            s.Title = s.Layout == "cover" ? WorkStyle.Title(s.Title) : (C(s.Title) ?? "").TrimEnd('.');
            s.Lead = C(s.Lead); s.Quote = C(s.Quote); s.Notes = C(s.Notes); s.Kicker = C(s.Kicker);
            s.Bullets = s.Bullets?.Select(b => C(b) ?? "").ToList();
            s.Stats?.ForEach(x => { x.Label = C(x.Label) ?? ""; x.Note = C(x.Note); });
            s.Columns?.ForEach(c => { c.Heading = WorkStyle.Title(c.Heading); c.Bullets = c.Bullets.Select(b => C(b) ?? "").ToList(); });
            s.Steps?.ForEach(x => { x.Title = WorkStyle.Title(x.Title); x.Text = C(x.Text); });
            if (s.Chart != null) s.Chart.Title = C(s.Chart.Title);
        }
    }

    /// <summary>keeps slides inside their boxes whatever the model wrote</summary>
    private static void Tidy(WorkDoc d)
    {
        if (d.Slides.Count == 0 || d.Slides[0].Layout != "cover")
            d.Slides.Insert(0, new WorkSlide { Layout = "cover", Title = d.Title, Lead = d.Subtitle });
        foreach (var s in d.Slides)
        {
            s.Layout = s.Layout?.ToLowerInvariant() switch
            {
                "statement" => "quote",
                "cover" or "stats" or "columns" or "steps" or "table" or "quote" or "closing" or "bullets" or "chart" => s.Layout.ToLowerInvariant(),
                _ => "bullets",
            };
            s.Bullets = s.Bullets?.Where(b => !string.IsNullOrWhiteSpace(b)).Take(6).ToList();
            s.Stats = s.Stats?.Where(x => !string.IsNullOrWhiteSpace(x.Value)).Take(4).ToList();
            s.Columns = s.Columns?.Take(3).Select(c => { c.Bullets = c.Bullets.Take(5).ToList(); return c; }).ToList();
            s.Steps = s.Steps?.Take(5).ToList();
            if (s.Table != null)
            {
                s.Table.Columns = s.Table.Columns.Take(5).ToList();
                s.Table.Rows = s.Table.Rows.Take(7).Select(r => r.Take(s.Table.Columns.Count).ToList()).ToList();
            }
            // a layout without its content falls back to bullets
            if (s.Layout == "stats" && (s.Stats?.Count ?? 0) < 2) s.Layout = "bullets";
            if (s.Layout == "columns" && (s.Columns?.Count ?? 0) < 2) s.Layout = "bullets";
            if (s.Layout == "steps" && (s.Steps?.Count ?? 0) < 2) s.Layout = "bullets";
            if (s.Layout == "table" && (s.Table?.Rows.Count ?? 0) == 0) s.Layout = "bullets";
            if (s.Layout == "quote" && string.IsNullOrWhiteSpace(s.Quote)) s.Layout = "bullets";
            if (s.Chart != null)
            {
                var c = s.Chart;
                c.Type = c.Type?.ToLowerInvariant() is "bar" or "line" ? c.Type.ToLowerInvariant() : "column";
                c.Categories = c.Categories.Take(12).ToList();
                c.Series = c.Series.Where(x => x.Values.Any(v => v != null)).Take(3)
                    .Select(x => { x.Values = x.Values.Take(c.Categories.Count).ToList(); while (x.Values.Count < c.Categories.Count) x.Values.Add(null); return x; }).ToList();
            }
            if (s.Layout == "chart" && (s.Chart == null || s.Chart.Categories.Count < 2 || s.Chart.Series.Count == 0)) s.Layout = (s.Bullets?.Count ?? 0) > 0 ? "bullets" : "table";
            if (s.Layout == "table" && (s.Table?.Rows.Count ?? 0) == 0) s.Layout = "bullets";
        }
    }
}
