using System.Globalization;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>A data step's result as the figure check sees it: its columns, rows and the warehouse figures over the full result.</summary>
public sealed class ResearchStepTable
{
    public int Number { get; init; }
    public IReadOnlyList<string> Columns { get; init; } = Array.Empty<string>();
    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; init; } = Array.Empty<IReadOnlyList<object?>>();
    /// <summary>"Computed in the warehouse over the FULL result ...: col: total 750, ..." (null when none).</summary>
    public string? Stats { get; init; }
}

/// <summary>
/// Deterministic checks on the report's key figures after the writer produced it: a share's denominator must be the total
/// of the step it cites, and when two data steps count the same thing differently the preferred one is chosen by a rule
/// (the full count: the larger total, ties to the lower step number), never by the writer. The disagreement text is made
/// to say the same thing.
/// </summary>
public static class DeepResearchFigures
{
    private static readonly Regex RateColumn = new(@"(^|_)(rate|share|ratio|pct|percent|percentage)($|_)", RegexOptions.IgnoreCase);
    private static readonly Regex IdColumn = new(@"(^|_)(id|lat|latitude|lon|lng|longitude|year|month|day)$", RegexOptions.IgnoreCase);
    private static readonly Regex Number = new(@"\d[\d,]*(?:\.\d+)?");

    /// <summary>
    /// The step's main count: the first numeric column (not a rate, an id, a coordinate or a date part) whose values are whole
    /// numbers, or failing that the first numeric one. Null when the step has none.
    /// </summary>
    public static int? MainColumn(ResearchStepTable t)
    {
        int? firstNumeric = null;
        for (var c = 0; c < t.Columns.Count; c++)
        {
            var name = t.Columns[c] ?? "";
            if (RateColumn.IsMatch(name) || IdColumn.IsMatch(name)) continue;
            var values = Column(t, c);
            if (values.Count == 0) continue;
            firstNumeric ??= c;
            if (values.All(v => Math.Abs(v - Math.Round(v)) < 1e-9)) return c;
        }
        return firstNumeric;
    }

    /// <summary>
    /// The step's total: the warehouse total of its main count over the full result when given, else the sum of the column
    /// (one row: the value itself).
    /// </summary>
    public static double? Total(ResearchStepTable t)
    {
        if (MainColumn(t) is not { } c) return null;
        var name = t.Columns[c];
        var m = Regex.Match(t.Stats ?? "", $@"(?:^|[\s;:(]){Regex.Escape(name)}: total (-?\d[\d,]*(?:\.\d+)?)", RegexOptions.IgnoreCase);
        if (m.Success && double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var w)) return w;
        var values = Column(t, c);
        return values.Count == 0 ? null : values.Sum();
    }

    /// <summary>
    /// Which of several data steps that count the same thing is preferred: the full count (the larger total, so nothing is
    /// filtered out), and on a tie the lower step number. The same inputs always give the same step.
    /// </summary>
    public static int? Preferred(IEnumerable<ResearchStepTable> steps) =>
        steps.Select(s => (s.Number, Total: Total(s))).Where(x => x.Total != null)
            .OrderByDescending(x => x.Total).ThenBy(x => x.Number).Select(x => (int?)x.Number).FirstOrDefault();

    /// <summary>
    /// Checks every share among the key figures against its cited step's total and fixes the ones that disagree; then makes
    /// the "Where sources disagree" entries that compare data steps state the totals and the preferred step. Returns the
    /// figures it corrected (checked against the step totals, so they need not appear as a cell) and a log line per change.
    /// </summary>
    public static (HashSet<ChatResearchService.KeyFigure> Verified, List<string> Changes) Reconcile(ChatResearchService.Report report,
        IReadOnlyList<ResearchStepTable> steps)
    {
        var verified = new HashSet<ChatResearchService.KeyFigure>();
        var changes = new List<string>();
        var byNumber = steps.GroupBy(s => s.Number).ToDictionary(g => g.Key, g => g.First());
        var pairs = new List<(int A, int B)>();
        var restated = new Dictionary<string, string>();
        var corrections = new List<(string Was, string Sentence)>();

        foreach (var f in report.KeyFigures)
        {
            if (!byNumber.TryGetValue(f.Step, out var cited)) continue;
            if (!DeepResearchRules.TryParse(f.Value, out var p, out var tol, out var percent) || !percent || p <= 0) continue;
            if (Total(cited) is not { } citedTotal || citedTotal <= 0) continue;

            bool Fits(double n, double total) => total > 0 && Math.Abs(n / total * 100 - p) <= tol;

            // the numerators that are strongly tied to this figure: the count on the row holding the share, numbers in its note
            var (rowCounts, shareColumn) = Linked(cited, p, tol);
            var noted = NoteShare(f.Note);
            var strong = rowCounts.Concat(NoteNumbers(f.Note)).Where(n => n > 0).Distinct().ToList();
            var check = strong.Count > 0 ? strong : WholeCells(cited).Where(n => n > 0).Distinct().ToList();
            if (check.Any(n => Fits(n, citedTotal))) continue; // consistent: left as written
            // only a share of a total is checked further (a column of shares, or a note "387 of 747"); a change or a rate is not
            if (!shareColumn && noted == null) continue;

            var before = $"{f.Value} (step {f.Step})";
            // which total was really used? another data step's, with a numerator tied to the figure
            var used = strong.SelectMany(n => steps.Where(s => s.Number != cited.Number && Total(s) is { } t && Fits(n, t)).Select(s => (n, s)))
                .OrderBy(x => x.s.Number).FirstOrDefault();
            var other = used.s;
            if (other != null)
                pairs.Add((Math.Min(cited.Number, other.Number), Math.Max(cited.Number, other.Number)));
            if (other != null && SameThing(cited, other) && Preferred(new[] { cited, other }) == other.Number)
            {
                // the share is of the preferred full count: cite the step whose total it is, and say where the count comes from
                f.Step = other.Number;
                f.Note = AddNote(f.Note, $"{Count(used.n)} of {Count(Total(other)!.Value)} (step {other.Number} total); {Count(used.n)} from step {cited.Number}");
                changes.Add($"Key figure {f.Label}: {before} is a share of step {other.Number}'s total {Count(Total(other)!.Value)} -> cites step {other.Number}");
            }
            else
            {
                // the share used another total (a smaller, filtered step, or one no step shows): recompute it on the cited step's own total
                var n = other != null ? used.n : rowCounts.Concat(noted is { } x ? new[] { x.Count } : Array.Empty<double>()).FirstOrDefault(c => c > 0 && c <= citedTotal);
                if (n <= 0) continue;
                var was = f.Value.Trim();
                f.Value = Percent(n / citedTotal * 100, f.Value);
                if (was != f.Value)
                {
                    restated[was] = f.Value;
                    corrections.Add((was, $"Key-figure check: {f.Label} is {f.Value} ({Count(n)} of {Count(citedTotal)}, step {cited.Number}), not {was}."));
                }
                var of = $"{Count(n)} of {Count(citedTotal)}";
                if (!(f.Note ?? "").Contains(of)) f.Note = AddNote(f.Note, $"{of} (step {cited.Number} total)");
                changes.Add($"Key figure {f.Label}: {before} was not {Count(n)} of step {cited.Number}'s total {Count(citedTotal)} -> {f.Value}");
            }
            verified.Add(f);
        }

        // the report's own text says the recomputed share, not the one the tile no longer shows
        if (restated.Count > 0)
        {
            // one pass, so a value restated twice is never replaced again
            var any = new Regex($@"(?<![\d.])(?:{string.Join("|", restated.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape))})");
            string Say(string t) => any.Replace(t ?? "", m => restated[m.Value]);
            report.Answer = Say(report.Answer);
            foreach (var sec in report.Sections) { sec.Text = Say(sec.Text); foreach (var b in sec.Bullets) b.Text = Say(b.Text); }
            foreach (var b in report.Findings) b.Text = Say(b.Text);
            // a comparison may quote the old share next to a document's figure: it keeps its words and gets the correction
            foreach (var c in report.CrossChecks)
                foreach (var (was, sentence) in corrections)
                    if (Regex.IsMatch(c.Text ?? "", $@"(?<![\d.]){Regex.Escape(was)}") && !(c.Text ?? "").Contains(sentence))
                        c.Text = $"{c.Text?.TrimEnd()} {sentence}".Trim();
        }

        // the disagreement entries: every "differ" entry that cites two or more data steps, and every pair a fix exposed
        var mentioned = new HashSet<(int, int)>();
        foreach (var c in report.CrossChecks.Where(c => c.Status == "differ"))
        {
            var data = c.Steps.Distinct().Where(byNumber.ContainsKey).OrderBy(n => n).Select(n => byNumber[n]).Where(s => Total(s) != null).ToList();
            if (data.Count < 2) continue;
            for (var i = 0; i < data.Count; i++) for (var j = i + 1; j < data.Count; j++) mentioned.Add((data[i].Number, data[j].Number));
            var text = Consistent(c.Text, byNumber);
            var rule = TotalsSentence(data);
            if (text + " " + rule != c.Text) changes.Add($"Disagreement on steps {string.Join(", ", data.Select(d => d.Number))} restated with the preferred-source rule");
            c.Text = string.IsNullOrWhiteSpace(text) ? rule : $"{text} {rule}";
        }
        foreach (var (a, b) in pairs.Distinct().Where(x => !mentioned.Contains(x)))
        {
            var data = new[] { byNumber[a], byNumber[b] };
            report.CrossChecks.Add(new ChatResearchService.CrossCheck { Status = "differ", Steps = new() { a, b }, Text = TotalsSentence(data) });
            changes.Add($"Disagreement on steps {a}, {b} added");
        }
        return (verified, changes);
    }

    /// <summary>
    /// What a step counts: the head noun of its main count column ("Total Hero Power Entries" -> entry, "superhero_count" ->
    /// superhero, "heroes_with_publisher" -> hero, "number_of_orders" -> order). Empty when the name says nothing ("n", "count").
    /// </summary>
    public static string Counts(ResearchStepTable t)
    {
        if (MainColumn(t) is not { } c) return "";
        var words = Regex.Matches(Regex.Replace(t.Columns[c] ?? "", "([a-z])([A-Z])", "$1 $2").ToLowerInvariant(), "[a-z]+").Select(m => m.Value).ToList();
        string[] filler = { "total", "totals", "count", "counts", "cnt", "num", "number", "n", "sum", "of", "distinct", "unique", "the", "amount" };
        var cut = words.FindIndex(w => w is "with" or "without" or "per" or "by" or "in" or "for" or "having" or "from" or "on" or "that");
        // "number of orders": the thing counted comes after "of"
        var lead = words.TakeWhile(w => filler.Contains(w)).Count();
        var core = words.Skip(lead).Take((cut < 0 ? words.Count : cut) - lead).Where(w => !filler.Contains(w)).ToList();
        if (core.Count == 0) return "";
        var w = core[^1];
        return w.EndsWith("ies") && w.Length > 4 ? w[..^3] + "y" : w.EndsWith("es") && w.Length > 4 && !w.EndsWith("ses") ? w[..^2] : w.EndsWith('s') && !w.EndsWith("ss") ? w[..^1] : w;
    }

    /// <summary>Do two steps count the same thing? Unknown (a bare "n") counts as the same; "superhero" and "hero" are the same.</summary>
    public static bool SameThing(ResearchStepTable a, ResearchStepTable b)
    {
        var x = Counts(a);
        var y = Counts(b);
        return x == "" || y == "" || x == y || x.EndsWith(y) || y.EndsWith(x);
    }

    /// <summary>
    /// The deterministic statement of the totals, the preferred step and what the shares are of. A preferred source is only
    /// named among steps that count the same thing (power entries are never "preferred" over a count of heroes).
    /// </summary>
    public static string TotalsSentence(IReadOnlyList<ResearchStepTable> data)
    {
        if (data.Any(a => data.Any(b => !SameThing(a, b))))
            return $"{Capital(Join(data.OrderBy(d => d.Number).Select(d => $"step {d.Number} totals {Count(Total(d)!.Value)} ({Humanize(d)})")))}. " +
                   "These count different things, so neither is preferred. Each key-figure share is of the total of the step it cites.";
        var totals = data.Select(d => (d.Number, Total: Total(d)!.Value)).OrderBy(x => x.Number).ToList();
        if (totals.Select(t => t.Total).Distinct().Count() == 1)
            return $"Steps {Join(totals.Select(t => t.Number.ToString(CultureInfo.InvariantCulture)))} {(totals.Count == 2 ? "both" : "all")} total {Count(totals[0].Total)}.";
        var preferred = Preferred(data)!.Value;
        var top = totals.First(t => t.Number == preferred);
        return $"{Capital(Join(totals.Select(t => $"step {t.Number} totals {Count(t.Total)}")))}. " +
               $"Preferred: step {preferred} ({Count(top.Total)}), the full count (the larger total, nothing filtered out). " +
               "Each key-figure share is of the total of the step it cites.";
    }

    /// <summary>
    /// The writer's disagreement text without the sentences the code now states: which source is preferred, and a count it
    /// attributes to a data step that the step's result does not hold.
    /// </summary>
    public static string Consistent(string text, IReadOnlyDictionary<int, ResearchStepTable> steps)
    {
        var sentences = Regex.Split(text ?? "", @"(?<=[.!?])\s+(?=[A-Z(""'])").Where(s => !string.IsNullOrWhiteSpace(s));
        var keep = sentences.Where(s =>
        {
            if (Regex.IsMatch(s, @"\b(prefer\w*|more reliable|more accurate|should be (used|trusted)|to be trusted|trust\w*)\b", RegexOptions.IgnoreCase)) return false;
            foreach (var (value, step) in Attributions(s))
                if (steps.TryGetValue(step, out var t) && !DeepResearchRules.Traceable(value, t.Rows, t.Stats) && !Near(value, Total(t))) return false;
            return true;
        });
        return string.Join(" ", keep).Trim();
    }

    // "747 in step 1", "747 heroes in step 1", "step 1 (747", "step 1: 747", "step 1 counts 747"
    private static IEnumerable<(string Value, int Step)> Attributions(string sentence)
    {
        foreach (Match m in Regex.Matches(sentence, @"(\d[\d,]*(?:\.\d+)?%?)\s+(?:[A-Za-z\-]+\s+){0,3}?in step (\d+)", RegexOptions.IgnoreCase))
            yield return (m.Groups[1].Value, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        foreach (Match m in Regex.Matches(sentence, @"step (\d+)\s*(?:\(|:|,)?\s*(?:has|shows|counts|totals|gives|returns|of)?\s*(\d[\d,]*(?:\.\d+)?%?)(?![\d.])", RegexOptions.IgnoreCase))
            yield return (m.Groups[2].Value, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    private static bool Near(string value, double? total) =>
        total != null && DeepResearchRules.TryParse(value, out var v, out var tol, out var pct) && !pct && Math.Abs(v - total.Value) <= tol;

    /// <summary>
    /// The counts on the rows of the cited step whose share cell equals the figure (the main count first), and whether that
    /// cell's column is a column of shares of one total (its shares add up to the whole, or every row's count / share gives
    /// the same total).
    /// </summary>
    private static (List<double> Counts, bool ShareColumn) Linked(ResearchStepTable t, double p, double tol)
    {
        var main = MainColumn(t);
        var counts = new List<double>();
        var share = false;
        foreach (var row in t.Rows)
        {
            var hit = row.Select((v, i) => (v, i)).FirstOrDefault(x => x.i != main && Num(x.v) is { } d && (Math.Abs(d - p) <= tol || Math.Abs(d * 100 - p) <= tol));
            if (hit == default) continue;
            if (main is { } m && m < row.Count && Num(row[m]) is { } mc) counts.Add(mc);
            for (var c = 0; c < row.Count; c++)
                if (c != main && c < t.Columns.Count && !RateColumn.IsMatch(t.Columns[c] ?? "") && !IdColumn.IsMatch(t.Columns[c] ?? "")
                    && Num(row[c]) is { } n && Math.Abs(n - Math.Round(n)) < 1e-9)
                    counts.Add(n);
            share |= main != null && IsShareColumn(t, hit.i, main.Value);
        }
        return (counts, share);
    }

    private static bool IsShareColumn(ResearchStepTable t, int rate, int count)
    {
        var pairs = t.Rows.Where(r => rate < r.Count && count < r.Count).Select(r => (R: Num(r[rate]), N: Num(r[count])))
            .Where(x => x.R != null && x.N != null).Select(x => (R: x.R!.Value, N: x.N!.Value)).ToList();
        if (pairs.Count == 0) return false;
        var scale = pairs.Max(x => x.R) > 1.0001 ? 100.0 : 1.0;
        var sum = pairs.Sum(x => x.R) / scale;
        if (pairs.Count > 1 && Math.Abs(sum - 1) <= 0.05) return true;
        // rows big enough for the rounding not to matter: count / share is the same total on each
        var big = pairs.Where(x => x.R / scale >= 0.05 && x.N > 0).Select(x => x.N / (x.R / scale)).ToList();
        if (big.Count < 2) return false;
        var mid = big.OrderBy(x => x).ElementAt(big.Count / 2);
        return big.All(d => Math.Abs(d - mid) <= 0.02 * mid);
    }

    /// <summary>"387 of 747" in a figure's note: the count and the total the writer says the share is of.</summary>
    private static (double Count, double Of)? NoteShare(string? note)
    {
        var m = Regex.Match(note ?? "", @"(\d[\d,]*(?:\.\d+)?)\s+(?:[A-Za-z]+\s+){0,2}?(?:of|out of|/)\s+(\d[\d,]*(?:\.\d+)?)");
        if (!m.Success) return null;
        double D(string x) => double.Parse(x.Replace(",", ""), CultureInfo.InvariantCulture);
        return (D(m.Groups[1].Value), D(m.Groups[2].Value));
    }

    private static IEnumerable<double> WholeCells(ResearchStepTable t)
    {
        for (var c = 0; c < t.Columns.Count; c++)
        {
            if (RateColumn.IsMatch(t.Columns[c] ?? "") || IdColumn.IsMatch(t.Columns[c] ?? "")) continue;
            foreach (var v in Column(t, c)) if (Math.Abs(v - Math.Round(v)) < 1e-9) yield return v;
        }
    }

    private static IEnumerable<double> NoteNumbers(string? note) =>
        Number.Matches(note ?? "").Select(m => double.TryParse(m.Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0);

    private static List<double> Column(ResearchStepTable t, int c) =>
        t.Rows.Where(r => c < r.Count).Select(r => Num(r[c])).Where(d => d != null).Select(d => d!.Value).ToList();

    private static double? Num(object? v)
    {
        if (v == null || v is bool) return null;
        var s = Convert.ToString(v, CultureInfo.InvariantCulture)?.Replace(",", "").Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static string Percent(double value, string original)
    {
        var m = Regex.Match(original, @"\.(\d+)\s*%");
        var decimals = m.Success ? m.Groups[1].Value.Length : 0;
        return value.ToString("F" + decimals, CultureInfo.InvariantCulture) + "%";
    }

    private static string Count(double v) =>
        Math.Abs(v - Math.Round(v)) < 1e-9 ? v.ToString("N0", CultureInfo.InvariantCulture) : v.ToString("N2", CultureInfo.InvariantCulture);

    private static string AddNote(string? note, string add) => string.IsNullOrWhiteSpace(note) ? add : $"{note.Trim()}; {add}";

    private static string Join(IEnumerable<string> parts)
    {
        var l = parts.ToList();
        return l.Count <= 1 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1];
    }

    private static string Humanize(ResearchStepTable t) =>
        MainColumn(t) is { } c ? Regex.Replace(t.Columns[c] ?? "", "[_]+", " ").Trim().ToLowerInvariant() : "count";

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
