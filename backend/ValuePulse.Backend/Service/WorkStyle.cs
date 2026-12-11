using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Service;

/// <summary>
/// The house style for everything PulseIQ Work and the WorkIQ assistant write: one set of writing rules for slides and
/// documents (distilled from the presentation, document and design guides used by ChatGPT and Claude), and a clean-up
/// pass for the punctuation habits models fall back on.
/// </summary>
public static class WorkStyle
{
    /// <summary>Writing rules shared by decks, reports and in-editor writing.</summary>
    public const string Writing = """
Writing rules (follow all of them):
- Plain, direct, professional English in active voice. Name who did what ("The board approved the budget", not "The budget was approved").
- Start with the answer or decision. No setup lines, no restating the request, no announcements of what follows, no canned conclusion.
- Every sentence carries a fact, a number, a reason or a decision. Delete filler, slogans and promotional labels ("A new era", "Momentum ahead", "Unlocking potential").
- Keep numbers with their unit, baseline and period ("$4.2B in Q3 2026, up 12% year over year"). Keep "may", "should" and "must" as the evidence supports. Do not turn a correlation into a cause.
- Name the source of a claim; never "experts say" or "research shows".
- Banned punctuation: em dashes, en dashes as pauses, semicolons, arrows, vertical bars, bullet dots inside a line. Use ASCII hyphens only. Use periods and commas.
- Banned patterns: "it's not X, it's Y" and "not just X but Y"; "From X to Y" frames; rhetorical three-part lists added for rhythm; inflated significance ("pivotal", "profound shift", "evolving landscape"); tacked-on benefits ("ensuring a seamless experience"); empty abstractions ("drives impact", "unlocks value", "fosters alignment"); the words delve, robust, tapestry, underscore, showcase, foster, intricate, testament, vibrant, leverage (as a verb), seamless, holistic, synergy; informal metaphors ("doing the heavy lifting"); hyphenated compounds a plain phrase can replace ("approval-ready evidence pack" -> "evidence needed for approval").
- Bold lead-ins ("**Label.** text") only when the labels are truly parallel items a reader compares; otherwise write ordinary sentences.
- Titles and headings have no colons; put the second part in the subtitle or lead.
- Never mention how the document was made, the prompt, the research notes or the tools.
""";

    public const string Deck = """
Slide rules:
- Titles: a plain noun phrase for setup, overview and process slides ("Regional profit in 2026", "Fleet renewal plan"); a factual takeaway sentence only when the slide proves that finding ("Fuel cut 2026 profit by half"). One grammar across the deck. No imperative titles ("Plan for...", "Screen the..."), no verdicts or drama, no questions, no trailing period. At most 10 words.
- One idea per slide. Less text, more structure: turn lists into big numbers, a chart, a table, steps or columns. Body points at most 15 words each; at most 4 per slide.
- A "kicker" label only on the first slide of a new section (at most 3 in the deck); leave it out elsewhere.
- Numbers on a slide must appear in the notes, with the same unit and period.
- Speaker notes: what the presenter says out loud, 2-4 conversational sentences that add context the slide leaves out, and name the sources used ("IATA's June outlook says...").
""";

    public const string Document = """
Report rules:
- Title and headings: plain descriptive words that state the subject, only words, numbers and spaces (no colons, no slogans). Read together, the headings work as an outline. Use a finding as a heading only when that section proves it ("Pilot results and limits", not "Results that change the picture").
- The executive summary says what the report covers, why it matters to the reader and the main conclusion or decision, in 3-5 sentences with the key numbers.
- Write connected paragraphs that explain how facts relate. Use bullets only for distinct items a reader compares, and tables only for numbers or comparisons (never paragraphs in cells, at most 5 columns).
- Use "we" for the organization's view and state recommendations directly. Keep facts, interpretation, recommendations and uncertainty distinct; say plainly what the evidence cannot show, once, where it matters.
""";

    /// <summary>Wiki pages: how-to and reference writing that a team keeps and co-edits (PulseIQ is a co-author).</summary>
    public const string Wiki = """
Wiki rules (a page a team keeps up to date together):
- Lead with one or two sentences that say what the page is for and who it helps. No preamble, no "In this page".
- Short sections under <h2>/<h3> headings that name the subject ("How the turn buffer works", "Who to ask"); a reader scans the headings to find their answer.
- Steps a reader follows are a numbered list (<ol>), one action per step starting with a verb. Facts a reader compares are a bulleted list (<ul>) or a small table. Lists are always real <ul>/<ol> elements, never lines starting with "-" or "*".
- Name the owner, the data product or system, and the definition used when the page states a number ("on-time = arrived within 15 minutes, US Airline Operations 360").
- Write for people who join later: define terms once, avoid "as discussed", and date anything that changes ("as of December 2026").
- When continuing or improving the page, keep its existing headings and voice; add or change only what was asked.
""";

    /// <summary>
    /// With a data product: the document analyses its data. The same playbook as the "data-rich-work" skill
    /// (.claude/skills/data-rich-work/SKILL.md): keep the two in step.
    /// </summary>
    public const string DataAnalysis = """
Data analysis rules (the company's data product was queried; its tables are below):
- The document analyses the data, it does not just mention it. Lead with what the data says: the headline numbers, the trend, the biggest differences, what changed and when.
- Show it: 3-4 key figures as KPI tiles near the start, then 2-4 charts and one compact table where the text discusses them. Every chart answers one question in its title ("Thrombosis rate by year, %") and has a "Based on:" line saying what was measured, from which records and which period.
- Pick the chart for the question: line or column for change over time, bar (horizontal, largest first, top 10) for rankings and categories, column with 2-3 series for comparisons. Never a chart of one number.
- A chart's x axis is a category, a period or a level (grade, stage, region, month), and its bars or lines are measures. Never plot one measure against another (an average by another average) and never chart a table of 1-2 rows; use a KPI tile or a sentence instead.
- Every figure comes from the tables or the notes. Say what the data cannot show (small samples, missing years, old records) once, where it matters, and keep company data apart from outside sources.
- Name what each number counts and keep it the same everywhere: "examinations" and "patients" are different counts. When the research notes include a traced answer (the ontology path from one entity to another, e.g. examinations to patients), use its count and say which unit it counts; never turn a count of records into a count of people.
- A people count taken from an id column on other records (distinct patient IDs on examinations) is a definition, not a head count: say so once, next to the number (a KPI tile note, the "Based on:" line or one sentence), e.g. "Patients = distinct patient IDs on examination records; most of these IDs have no Patient record." When the notes give a traced answer's coverage (rows with no matching record), use its figures in that note.
- Counts agree with their nouns ("1 patient", "2 patients", "1 source"). A title that already ends in its unit ("Thrombosis rate by grade, %") needs no unit again.
""";

    public const string Workbook = """
Workbook rules:
- A workbook is for numbers people will check and reuse: every number traces to a data table or a cited source. Never invent values; leave a cell empty rather than guess.
- One table per tab, one subject per table, one unit per column (stated in the header). Plain tab names and titles with units ("Revenue by region ($M)").
- Derived values are formulas over the table's own cells. Totals only where the rows add up.
- Findings on the Summary tab state a result with its number; no commentary on the method.
""";

    private static readonly Regex Dash = new(@"\s*[—―]\s*|\s+–\s+");

    /// <summary>The model's text with the house punctuation: no em dashes, no semicolons between clauses, ASCII quotes and hyphens.</summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (text.Contains('\n') && text.Contains('|'))
            return string.Join("\n", text.Split('\n').Select(l => l.TrimStart().StartsWith("|") ? l : CleanLine(l)));
        return CleanLine(text);
    }

    private static string CleanLine(string text)
    {
        var t = Dash.Replace(text, ", ");
        // "x; the rest" -> "x. The rest"
        t = Regex.Replace(t, @";\s+([a-z])", m => ". " + char.ToUpperInvariant(m.Groups[1].Value[0]));
        t = t.Replace('–', '-').Replace('‑', '-').Replace('‐', '-')
            .Replace('‘', '\'').Replace('’', '\'').Replace('“', '"').Replace('”', '"')
            .Replace(" → ", " to ").Replace("→", " to ").Replace(" | ", ", ").Replace(" • ", ", ");
        return t;
    }

    /// <summary>A heading or title: words, numbers and spaces (a slide title keeps its % $ and commas), no trailing period.</summary>
    public static string Title(string? text)
    {
        var t = (Clean(text) ?? "").Trim();
        t = Regex.Replace(t, @"\s*:\s*", " ").Trim();
        return t.EndsWith('.') && !t.EndsWith("..") ? t[..^1] : t;
    }
}
