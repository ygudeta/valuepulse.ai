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
    /// <summary>workbooks: the data tabs, the findings and the key figures on the Summary tab</summary>
    public List<WorkSheet> Sheets { get; set; } = new();
    public List<string>? Findings { get; set; }
    public List<WorkFigure>? KeyFigures { get; set; }
    /// <summary>workbooks: every tab laid out cell by cell (the preview draws this; the .xlsx is written from the same layout)</summary>
    public List<WorkGridSheet>? Grid { get; set; }
    /// <summary>where the research came from ("the web", "Financial 360", "Gmail" …)</summary>
    public List<string> Researched { get; set; } = new();
    /// <summary>what the figures came from: the data product and the catalog tables its queries ran on. Saving the file to
    /// WorkIQ records them as its sources (the file's "Built from"; the product's and tables' "Built on this").</summary>
    public List<WorkLineage> Lineage { get; set; } = new();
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
    /// <summary>built from a data table (query results) instead of typed values: the table, its category column, its number columns</summary>
    public string? FromTable { get; set; }
    public string? X { get; set; }
    public List<string> Y { get; set; } = new();
    /// <summary>only the largest N rows (rankings)</summary>
    public int? Top { get; set; }
}

/// <summary>
/// Data shown in a report section, after its text: KPI tiles ("figures"), a chart, or a compact table. Charts and tables
/// come from the data product's query results (fromTable), filled in on the server, never typed by the writer.
/// </summary>
public sealed class WorkVisual
{
    /// <summary>figures | chart | table | media</summary>
    public string Kind { get; set; } = "chart";
    /// <summary>media: the file's name, its WorkIQ viewer link (Word keeps it as a hyperlink) and a poster picture (PNG, base64; none for audio)</summary>
    public string? MediaName { get; set; }
    public string? MediaUrl { get; set; }
    public string? Poster { get; set; }
    public string? Title { get; set; }
    /// <summary>"Based on: …" what was measured, from where, for which period</summary>
    public string? Note { get; set; }
    public List<WorkStat> Figures { get; set; } = new();
    public WorkChart? Chart { get; set; }
    public string? FromTable { get; set; }
    public List<string> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
    public int? Top { get; set; }
}
public sealed class WorkSeries
{
    public string Name { get; set; } = "";
    public List<double?> Values { get; set; } = new();
    public List<string?>? PointColors { get; set; }
    /// <summary>a target or reference line (average, median, constant): drawn as a dashed line over the bars, not as a bar</summary>
    public bool Reference { get; set; }
}

public sealed class WorkStat { public string Value { get; set; } = ""; public string Label { get; set; } = ""; public string? Note { get; set; } }
public sealed class WorkColumn { public string Heading { get; set; } = ""; public List<string> Bullets { get; set; } = new(); }
public sealed class WorkStep { public string Title { get; set; } = ""; public string? Text { get; set; } }
public sealed class WorkTable { public List<string> Columns { get; set; } = new(); public List<List<string>> Rows { get; set; } = new(); public List<List<string?>>? CellColors { get; set; } }
public sealed class WorkSection
{
    public string Heading { get; set; } = "";
    public string Markdown { get; set; } = "";
    /// <summary>KPI tiles, charts and tables shown after the section's text</summary>
    public List<WorkVisual> Visuals { get; set; } = new();
}
/// <summary>a workbook tab: a table (from a data product's query result, or written from the research) with an optional chart</summary>
public sealed class WorkSheet
{
    public string Name { get; set; } = "";
    public string? Title { get; set; }
    /// <summary>one line under the title: scope, period, unit, source</summary>
    public string? Note { get; set; }
    /// <summary>"T1": the data table of that id, as it came from the data product (resolved into Columns and Rows)</summary>
    public string? FromTable { get; set; }
    public List<WorkField> Columns { get; set; } = new();
    public List<List<System.Text.Json.JsonElement>> Rows { get; set; } = new();
    /// <summary>a Total row (SUM of the number columns)</summary>
    public bool Total { get; set; }
    public WorkSheetChart? Chart { get; set; }
}
public sealed class WorkField
{
    public string Name { get; set; } = "";
    /// <summary>text | integer | number | percent | currency | date</summary>
    public string Type { get; set; } = "text";
    /// <summary>"$M", "$B", "flights" … shown in the header</summary>
    public string? Unit { get; set; }
    /// <summary>a row formula using the sheet's column letters and {r} for the row, e.g. "=D{r}-C{r}"</summary>
    public string? Formula { get; set; }
}
public sealed class WorkSheetChart
{
    public string Type { get; set; } = "column";
    public string? Title { get; set; }
    /// <summary>the column holding the categories, and the number columns to plot (by column name)</summary>
    public string? Category { get; set; }
    public List<string> Values { get; set; } = new();
}
/// <summary>a key figure on the Summary tab: a live formula over a data tab's column</summary>
public sealed class WorkFigure
{
    public string Label { get; set; } = "";
    public string Sheet { get; set; } = "";
    public string Column { get; set; } = "";
    /// <summary>sum | average | max | min | count | last</summary>
    public string Agg { get; set; } = "sum";
    public string? Note { get; set; }
}
/// <summary>a data product's query result offered to the writer (T1, T2 …)</summary>
public sealed class WorkDataTable
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public List<string> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
}
/// <summary>a laid-out tab for the preview: column widths, the cells (display text, style, formula) and the charts</summary>
public sealed class WorkGridSheet
{
    public string Name { get; set; } = "";
    public string? Color { get; set; }
    public List<double> Widths { get; set; } = new();
    public int? Freeze { get; set; }
    public int Rows { get; set; }
    /// <summary>"row,col" (1-based) → [text, style, formula?]</summary>
    public Dictionary<string, string?[]> Cells { get; set; } = new();
    public List<WorkGridChart> Charts { get; set; } = new();
}
public sealed class WorkGridChart { public int Col { get; set; } public int Row { get; set; } public int Cols { get; set; } public int Rows { get; set; } public WorkChart Chart { get; set; } = new(); }

/// <summary>a source of a document's data: kind "product" (id = product id) or "table" (id = catalog table id)</summary>
public sealed class WorkLineage { public string Kind { get; set; } = ""; public string Id { get; set; } = ""; public string? Name { get; set; } }
public sealed class WorkSource { public int N { get; set; } public string Title { get; set; } = ""; public string? Url { get; set; } public string? Site { get; set; } }

/// <summary>what the panel beside the chat shows while a deck, report or workbook is being made</summary>
public sealed class WorkProgress
{
    public string? Session { get; set; }
    /// <summary>plan | research | write | build</summary>
    public string Phase { get; set; } = "plan";
    public string? Kind { get; set; }
    public string? Format { get; set; }
    public string? Title { get; set; }
    public List<string> Researched { get; set; } = new();
    public List<WorkProgressQuestion> Questions { get; set; } = new();
    public List<WorkSource> Sources { get; set; } = new();
    public List<string> Tables { get; set; } = new();
    /// <summary>the slide titles, section headings or tab names, once written</summary>
    public List<string> Outline { get; set; } = new();
    /// <summary>while writing: the document so far (see <see cref="WorkDraft"/>)</summary>
    public System.Text.Json.Nodes.JsonObject? Draft { get; set; }
    public double Seconds { get; set; }
}
public sealed class WorkProgressQuestion { public string Text { get; set; } = ""; public bool Done { get; set; } public int Found { get; set; } public bool Data { get; set; } public bool Company { get; set; } public string? Step { get; set; } }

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
            case "sheet": case "xlsx": case "excel": case "workbook": return ("workbook", "xlsx");
        }
        var q = query.ToLowerInvariant();
        var pdf = Regex.IsMatch(q, @"\bpdf\b");
        if (Regex.IsMatch(q, @"\b(excel|xlsx|spreadsheets?|workbook|sheets|google sheet|tracker)\b")) return ("workbook", "xlsx");
        if (Regex.IsMatch(q, @"\b(deck|slides?|slideshow|presentation|pptx?|powerpoint|keynote)\b")) return ("deck", pdf ? "pdf" : "pptx");
        if (Regex.IsMatch(q, @"\b(docx?|word|memo|report|brief|white ?paper|document|write[- ]?up|proposal|plan|one[- ]pager|newsletter|summary)\b")) return ("document", pdf ? "pdf" : "docx");
        if (pdf) return ("document", "pdf");
        return null;
    }

    private Task<string> AskAsync(string prompt, string component, string name, string tier, CancellationToken ct, Func<string, Task>? onDelta = null) =>
        _ai.GetChatCompletionAsync(prompt, new AiModelRequestContext
        {
            CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = component + "-" + Guid.NewGuid().ToString("N")[..10],
            ComponentId = component, ComponentName = name, TierKey = tier,
        }, ct, onDelta);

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
        p.AppendLine("{\"kind\":\"deck|document|workbook\",\"format\":\"pptx|docx|pdf|xlsx\",\"title\":\"<a crisp title, max 8 words>\",\"audience\":\"<who it is for>\",\"questions\":[\"<3-5 specific web research questions that together cover the deliverable; include the year or 'latest' for current facts>\"],\"needsWeb\":true|false}");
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
        if (plan.Kind is not ("deck" or "document" or "workbook")) plan.Kind = "deck";
        if (plan.Format is not ("pptx" or "docx" or "pdf" or "xlsx")) plan.Format = plan.Kind == "deck" ? "pptx" : plan.Kind == "workbook" ? "xlsx" : "docx";
        if (plan.Kind == "workbook") plan.Format = "xlsx";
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

    /// <param name="onText">the writer's text as it streams (the panel draws a live draft from it)</param>
    public async Task<WorkDoc?> WriteAsync(string query, WorkPlan plan, string notes, List<WorkSource> sources, CancellationToken ct, List<WorkDataTable>? tables = null, Func<string, Task>? onText = null)
    {
        tables ??= new();
        var book = plan.Kind == "workbook";
        var p = new StringBuilder();
        var deck = plan.Kind == "deck";
        p.AppendLine(deck
            ? "You are a senior strategy consultant writing a presentation deck from research notes."
            : "You are a senior analyst writing a polished business report from research notes.");
        p.AppendLine($"Today is {DateTime.Now:MMMM d, yyyy}. Audience: {plan.Audience ?? "business leaders"}.");
        p.AppendLine("Rules: use ONLY facts and numbers from the notes; never invent figures, names or dates. If the notes lack something important, say so plainly rather than guessing.");
        p.AppendLine("Cite facts with the source numbers in square brackets right after them, like [3] or [2][5], using only the numbers listed under Sources. Company sources (360 data products, catalog assets, WorkIQ documents) have numbers too: cite them the same way. The data product analysis can be stated without a number.");
        p.AppendLine("Ground the document in the company's own sources wherever they are relevant: its 360 data products, dashboards, KPIs and WorkIQ documents come first for anything about the company; the web adds the outside view.");
        p.AppendLine("If the request asks for a length (pages, slides, words, 'short', 'one-pager'), that wins over the defaults below: a page is about 450 words; a one-pager is 3 short sections.");
        p.AppendLine(WorkStyle.Writing);
        p.AppendLine(deck ? WorkStyle.Deck : book ? WorkStyle.Workbook : WorkStyle.Document);
        // a data product's query results: the document analyses them (figures, charts, a table), not just quotes them
        if (tables.Count > 0 && !book) p.AppendLine(WorkStyle.DataAnalysis);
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
            if (tables.Count > 0)
                p.AppendLine("With the data tables below, a chart slide's chart may instead be {\"type\":\"column|bar|line\",\"title\":\"...\",\"unit\":\"%\",\"fromTable\":\"T1\",\"x\":\"<category column>\",\"y\":[\"<1-3 number columns>\"],\"top\":10} (top only for rankings): the values come from the table. Use the data tables for at least 2 chart slides and the stats slide.");
        }
        else if (book)
        {
            p.AppendLine("Reply with JSON only:");
            p.AppendLine("{\"title\":\"...\",\"subtitle\":\"<one line: scope and period>\",\"summary\":\"<2-3 sentences: what the workbook shows and the main result>\",\"findings\":[\"<3-5 findings, each one sentence with its number>\"],");
            p.AppendLine(" \"keyFigures\":[{\"label\":\"Total 2026 revenue\",\"sheet\":\"<a sheet name>\",\"column\":\"<a number column of that sheet>\",\"agg\":\"sum|average|max|min|count|last\",\"note\":\"<what it covers>\"}] (2-5, computed by formulas from the sheets),");
            p.AppendLine(" \"sheets\":[{\"name\":\"<tab name, at most 24 characters>\",\"title\":\"<plain title with unit>\",\"note\":\"<one line: period, unit, source [n]>\",");
            p.AppendLine("   EITHER \"fromTable\":\"T1\" (a data table below, used exactly as it is) OR \"columns\":[{\"name\":\"...\",\"type\":\"text|integer|number|percent|currency|date\",\"unit\":\"$M\",\"formula\":\"=D{r}-C{r}\"}],\"rows\":[[...]],");
            p.AppendLine("   \"total\":true|false, \"chart\":{\"type\":\"column|bar|line\",\"title\":\"Revenue by region ($M)\",\"category\":\"<column name>\",\"values\":[\"<number column names>\"]}}]}");
            p.AppendLine("Sheets: 1-4 data tabs (a Summary tab and a Sources tab are added for you). Prefer the data tables (fromTable) for company figures; build other tables only from numbers in the notes. Table columns sit from column B: the first column is B, the second C, and so on, so a formula like \"=D{r}/C{r}\" divides the third column by the second on the same row (formula columns get null in rows) {first} and {last} are the first and last data rows, so a share of the total is \"=C{r}/SUM(C{first}:C{last})\". Use formulas for derived values (differences, shares, growth), never typed results. Numbers are plain numbers in the column's unit (31.4% -> 31.4 with type percent; $4.2B -> 4.2 with unit $B); dates as YYYY-MM-DD. Up to 60 rows per written table. A chart only where it shows a comparison or trend, with 2-12 categories. total only where adding the rows means something.");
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
            if (tables.Count > 0)
            {
                p.AppendLine("A section may end with \"visuals\":[...] shown after its text, each one of:");
                p.AppendLine(" {\"kind\":\"figures\",\"figures\":[{\"value\":\"9.4%\",\"label\":\"Pooled thrombosis rate\",\"note\":\"75 of 796 examinations\"}]} 3-4 key figures, each computed from a data table (sum, share, change, peak) or stated in the notes; value at most 8 characters.");
                p.AppendLine(" {\"kind\":\"chart\",\"title\":\"<what it shows, with unit>\",\"note\":\"Based on: <what was measured, from which records, which period>\",\"chart\":{\"type\":\"column|bar|line\",\"unit\":\"%\",\"fromTable\":\"T1\",\"x\":\"<category column>\",\"y\":[\"<1-3 number columns>\"],\"top\":10}} the values come from the table; top only for rankings.");
                p.AppendLine(" {\"kind\":\"table\",\"title\":\"...\",\"note\":\"Based on: ...\",\"fromTable\":\"T2\",\"columns\":[\"<2-6 column names>\"],\"top\":12} a compact table of the rows that matter.");
                p.AppendLine("Column names must be exactly as listed for the table. Put the figures in the first section, then 2-4 charts and 1 table across the sections where the text discusses them; the text interprets each one (what it shows, why it matters), it does not repeat every number.");
            }
        }
        if (tables.Count > 0)
        {
            p.AppendLine();
            p.AppendLine("Data tables from the company's data product (query results: the authoritative company figures):");
            foreach (var t in tables)
            {
                p.AppendLine($"{t.Id}: {t.Title} ({t.Rows.Count} rows) columns: {string.Join(" | ", t.Columns)}");
                foreach (var r in t.Rows.Take(book ? 6 : 14)) p.AppendLine("   " + string.Join(" | ", r));
                if (t.Rows.Count > (book ? 6 : 14)) p.AppendLine($"   … {t.Rows.Count - (book ? 6 : 14)} more rows");
            }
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

        string? raw = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                raw = await AskAsync(p.ToString() + (attempt > 0 ? "\nYour previous reply was not valid JSON. Reply with the JSON object only." : ""),
                    "pulseiq-work-writer", "PulseIQ Work Writer", "tier1", ct, onText);
                var json = JsonObjectIn(raw);
                if (json == null) continue;
                var doc = Deserialize(json);
                if (doc == null || (deck ? doc.Slides.Count == 0 : book ? doc.Sheets.Count == 0 : doc.Sections.Count == 0)) continue;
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
                if (book) WorkFiles.Resolve(doc, tables);
                else WorkFiles.ResolveVisuals(doc, tables);
                return doc;
            }
            // out of credit, rate limited, provider down: asking again won't help, the person should hear why
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not JsonException)
            {
                _log.LogWarning(ex, "Work writer attempt {Attempt} failed", attempt);
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var at = ex is JsonException je && je.BytePositionInLine is long pos ? (int)pos : -1;
                var json = JsonObjectIn(raw) ?? "";
                // the reader counts UTF-8 bytes: find the character at that byte
                var ci = 0; for (var b = 0; ci < json.Length && b < at; ci++) b += System.Text.Encoding.UTF8.GetByteCount(json[ci].ToString());
                var near = at >= 0 && ci < json.Length ? json[Math.Max(0, ci - 120)..ci] + " <<HERE>> " + json[ci..Math.Min(json.Length, ci + 120)] : "";
                _log.LogWarning(ex, "Work writer attempt {Attempt} failed near: {Near}", attempt, near);
            }
        }
        return null;
    }

    /// <summary>
    /// The writer's JSON, read with the one slip models make in long nested output repaired: a nested object (a
    /// table, a chart) left unclosed, so the next slide's "{" arrives where a property name belongs. The missing
    /// brace goes in before that slide (up to three times); anything else still fails and the writer is asked again.
    /// </summary>
    private WorkDoc? Deserialize(string json)
    {
        for (var repair = 0; ; repair++)
        {
            try { return JsonSerializer.Deserialize<WorkDoc>(json, Json); }
            catch (JsonException ex) when (repair < 3 && ex.Message.Contains("'{' is an invalid start of a property name") && ex.BytePositionInLine is long at)
            {
                var ci = 0;
                for (var b = 0; ci < json.Length && b < at; ci++) b += Encoding.UTF8.GetByteCount(json[ci].ToString());
                var comma = json.LastIndexOf(',', Math.Min(ci, json.Length - 1));
                if (ci >= json.Length || json[ci] != '{' || comma < 0 || json[(comma + 1)..ci].Trim().Length > 0) throw;
                json = json[..comma] + "}" + json[comma..];
                _log.LogInformation("Work writer JSON: closed an unclosed object before position {At}", ci);
            }
        }
    }

    /// <summary>[7] → [1] etc. everywhere text can be (a citation to an unknown source is dropped)</summary>
    private static void Renumber(WorkDoc d, Dictionary<int, int> map)
    {
        string? R(string? t) => t == null ? null : Regex.Replace(t, @"\[(\d{1,2})\]", m => map.TryGetValue(int.Parse(m.Groups[1].Value), out var n) ? $"[{n}]" : "");
        d.Summary = R(d.Summary); d.Subtitle = R(d.Subtitle);
        d.Findings = d.Findings?.Select(f => R(f) ?? "").ToList();
        foreach (var s in d.Sheets) { s.Note = R(s.Note); s.Title = R(s.Title); }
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
        d.Findings = d.Findings?.Select(f => C(f) ?? "").Where(f => f.Length > 0).ToList();
        foreach (var s in d.Sheets) { s.Title = C(s.Title)?.TrimEnd('.'); s.Note = C(s.Note); }
        d.KeyFigures?.ForEach(k => { k.Label = C(k.Label) ?? ""; k.Note = C(k.Note); });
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
