using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.BI;

namespace ValuePulse.Backend.API.Services.BoardDelivery;

/// <summary>A colour rule of a widget (display.rules[]), as the board's front end stores it.</summary>
public sealed record DeckRule(string Measure, string Op, double? Value, double? From, double? To, string? Of, string Tone, string Icon, string Label)
{
    /// <summary>Does the value meet the rule? Missing or NaN values never match; a percentage rule needs a usable reference.</summary>
    public bool Matches(double? value, double? reference)
    {
        if (value is not { } v || double.IsNaN(v)) return false;
        var scale = 1.0;
        if (Of != null)
        {
            if (reference is not { } r || double.IsNaN(r)) return false;
            scale = r / 100.0;
        }
        if (Op == "between")
        {
            if (From is not { } a || To is not { } b) return false;
            var (lo, hi) = (Math.Min(a, b) * scale, Math.Max(a, b) * scale);
            return v >= lo && v <= hi;
        }
        if (Value is not { } t) return false;
        t *= scale;
        return Op == "above" ? v > t : Op == "below" && v < t;
    }

    /// <summary>A fixed threshold typed the way it reads ("85" on a percentage) in the data's own units; rules against another measure are unchanged.</summary>
    public DeckRule InDataUnits(Func<double, double> units) => Of != null ? this
        : this with { Value = Value is { } v ? units(v) : null, From = From is { } a ? units(a) : null, To = To is { } b ? units(b) : null };

    /// <summary>Icon and text, so the signal is never colour alone: "▼ Below target".</summary>
    public string Signal => $"{DeckSignals.Glyph(Icon)} {Label}";
}

/// <summary>
/// Targets, reference lines and colour rules in the exported deck (PDF and PowerPoint). The slide has no theme colours
/// to pick, so each ruled mark gets the rule's tone colour plus its icon and text (a "▼" before the category, a label after the table
/// value) and the target and reference lines are drawn as their own labelled series.
/// </summary>
public static class DeckSignals
{
    public static string Glyph(string icon) => icon switch
    {
        "check" => "✔", "cross" => "✖", "up" => "▲", "down" => "▼", "warn" => "⚠", _ => "●",
    };

    private static string DefaultIcon(string tone, string op) =>
        tone switch { "good" => "check", "bad" => "cross", "warn" => "warn", _ => op == "above" ? "up" : op == "below" ? "down" : "dot" };

    private static string DefaultLabel(string op, string? of)
    {
        var to = of == null ? "" : of == "goal" ? "target" : of;
        return op == "between" ? (to == "" ? "In range" : $"In range of {to}") : $"{(op == "above" ? "Above" : "Below")}{(to == "" ? "" : " " + to)}";
    }

    private static double? Num(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.String when double.TryParse(e.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) => v,
        _ => null,
    };

    private static JsonElement? Get(WidgetDisplay? d, string key) =>
        d?.Extra != null && d.Extra.TryGetValue(key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v : null;

    /// <summary>The widget's rules; malformed entries are skipped.</summary>
    public static List<DeckRule> Rules(WidgetDisplay? d)
    {
        var list = new List<DeckRule>();
        if (Get(d, "rules") is not { ValueKind: JsonValueKind.Array } arr) return list;
        foreach (var r in arr.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object) continue;
            string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            double? N(string k) => r.TryGetProperty(k, out var v) ? Num(v) : null;
            var measure = S("measure");
            var op = S("op");
            if (string.IsNullOrWhiteSpace(measure) || op is not ("above" or "below" or "between")) continue;
            var tone = S("tone") is "good" or "bad" or "warn" ? S("tone")! : "neutral";
            var of = string.IsNullOrWhiteSpace(S("of")) ? null : S("of");
            list.Add(new DeckRule(measure!, op!, N("value"), N("from"), N("to"), of, tone, S("icon") ?? DefaultIcon(tone, op!),
                string.IsNullOrWhiteSpace(S("label")) ? DefaultLabel(op!, of) : S("label")!.Trim()));
        }
        return list.Distinct().ToList();
    }

    /// <summary>Name of the measure used as the target, when the author picked one.</summary>
    public static string? GoalMeasure(WidgetDisplay? d) => Get(d, "goalMeasure") is { ValueKind: JsonValueKind.String } g ? g.GetString() : null;

    public static bool Analytic(WidgetDisplay? d, string key) =>
        Get(d, "analytics") is { ValueKind: JsonValueKind.Object } a && a.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    public static double? Constant(WidgetDisplay? d) =>
        Get(d, "analytics") is { ValueKind: JsonValueKind.Object } a && a.TryGetProperty("constant", out var v) ? Num(v) : null;

    public static string? ConstantLabel(WidgetDisplay? d) =>
        Get(d, "analytics") is { ValueKind: JsonValueKind.Object } a && a.TryGetProperty("constantLabel", out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

    /// <summary>"$1.2K", "83.9%", "1,325", "-4" as a number; text and empty as null.</summary>
    public static double? CellNumber(string? s)
    {
        var m = Regex.Match((s ?? "").Trim().Replace('−', '-'), @"^(-?)[$€£]?\s?(\d[\d,]*\.?\d*|\.\d+)\s?(%|[KMBkmb]|pts)?$");
        if (!m.Success || !double.TryParse(m.Groups[2].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        n *= m.Groups[1].Value == "-" ? -1 : 1;
        return n * char.ToLowerInvariant(m.Groups[3].Value.FirstOrDefault()) switch { 'k' => 1e3, 'm' => 1e6, 'b' => 1e9, _ => 1 };
    }

    /// <summary>Table cells of a ruled or styled column get the rule's icon and text, or a text bar / band for bars and scales.</summary>
    public static List<List<string>> Table(WidgetDisplay? d, List<string> columns, List<List<string>> rawRows, List<List<string>> shownRows) =>
        TableWithColors(d, columns, rawRows, shownRows).Rows;

    /// <summary>Hex colour of a rule tone for slides (dark enough to read on white); the icon and text always travel with it.</summary>
    public static string ToneColor(string tone) => tone switch { "good" => "2E7D32", "bad" => "C62828", "warn" => "B26A00", _ => "5B6478" };

    /// <summary>As <see cref="Table"/>, plus the colour (hex, or null) of every cell whose rule matched.</summary>
    public static (List<List<string>> Rows, List<List<string?>>? Colors) TableWithColors(WidgetDisplay? d, List<string> columns, List<List<string>> rawRows, List<List<string>> shownRows)
    {
        var rules = Rules(d);
        var styles = Get(d, "cellStyle") is { ValueKind: JsonValueKind.Object } cs ? cs.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value.GetString() ?? "") : new();
        if (rules.Count == 0 && styles.Count == 0) return (shownRows, null);
        var goal = d?.Goal;
        var goalCol = GoalMeasure(d) is { } gm ? columns.FindIndex(c => c == gm) : -1;
        var result = shownRows.Select(r => r.ToList()).ToList();
        var colors = result.Select(r => r.Select(_ => (string?)null).ToList()).ToList();
        for (var j = 0; j < columns.Count; j++)
        {
            var name = columns[j];
            var mine = rules.Where(r => r.Measure == name).ToList();
            styles.TryGetValue(name, out var style);
            if (mine.Count == 0 && string.IsNullOrEmpty(style)) continue;
            var values = rawRows.Select(r => j < r.Count ? CellNumber(r[j]) : null).ToList();
            var known = values.Where(v => v != null).Select(v => v!.Value).ToList();
            // a percentage column holds 0..1 values: a rule typed "85" means 0.85
            var fraction = known.Count > 0 && known.All(k => k >= -1.5 && k <= 1.5);
            mine = mine.Select(r => r.InDataUnits(t => fraction && t > 1.5 ? t / 100 : t)).ToList();
            for (var i = 0; i < result.Count && i < rawRows.Count; i++)
            {
                if (j >= result[i].Count || values[i] is not { } v) continue;
                double? Ref(DeckRule r) => r.Of == null ? null : r.Of == "goal"
                    ? (goalCol >= 0 && goalCol < rawRows[i].Count ? CellNumber(rawRows[i][goalCol]) : goal)
                    : columns.FindIndex(c => c == r.Of) is var k and >= 0 && k < rawRows[i].Count ? CellNumber(rawRows[i][k]) : null;
                var hit = mine.FirstOrDefault(r => r.Matches(v, Ref(r)));
                if (hit != null) { result[i][j] += " " + hit.Signal; colors[i][j] = ToneColor(hit.Tone); }
                if (known.Count > 0 && style is "bars" or "scale")
                {
                    var (lo, hi) = (known.Min(), known.Max());
                    var share = hi == lo ? 1 : (v - lo) / (hi - lo);
                    result[i][j] += style == "bars" ? " " + new string('█', Math.Max(1, (int)Math.Round(share * 5))) : share >= 2.0 / 3 ? " (high)" : share >= 1.0 / 3 ? " (mid)" : " (low)";
                }
            }
        }
        return (result, colors);
    }
}
