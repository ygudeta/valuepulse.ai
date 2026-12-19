using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.API.Services.BoardDelivery;

/// <summary>
/// A dashboard as a WorkIQ deck (the data-rich-work rules: KPI tiles, native charts filled from query results, a
/// compact table, every visual titled with what it shows and a "Based on" line). Built from the board's own widgets
/// after their queries ran, so every number is the board's; no AI writes any figure. The same deck becomes the
/// PowerPoint (WorkFiles.Pptx, native editable charts), the PDF and the slide images (WorkIQ's slide view).
/// </summary>
public static class BoardDeck
{
    private const int MaxBars = 10;
    private const int MaxPoints = 36;
    private const int MaxTableRows = 8;

    /// <summary>The median of sorted values: the middle one, or the mean of the middle two for an even count.</summary>
    public static double Median(IReadOnlyList<double> sorted) =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;

    public static WorkDoc Build(BoardVertex board, string? filterNote = null)
    {
        var widgets = board.Widgets ?? new();
        var pages = board.Pages is { Count: > 0 } ? board.Pages.Select(p => (Id: (string?)p.Id, Name: p.Name)).ToList() : new() { ((string?)null, (string?)null) };
        var first = pages[0].Id;
        bool OnPage(WidgetCommon w, string? page) =>
            page == null || w.Page == page || ((string.IsNullOrEmpty(w.Page) || !pages.Any(p => p.Id == w.Page)) && page == first);

        var date = DateTime.UtcNow.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        // filtered: the board's AI text (headline, takeaways, chart findings) was written from the unfiltered data and
        // would contradict the filtered numbers beside it ("82.6% female" next to Sex = M), so it is left out; the
        // description and cautions stay unless they quote a figure
        var filtered = filterNote != null;
        string? Fit(string? text) => !filtered || text == null || !Regex.IsMatch(text, @"\d") ? text : null;
        var headline = filtered ? null : Headline(board.Analysis);
        var description = Fit(board.Description);
        var doc = new WorkDoc
        {
            Kind = "deck",
            Format = "pptx",
            Title = board.Name ?? "Dashboard",
            Subtitle = Clip(description ?? headline, 160),
            Date = date,
            Summary = headline,
        };
        doc.Slides.Add(new WorkSlide { Layout = "cover", Title = board.Name ?? "Dashboard", Lead = Clip(description ?? headline, 160) });

        // the analyst's verdict and cautions, when the board has them
        // filtered: only cautions about how the data was collected (a feed change) hold for any slice; one about what
        // the unfiltered data shows ("SLE concentrates diagnosis counts") may not be true of the filtered rows
        var cautions = Cautions(board.Analysis, feedOnly: filtered).Select(Fit).Where(c => c != null).Cast<string>().ToList();
        if (headline != null || cautions.Count > 0 || filterNote != null)
        {
            var bullets = new List<string>();
            // the title already says "Filtered to …" when there is no headline (filtered decks have none)
            if (filterNote != null && headline != null) bullets.Add($"Filtered to {filterNote}.");
            bullets.AddRange(cautions.Take(3));
            doc.Slides.Add(new WorkSlide
            {
                Layout = "bullets",
                Kicker = "Summary",
                Title = Clip(headline ?? (filtered ? $"Filtered to {filterNote}" : "What this dashboard shows"), 150),
                Bullets = bullets.Count > 0 ? bullets : null,
            });
        }

        var definitions = new List<string>();
        foreach (var (pageId, pageName) in pages)
        {
            var onPage = widgets.Where(w => OnPage(w, pageId)).OrderBy(w => w.Grid?.Y ?? 0).ThenBy(w => w.Grid?.X ?? 0).ToList();
            var header = onPage.FirstOrDefault(w => w.LayoutRole == "StoryHeader");
            var footer = onPage.FirstOrDefault(w => w.LayoutRole == "StoryFooter");
            // the board's headline is already on the summary slide
            var takeaways = filtered ? new List<string>() : Items(HtmlOf(header)).Where(t => headline == null || !Same(t, headline)).ToList();
            // a takeaway that is also a chart's finding titles that chart's slide, not the KPI slide too
            var findings = onPage.Select(w => Finding(w.Insight)).Where(f => f != null).Cast<string>().ToList();
            takeaways = takeaways.Where(t => !findings.Any(f => Same(Finding(t) ?? t, f))).ToList();
            // "Data: Jan 2024 – Dec 2025 · Source: Airline 360" is the header's small print
            var meta = Plain(Regex.Match(HtmlOf(header) ?? "", @"<small[^>]*>(.*?)</small>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value);
            var period = Regex.Match(meta, @"Data:\s*(.+?)\s*(?:·|Source:|$)").Groups[1].Value.Trim();
            var source = Regex.Match(meta, @"Source:\s*(.+?)\s*$").Groups[1].Value.Trim();
            definitions.AddRange(Items(HtmlOf(footer)));
            var kicker = string.IsNullOrWhiteSpace(pageName) ? null : pageName;

            // KPI tiles: the page's headline numbers, with their change vs the previous period
            var kpis = onPage.OfType<WidgetKpi>().Where(k => BoardDeliveryService.Num(k.Option?.Value) != null).ToList();
            for (var i = 0; i < kpis.Count; i += 4)
            {
                var chunk = kpis.Skip(i).Take(4).ToList();
                doc.Slides.Add(new WorkSlide
                {
                    Layout = "stats",
                    Kicker = kicker,
                    Title = Clip(i == 0 && takeaways.Count > 0 ? takeaways[0] : string.IsNullOrWhiteSpace(pageName) ? "Key figures" : $"{pageName} at a glance", 150),
                    Stats = chunk.Select(k => new WorkStat
                    {
                        Value = BoardDeliveryService.Fmt(BoardDeliveryService.Num(k.Option?.Value), k.Option?.Format),
                        Label = k.Name ?? "",
                        Note = BoardDeliveryService.ChangeText(k),
                    }).ToList(),
                    Bullets = i == 0 ? takeaways.Skip(1).Take(2).ToList() : null,
                });
            }

            foreach (var w in onPage)
            {
                var slide = w switch
                {
                    WidgetChart c => ChartSlide(c, kicker, period, source, filtered),
                    WidgetTable t => TableSlide(t, kicker, period, source, filtered),
                    WidgetMap mp => MapSlide(mp, kicker, period, source, filtered),
                    _ => null,
                };
                if (slide != null) doc.Slides.Add(slide);
            }
        }

        var defs = definitions.Distinct().Take(5).ToList();
        if (defs.Count > 0)
            doc.Slides.Add(new WorkSlide { Layout = "bullets", Kicker = "Definitions", Title = "About these numbers", Bullets = defs });
        doc.Slides.Add(new WorkSlide
        {
            Layout = "closing",
            Title = board.Name ?? "Dashboard",
            Lead = filtered ? $"Numbers from the dashboard's saved queries, run {date}, filtered to {filterNote}." : $"Numbers from the dashboard's saved queries, run {date}.",
        });
        return doc;
    }

    // ---------------------------------------------------------------- slides

    private static WorkSlide? ChartSlide(WidgetChart w, string? kicker, string period, string source, bool filtered = false)
    {
        var view = Element(w.View);
        if (view is not { ValueKind: JsonValueKind.Object } || !view.Value.TryGetProperty("dataset", out var ds) || ds.ValueKind != JsonValueKind.Object) return null;
        var dims = ds.TryGetProperty("dimensions", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray().ToList() : new();
        var rows = ds.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Select(r => r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().ToList() : new()).ToList() : new();
        // one row is still a chart: a filter can leave a single category (a pie by sex, filtered to one sex)
        if (dims.Count < 2 || rows.Count < 1) return null;
        var viewType = view.Value.TryGetProperty("type", out var vt) ? vt.ToString().ToLowerInvariant() : "";
        string Name(JsonElement x) => Pretty(Str(x, "displayName") ?? Str(x, "name") ?? "");
        // a rate stored 0-1 without a format (on_time, load_factor, share) reads as a percent
        string? Format(JsonElement x)
        {
            var f = Str(x, "format");
            if (!string.IsNullOrWhiteSpace(f) && f != "number") return f;
            var i = dims.IndexOf(x);
            var vals = rows.Select(r => i >= 0 && i < r.Count ? Number(r[i]) : null).Where(v => v != null).Select(v => v!.Value).ToList();
            return vals.Count > 0 && vals.All(v => v is >= 0 and <= 1) && Regex.IsMatch(Str(x, "name") ?? "", "rate|share|pct|percent|on.?time|factor|ratio", RegexOptions.IgnoreCase) ? "percent" : f;
        }

        // categories: the first column; measures: the numeric columns after it (up to 3 on one scale)
        var measures = Enumerable.Range(1, dims.Count - 1)
            .Where(i => (Str(dims[i], "type") ?? "number") == "number" && rows.Any(r => i < r.Count && Number(r[i]) != null))
            .ToList();
        if (measures.Count == 0 || viewType is "sankey" or "graph" or "scatter" or "heatmap" or "sunburst" or "tree")
            return TableOf(w, kicker, dims.Select(Name).ToList(), rows.Select(r => r.Select(Cell).ToList()).ToList(), period, source, filtered);
        var time = viewType is "line" or "area" || IsTime(rows.Select(r => r.Count > 0 ? Cell(r[0]) : "").ToList());
        var lead = measures[0];
        var leadMax = rows.Max(r => Math.Abs(Number(lead < r.Count ? r[lead] : default) ?? 0));
        // a second measure on another scale (flights vs on-time %) can't share the axis: it is mentioned beside the chart
        var together = measures.Where(i => i == lead || SameScale(leadMax, rows.Max(r => Math.Abs(Number(i < r.Count ? r[i] : default) ?? 0)), Format(dims[i]), Format(dims[lead]))).Take(3).ToList();
        var apart = measures.Except(together).ToList();

        var pairs = rows.Select(r => (Cat: Category(r.Count > 0 ? r[0] : default), Row: r)).ToList();
        if (time) pairs = pairs.TakeLast(MaxPoints).ToList();
        else pairs = pairs.OrderByDescending(p => Number(lead < p.Row.Count ? p.Row[lead] : default) ?? double.MinValue).Take(MaxBars).ToList();
        var pct = Format(dims[lead]) == "percent";
        var chart = new WorkChart
        {
            Type = time ? "line" : pairs.Count > 6 || pairs.Any(p => p.Cat.Length > 14) ? "bar" : "column",
            Title = w.Name,
            Unit = pct || Format(dims[lead]) == "percent100" ? "%" : Format(dims[lead]) == "currency" ? "$" : null,
            Categories = pairs.Select(p => p.Cat).ToList(),
            Series = together.Select(i => new WorkSeries
            {
                Name = Name(dims[i]),
                Values = pairs.Select(p => Number(i < p.Row.Count ? p.Row[i] : default) is { } v ? (double?)Math.Round(Format(dims[i]) == "percent" ? v * 100 : v, 4) : null).ToList(),
            }).ToList(),
        };

        var finding = filtered ? null : Finding(w.Insight);
        var notes = new List<string>();
        if (finding != null && Clip(finding, 150) != Title(w, finding)) notes.Add(finding);
        AddSignals(w, chart, notes, dims, pairs.Select(p => p.Row).ToList(), together, Name, Format, pct, lead);
        foreach (var i in apart.Take(1))
        {
            var last = pairs.LastOrDefault(p => i < p.Row.Count && Number(p.Row[i]) != null);
            if (last.Row != null)
                notes.Add($"{Name(dims[i])}: {BoardDeliveryService.Fmt(Number(last.Row[i]), Format(dims[i]))} in {last.Cat} (shown on the dashboard on its own axis).");
        }
        notes.Add(BasedOn(together.Select(i => Name(dims[i])), Name(dims[0]), time ? null : $"top {pairs.Count}", period, source));
        return new WorkSlide { Layout = "chart", Kicker = kicker, Title = Title(w, finding), Chart = chart, Bullets = notes };
    }

    /// <summary>
    /// The widget's target, reference lines and colour rules on the exported chart: each as a labelled series (a flat line
    /// on a time chart), each ruled category with its icon in front, and a note per rule with its icon, text and count.
    /// </summary>
    private static void AddSignals(WidgetCommon w, WorkChart chart, List<string> notes, List<JsonElement> dims, List<List<JsonElement>> rows,
        List<int> together, Func<JsonElement, string> name, Func<JsonElement, string?> format, bool pct, int lead)
    {
        var d = w.Display;
        var scale = pct ? 100.0 : 1.0;
        double? At(List<JsonElement> row, int i) => i >= 0 && i < row.Count ? Number(row[i]) : null;
        int Col(string? measure) => measure == null ? -1 : dims.FindIndex((x) => Str(x, "name") == measure || name(x) == measure);
        // a target typed the way it reads ("85" on a percentage) is in the data's own units (0.85)
        double InUnits(double v) => pct && v > 1.5 ? v / 100 : v;
        var goalCol = Col(DeckSignals.GoalMeasure(d));
        double? Goal(List<JsonElement> row) => goalCol > 0 ? At(row, goalCol) : d?.Goal is { } g ? InUnits(g) : null;
        double? RefOf(DeckRule r, List<JsonElement> row) => r.Of == null ? null : r.Of == "goal" ? Goal(row) : At(row, Col(r.Of));

        var leadValues = rows.Select(r => At(r, lead)).ToList();
        double? Round(double? v) => v is { } x ? Math.Round(x * scale, 4) : null;
        void Line(string label, Func<int, double?> value) =>
            chart.Series.Add(new WorkSeries { Name = label, Values = rows.Select((_, i) => Round(value(i))).ToList(), Reference = true });
        var fmt = format(dims[lead]);

        // target: a fixed number or another measure of the widget (that measure is then a series already)
        if (goalCol > 0 && !together.Contains(goalCol)) Line($"Target ({name(dims[goalCol])})", i => Goal(rows[i]));
        else if (goalCol <= 0 && d?.Goal is { } fixedGoal)
        {
            var g = InUnits(fixedGoal);
            Line($"{(string.IsNullOrWhiteSpace(d.GoalLabel) ? "Target" : d.GoalLabel)} {BoardDeliveryService.Fmt(g, fmt)}", _ => g);
            notes.Add($"Target: {BoardDeliveryService.Fmt(g, fmt)}.");
        }
        var known = leadValues.Where(v => v != null).Select(v => v!.Value).OrderBy(v => v).ToList();
        if (known.Count > 0)
        {
            if (DeckSignals.Analytic(d, "average")) { var a = known.Average(); Line($"Average {BoardDeliveryService.Fmt(a, fmt)}", _ => a); }
            if (DeckSignals.Analytic(d, "median")) { var m = Median(known); Line($"Median {BoardDeliveryService.Fmt(m, fmt)}", _ => m); }
        }
        if (DeckSignals.Constant(d) is { } c)
        {
            var k = InUnits(c);
            Line($"{DeckSignals.ConstantLabel(d) ?? "Reference"} {BoardDeliveryService.Fmt(k, fmt)}", _ => k);
        }

        // colour rules: the first matching rule of each measure marks the category with its icon, and each rule is counted
        var rules = DeckSignals.Rules(d).Select(r => r.InDataUnits(InUnits)).ToList();
        if (rules.Count == 0) return;
        var counts = rules.Select((_, k) => k).ToDictionary(k => k, _ => new List<string>());
        var marks = new string[rows.Count];
        var tones = new string?[rows.Count];
        foreach (var i in together)
        {
            var mine = rules.Select((r, k) => (r, k)).Where(x => x.r.Measure == name(dims[i]) || x.r.Measure == Str(dims[i], "name")).ToList();
            for (var n = 0; n < rows.Count; n++)
            {
                var found = mine.FirstOrDefault(x => x.r.Matches(At(rows[n], i), x.r.Of == null ? null : RefOf(x.r, rows[n])));
                if (found.r == null) continue;
                var hit = found.r;
                counts[found.k].Add(chart.Categories[n]);
                if (i == lead) { marks[n] = DeckSignals.Glyph(hit.Icon); tones[n] = DeckSignals.ToneColor(hit.Tone); }
            }
        }
        for (var n = 0; n < marks.Length; n++)
            if (marks[n] != null) chart.Categories[n] = $"{marks[n]} {chart.Categories[n]}";
        // the rule colour on the ruled points of the lead series (first series; the icon and text stay, colour is never alone)
        if (tones.Any(t => t != null) && chart.Series.Count > 0) chart.Series[0].PointColors = tones.ToList();
        foreach (var (ix, hits) in counts)
            if (hits.Count > 0 && rules[ix] is var rule)
                notes.Add($"{rule.Signal}: {rule.Measure}, {hits.Count} of {rows.Count} ({string.Join(", ", hits.Take(4))}{(hits.Count > 4 ? "…" : "")}).");
    }

    private static WorkSlide? TableSlide(WidgetTable w, string? kicker, string period, string source, bool filtered = false)
    {
        var o = Element(w.Option);
        if (o is not { ValueKind: JsonValueKind.Object }) return null;
        var cols = o.Value.TryGetProperty("columns", out var c) && c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object ? Str(x, "displayName") ?? Str(x, "name") ?? "" : x.ToString()).ToList() : new();
        var rows = o.Value.TryGetProperty("rows", out var r) && r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Array).Select(x => x.EnumerateArray().Select(Cell).ToList()).ToList() : new();
        if (cols.Count == 0 || rows.Count == 0) return null;
        return TableOf(w, kicker, cols, rows, period, source, filtered);
    }

    private static WorkSlide TableOf(WidgetCommon w, string? kicker, List<string> cols, List<List<string>> rows, string period, string source, bool filtered = false)
    {
        var keep = Math.Min(cols.Count, 6);
        var finding = filtered ? null : Finding(w.Insight);
        var shown = DeckSignals.TableWithColors(w.Display, cols.Take(keep).ToList(),
            rows.Take(MaxTableRows).Select(r => r.Take(keep).ToList()).ToList(),
            rows.Take(MaxTableRows).Select(r => r.Take(keep).Select(PrettyValue).ToList()).ToList());
        return new WorkSlide
        {
            Layout = "table",
            Kicker = kicker,
            Title = Title(w, finding),
            Lead = BasedOn(cols.Skip(1).Take(keep - 1), cols[0], rows.Count > MaxTableRows ? $"top {MaxTableRows} of {rows.Count} rows" : null, period, source),
            Table = new WorkTable
            {
                Columns = cols.Take(keep).Select(Pretty).ToList(),
                // rule icons and texts, data bars and scales ride along in the cell text: colour is never the only signal
                Rows = shown.Rows,
                CellColors = shown.Colors,
            },
        };
    }

    /// <summary>A map as its top places by size (the number in each point's note), as a bar chart.</summary>
    private static WorkSlide? MapSlide(WidgetMap w, string? kicker, string period, string source, bool filtered = false)
    {
        var o = Element(w.Option);
        if (o is not { ValueKind: JsonValueKind.Object } || !o.Value.TryGetProperty("static", out var st) || st.ValueKind != JsonValueKind.Array) return null;
        var points = st.EnumerateArray().Select(p =>
        {
            var note = Plain(Str(p, "note") ?? "");
            var m = Regex.Match(note, @"^\s*([^:]+):\s*([-\d.,]+)");
            return (Name: Str(p, "name") ?? "", Label: m.Success ? m.Groups[1].Value.Trim() : "Value",
                Value: m.Success && double.TryParse(m.Groups[2].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null);
        }).Where(p => p.Value != null && p.Name.Length > 0).OrderByDescending(p => p.Value).Take(MaxBars).ToList();
        if (points.Count < 2) return null;
        var finding = filtered ? null : Finding(w.Insight);
        return new WorkSlide
        {
            Layout = "chart",
            Kicker = kicker,
            Title = Title(w, finding),
            Chart = new WorkChart
            {
                Type = "bar",
                Title = $"{w.Name}: top {points.Count}",
                Categories = points.Select(p => Clip(p.Name, 34)!).ToList(),
                Series = new() { new WorkSeries { Name = points[0].Label, Values = points.Select(p => p.Value).ToList() } },
            },
            Bullets = new List<string?> { finding != null && Clip(finding, 150) != Title(w, finding) ? finding : null, BasedOn(new[] { points[0].Label }, "location", $"top {points.Count} places on the map", period, source) }
                .Where(x => x != null).Cast<string>().ToList(),
        };
    }

    // ---------------------------------------------------------------- text

    /// <summary>The slide title says what the chart shows: its finding when it has one (a sentence, not a question), else its name.</summary>
    private static string Title(WidgetCommon w, string? finding) => Clip(finding ?? w.Name ?? "", 150)!;

    private static string? Finding(string? insight)
    {
        if (string.IsNullOrWhiteSpace(insight) || insight.Contains('?') || insight.Contains("limit to", StringComparison.OrdinalIgnoreCase)) return null;
        var first = Regex.Match(insight.Trim(), @"^.+?[.;](?=\s|$)").Value;
        return string.IsNullOrWhiteSpace(first) ? insight.Trim() : first.TrimEnd(';', ' ') + (first.EndsWith(';') ? "." : "");
    }

    private static string BasedOn(IEnumerable<string> measures, string by, string? scope, string period, string source)
    {
        var what = string.Join(", ", measures.Where(m => !string.IsNullOrWhiteSpace(m)).Select(Pretty));
        var parts = new List<string> { $"Based on: {what} by {Pretty(by).ToLowerInvariant()}" };
        if (!string.IsNullOrWhiteSpace(scope)) parts.Add(scope);
        if (!string.IsNullOrWhiteSpace(period)) parts.Add(period);
        if (!string.IsNullOrWhiteSpace(source)) parts.Add($"source {source}");
        return string.Join(" · ", parts) + ".";
    }

    private static string? Headline(object? analysis)
    {
        var a = Element(analysis);
        return a is { ValueKind: JsonValueKind.Object } && a.Value.TryGetProperty("headline", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
    }

    private static List<string> Cautions(object? analysis, bool feedOnly = false)
    {
        var a = Element(analysis);
        if (a is not { ValueKind: JsonValueKind.Object } || !a.Value.TryGetProperty("warnings", out var ws) || ws.ValueKind != JsonValueKind.Array) return new();
        return ws.EnumerateArray()
            .Where(x => !feedOnly || (x.ValueKind == JsonValueKind.Object && Str(x, "likelyCause") == "data feed"))
            .Select(x => x.ValueKind == JsonValueKind.Object ? Str(x, "title") ?? Str(x, "text") : x.ValueKind == JsonValueKind.String ? x.GetString() : null)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => $"Caution: {x}").Cast<string>().ToList();
    }

    private static string? HtmlOf(WidgetCommon? w)
    {
        if (w == null) return null;
        var j = JsonSerializer.SerializeToElement(w, w.GetType());
        return j.TryGetProperty("option", out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty("value", out var v) ? v.ToString()
            : j.TryGetProperty("Option", out o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty("Value", out v) ? v.ToString() : null;
    }

    private static bool Same(string a, string b) => Regex.Replace(a, @"\W", "").Equals(Regex.Replace(b, @"\W", ""), StringComparison.OrdinalIgnoreCase);

    private static List<string> Items(string? html) =>
        string.IsNullOrWhiteSpace(html) ? new()
            : Regex.Matches(html, @"<li[^>]*>(.*?)</li>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Select(m => Plain(m.Groups[1].Value)).Where(x => x.Length > 0).ToList();

    private static string Plain(string? html) =>
        WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html ?? "", "<[^>]+>", " "), @"\s+", " ")).Trim();

    // ---------------------------------------------------------------- values

    private static JsonElement? Element(object? o)
    {
        if (o == null) return null;
        try { return o is JsonElement je ? je : JsonSerializer.SerializeToElement(o); }
        catch { return null; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && (e.TryGetProperty(name, out var v) || e.TryGetProperty(char.ToUpperInvariant(name[0]) + name[1..], out v)) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? v.ToString() : null;

    private static double? Number(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.String when double.TryParse(e.GetString()!.Replace(",", "").Replace("$", "").TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) => v,
        _ => null,
    };

    private static string Cell(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.Number => e.GetDouble().ToString(Math.Abs(e.GetDouble()) >= 100 ? "#,0" : "#,0.##", CultureInfo.InvariantCulture),
        _ => e.ToString(),
    };

    /// <summary>"2024-01-01T00:00:00" → "Jan '24"; other values as they are.</summary>
    private static string Category(JsonElement e)
    {
        var s = Cell(e);
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) && Regex.IsMatch(s, @"^\d{4}-\d{2}")
            ? (d.Day == 1 ? d.ToString("MMM", CultureInfo.InvariantCulture) + " '" + d.ToString("yy", CultureInfo.InvariantCulture) : d.ToString("MMM d, yyyy", CultureInfo.InvariantCulture))
            : Clip(s, 40)!;
    }

    private static bool IsTime(List<string> cats) => cats.Count > 2 && cats.All(c => Regex.IsMatch(c, @"^\d{4}(-\d{2}(-\d{2})?)?"));

    private static bool SameScale(double a, double b, string? fb, string? fa) =>
        (fa == "percent") == (fb == "percent") && a > 0 && b > 0 && Math.Max(a, b) / Math.Min(a, b) < 20;

    /// <summary>"flight_route_code" → "Flight route code"</summary>
    private static string Pretty(string s)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Contains(' ')) return s ?? "";
        var words = s.Replace('_', ' ').Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        // aircraft_aircraft_type → "Aircraft type"
        words = words.Where((w, i) => i == 0 || !w.Equals(words[i - 1], StringComparison.OrdinalIgnoreCase)).ToList();
        var t = string.Join(' ', words);
        return t.Length == 0 ? s : char.ToUpperInvariant(t[0]) + t[1..];
    }

    private static string PrettyValue(string v)
    {
        // "$20,723,640.00" / "$899,982.64" → "$20,723,640" / "$899,983"
        var money = Regex.Match(v ?? "", @"^(-?)\$([\d,]+(?:\.\d+)?)$");
        if (money.Success && double.TryParse(money.Groups[2].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var m))
            return money.Groups[1].Value + "$" + m.ToString(m >= 1000 ? "#,0" : "#,0.##", CultureInfo.InvariantCulture);
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && !v!.Contains(',') && v.Contains('.') && v.Length > 6
            ? d.ToString(Math.Abs(d) >= 100 ? "#,0" : "#,0.##", CultureInfo.InvariantCulture) : v ?? "";
    }

    private static string? Clip(string? s, int n) => s == null ? null : s.Length <= n ? s : s[..(n - 1)].TrimEnd() + "…";
}
