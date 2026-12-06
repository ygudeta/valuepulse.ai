using System.Globalization;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// Keeps the key-figure tiles above an answer in step with its text. Tiles are computed in the warehouse for one
    /// measure; the summary is written by a model from the same result. When they name different measures (tile "Total
    /// cancelled flights 66" beside text "77 disruptions, 68 cancellations"), the reader can't trust either. So: the
    /// measure the result is ranked by comes first, the summary is given the tile figures, and after it is written the
    /// tiles are matched to it: the measure the text actually quotes wins, and a tile the text contradicts is dropped.
    /// </summary>
    public static class AnswerFiguresCheck
    {
        private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
        {
            "total", "totals", "sum", "count", "number", "num", "cnt", "of", "the", "and", "or", "all", "rows", "records", "flights", "flight",
            "value", "values", "amount", "avg", "average", "per", "pct", "percent", "rate",
        };

        /// <summary>
        /// The order to try measures in for the tiles: the one the SQL ranks by (ORDER BY ... DESC, the measure the text
        /// will talk about), then those sharing a word stem with the answer's metric ("disruptions" ~ "disrupted"),
        /// then the rest in result order.
        /// </summary>
        public static List<string> OrderMeasures(IReadOnlyList<string> measures, string? metric, string? sql)
        {
            var rankedBy = RankedBy(sql);
            var metricStems = Stems(metric ?? "");
            int Overlap(string n) => Stems(n.Replace('_', ' ')).Count(metricStems.Contains);
            return measures
                .Select((m, i) => (m, i))
                .OrderByDescending(x => rankedBy != null && string.Equals(x.m, rankedBy, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(x => Overlap(x.m))
                .ThenBy(x => x.i)
                .Select(x => x.m)
                .ToList();
        }

        /// <summary>The column the outer query sorts by (the ranking measure), or null.</summary>
        public static string? RankedBy(string? sql)
        {
            var term = FirstOrderTerm(sql);
            if (term == null) return null;
            var col = Column(term);
            // "ORDER BY 3" or an expression: unknown
            return col != null && Regex.IsMatch(col, @"^[A-Za-z_][\w ]*$") ? col : null;
        }

        /// <summary>
        /// The columns of a ranking by a SUM of result columns ("ORDER BY (cancelled_flight_count + delayed_arrival_count)
        /// DESC"): the answer is about their total (disruptions), a measure no single column holds. Null otherwise.
        /// </summary>
        public static List<string>? RankedBySum(string? sql)
        {
            var term = FirstOrderTerm(sql);
            if (term == null) return null;
            var t = term.Trim();
            while (t.StartsWith('(') && t.EndsWith(')')) t = t[1..^1].Trim();
            if (!t.Contains('+') || t.Contains('(')) return null;
            var cols = t.Split('+').Select(Column).ToList();
            return cols.Count >= 2 && cols.All(c => c != null && Regex.IsMatch(c, @"^[A-Za-z_]\w*$")) ? cols.Select(c => c!).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : null;
        }

        /// <summary>The first term of the outer query's ORDER BY (parentheses respected), without ASC/DESC.</summary>
        private static string? FirstOrderTerm(string? sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return null;
            // the outer query's ORDER BY is the last one
            var at = sql.LastIndexOf("order by", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;
            var rest = sql[(at + 8)..];
            int depth = 0, end = rest.Length;
            for (var i = 0; i < rest.Length; i++)
            {
                var c = rest[i];
                if (c == '(') depth++;
                else if (c == ')') { if (depth == 0) { end = i; break; } depth--; }
                else if ((c == ',' || c == ';') && depth == 0) { end = i; break; }
            }
            var term = Regex.Split(rest[..end], @"\b(limit|offset|fetch)\b", RegexOptions.IgnoreCase)[0];
            term = Regex.Replace(term.Trim(), @"\s+(asc|desc)(\s+nulls\s+(first|last))?\s*$", "", RegexOptions.IgnoreCase).Trim();
            return term.Length == 0 ? null : term;
        }

        private static string? Column(string? expr)
        {
            var col = (expr ?? "").Trim();
            if (col.Length == 0) return null;
            return col.Split('.').Last().Trim().Trim('`', '"', '[', ']').Trim();
        }

        /// <summary>
        /// Key figures of a measure no column holds (the sum of the ranking's columns), from the complete result's rows:
        /// "Flight disruptions" = cancelled + delayed arrivals per flight date, so the tiles say 90 / highest 16 like the text.
        /// </summary>
        public static AnswerFigures? Composite(string measure, string? definition, IReadOnlyList<(string? Label, double Value)> rows)
        {
            if (rows == null || rows.Count < 2) return null;
            var max = rows.Max(r => r.Value);
            var min = rows.Min(r => r.Value);
            var total = rows.Sum(r => r.Value);
            var top5 = rows.Count > 5 && total > 0 ? rows.OrderByDescending(r => r.Value).Take(5).Sum(r => r.Value) / total : (double?)null;
            return new AnswerFigures
            {
                Measure = measure,
                Definition = definition,
                Format = "number",
                Rows = rows.Count,
                Total = total,
                Average = total / rows.Count,
                Min = min,
                Max = max,
                MinLabel = rows.First(r => r.Value == min).Label,
                MaxLabel = rows.First(r => r.Value == max).Label,
                Top5Share = top5,
            };
        }

        /// <summary>
        /// The chart shows the measure the headline and tiles are about: a single column, or (for a ranking by a sum such
        /// as cancelled + delayed arrivals) that sum as one series named after the measure, never another column such as
        /// flight_count. Only bar / column / line / area charts without a series split. True when it changed the chart.
        /// </summary>
        public static bool AlignChart(global::Valuepulse.Backend.Agents.Agents.Dashboard.VisualDirective? d, AnswerFigures? f, IReadOnlyList<string> resultColumns)
        {
            if (d == null || f?.Columns == null || f.Columns.Count == 0) return false;
            var type = (d.ChartType ?? "").ToLowerInvariant();
            if (type is not ("bar" or "column" or "line" or "area")) return false;
            if (!string.IsNullOrWhiteSpace(d.AxisMapping?.SeriesColumn)) return false;
            var cols = f.Columns.Select(c => resultColumns.FirstOrDefault(r => string.Equals(r, c, StringComparison.OrdinalIgnoreCase))).ToList();
            if (cols.Any(c => c == null)) return false;
            var real = cols.Select(c => c!).ToList();
            d.AxisMapping ??= new global::Valuepulse.Backend.Agents.Agents.Dashboard.AxisMapping();
            if (real.Count == 1)
            {
                var plotted = d.PlotOnly ?? d.AxisMapping.YAxisColumns ?? new List<string>();
                if (plotted.Count == 1 && string.Equals(plotted[0], real[0], StringComparison.OrdinalIgnoreCase)) return false;
                d.AxisMapping.YAxisColumns = real;
                d.PlotOnly = real;
                d.PlotSum = null;
                return true;
            }
            var name = string.IsNullOrWhiteSpace(f.Measure) ? string.Join(" + ", real) : f.Measure;
            d.AxisMapping.YAxisColumns = real;
            d.PlotSum = (name, real);
            d.PlotOnly = new List<string> { name };
            return true;
        }

        /// <summary>
        /// The entity the rows really are when the result's one label column isn't the entity the basis names ("route"
        /// while the basis says "flight date"); null when it matches (shares a word stem) or can't be read.
        /// </summary>
        public static string? GroupingEntity(string? entity, string? labelColumn)
        {
            var col = Regex.Replace((labelColumn ?? "").Replace('_', ' '), @"\s+", " ").Trim();
            if (col.Length == 0 || Regex.IsMatch(col, @"^(name|label|value|key|id)$", RegexOptions.IgnoreCase)) return null;
            var colStems = Stems(col);
            if (colStems.Count == 0) return null;
            if (string.IsNullOrWhiteSpace(entity)) return null;
            return Stems(entity).Any(colStems.Contains) ? null : col.ToLowerInvariant();
        }

        /// <summary>
        /// Drops tiles that say nothing: the row count when it is only how many groups the answer has (7 flight dates of a
        /// by-date answer), and the top-5 share when the answer has five rows or fewer, or the five hold everything. The
        /// UI shows at most four tiles: total, average, highest and lowest come first.
        /// </summary>
        public static AnswerFigures? Trim(AnswerFigures? f)
        {
            if (f == null) return null;
            if (f.Rows <= 5 || f.Top5Share is >= 0.995) f.Top5Share = null;
            // "Flight dates 7" / "Routes 6": a by-group answer's row count is its grouping, not a finding; it stays only
            // when there is room (fewer than three figure tiles)
            int Figures() => new[] { f.Total, f.Average, f.Max, f.Min, f.Top5Share }.Count(v => v != null);
            f.HideRows = f.TopN == null && Figures() >= 3;
            // at most four tiles: the top-5 share goes first, then the lowest
            if (Figures() + (f.HideRows ? 0 : 1) > 4) f.Top5Share = null;
            if (Figures() + (f.HideRows ? 0 : 1) > 4) { f.Min = null; f.MinLabel = null; }
            return f;
        }

        /// <summary>
        /// The answer's metric without its qualifiers: "Flight disruptions (cancelled plus delayed arrivals) by flight date"
        /// → "Flight disruptions".
        /// </summary>
        public static string MetricHead(string? metric)
        {
            var m = Regex.Replace(metric ?? "", @"\([^)]*\)", " ");
            m = Regex.Split(m, @"\s+(by|per|for|across|over|in|on)\s+", RegexOptions.IgnoreCase)[0];
            return Regex.Replace(m, @"\s+", " ").Trim();
        }

        /// <summary>
        /// Which measure the metric's definition belongs to (the tile that may say "cancelled plus delayed arrivals"):
        /// the composite when the ranking is a sum; else a column sharing a specific word with the metric's head
        /// ("disruptions" ~ disrupted_flights); else the first (ranking) measure if it shares any word with it. A column
        /// that only shares a word with the qualifiers ("delayed" in "(cancelled plus delayed arrivals)") never gets it.
        /// </summary>
        public static string? DefinitionOwner(IReadOnlyList<string> measures, string? metric, string? composite = null)
        {
            if (!string.IsNullOrWhiteSpace(composite)) return composite;
            var head = Stems(MetricHead(metric));
            if (head.Count == 0 || measures == null || measures.Count == 0) return null;
            var specific = head.Where(s => !Generic.Contains(s) && !GenericStems.Contains(s)).ToHashSet();
            var strong = measures.FirstOrDefault(m => Stems(m.Replace('_', ' ')).Any(specific.Contains));
            if (strong != null) return strong;
            return Stems(measures[0].Replace('_', ' ')).Any(head.Contains) ? measures[0] : null;
        }

        // first five letters of the generic words ("flights" → "fligh")
        private static readonly HashSet<string> GenericStems = new(Generic.Where(w => w.Length >= 4).Select(w => w[..Math.Min(5, w.Length)]), StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The tiles that agree with the summary. Candidates are the same figures for each measure (best first). The one
        /// whose numbers the text quotes is chosen (ties keep the first); then a total or highest value that the text
        /// contradicts (it names the measure, or the highest row's label, next to a different number) is dropped.
        /// Without numbers in the text the first candidate is kept as is.
        /// </summary>
        public static AnswerFigures? Reconcile(IReadOnlyList<AnswerFigures> candidates, string? narrative)
        {
            if (candidates == null || candidates.Count == 0) return null;
            var text = Regex.Replace(narrative ?? "", "<[^>]+>", " ");
            var numbers = NumbersIn(text);
            if (numbers.Count == 0) return candidates[0];

            int Score(AnswerFigures f) => new[] { f.Total, f.Max, f.Min, f.Average }.Count(v => v != null && Quoted(v.Value, f.Format, numbers));
            var best = candidates.Select((f, i) => (f, i, s: Score(f))).OrderByDescending(x => x.s).ThenBy(x => x.i).First().f;

            var stems = Stems(best.Measure).Where(s => !Generic.Contains(s)).ToList();
            var sentences = Regex.Split(text, @"(?<=[.!?;])\s+|\n+");
            // the total: a sentence about this measure that quotes another count of it ("68 are cancellations")
            if (best.Total != null && !Quoted(best.Total.Value, best.Format, numbers) && stems.Count > 0
                && sentences.Any(s => MentionsNear(s, stems, best.Total.Value, best.Format)))
                best.Total = null;
            // the highest / lowest: the part of a sentence naming that row says another value ("Sept 2 had the most
            // disruptions with 16" beside a tile "highest 15, Sep 2"). Judged where the row is named: the same number
            // elsewhere in the text ("15 of 58" about another day) doesn't make the tile right.
            if (best.Max != null && Contradicted(text, best.MaxLabel, best.Max.Value, best.Format))
            {
                best.Max = null;
                best.MaxLabel = null;
            }
            if (best.Min != null && Contradicted(text, best.MinLabel, best.Min.Value, best.Format))
            {
                best.Min = null;
                best.MinLabel = null;
            }
            return best;
        }

        /// <summary>
        /// True when the text names the row (<paramref name="label"/>) and, wherever it does, gives a different number
        /// and never this value. Judged per clause (sentences split at commas, "but", "while"), without the label's own digits.
        /// </summary>
        public static bool Contradicted(string text, string? label, double value, string format)
        {
            if (string.IsNullOrWhiteSpace(label)) return false;
            var names = LabelVariants(label);
            if (names.Count == 0) return false;
            var clauses = Regex.Split(text ?? "", @"(?<=[.!?;])\s+|\n+|,\s+|\s+(?:but|while|whereas)\s+", RegexOptions.IgnoreCase);
            var naming = new List<string>();
            foreach (var c in clauses)
            {
                var rest = c;
                var hit = false;
                foreach (var n in names)
                {
                    var rx = new Regex($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(n)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase);
                    if (rx.IsMatch(rest)) { hit = true; rest = rx.Replace(rest, " "); }
                }
                if (hit) naming.Add(rest);
            }
            if (naming.Count == 0) return false;
            if (naming.Any(c => NumbersIn(c).Any(n => Same(n, value, format)))) return false;
            return naming.Any(c => NumbersIn(c).Any(n => Math.Abs(n) >= 1 && !(n >= 1900 && n <= 2100 && n == Math.Floor(n))));
        }

        /// <summary>
        /// How a row's label may be written: a date ("2026-09-02", "Sep 2, 2026") as "Sep 2", "Sept 2", "September 2",
        /// "2 Sep"...; other labels by their words of three or more letters ("SEA → JFK" → "SEA", "JFK").
        /// </summary>
        public static List<string> LabelVariants(string label)
        {
            var l = label.Trim();
            var formats = new[] { "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ", "yyyy-MM-dd HH:mm:ss", "MMM d, yyyy", "MMMM d, yyyy", "d MMM yyyy" };
            if (DateTime.TryParseExact(l.Length > 24 ? l[..24] : l, formats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                || (Regex.IsMatch(l, @"^\d{4}-\d{2}-\d{2}") && DateTime.TryParseExact(l[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)))
            {
                var mon = d.ToString("MMM", CultureInfo.InvariantCulture);
                var full = d.ToString("MMMM", CultureInfo.InvariantCulture);
                var day = d.Day.ToString(CultureInfo.InvariantCulture);
                var list = new List<string> { $"{full} {day}", $"{mon}. {day}", $"{mon} {day}", $"{day} {full}", $"{day} {mon}", d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), d.ToString("MM-dd", CultureInfo.InvariantCulture) };
                if (mon == "Sep") list.InsertRange(0, new[] { $"Sept. {day}", $"Sept {day}", $"{day} Sept" });
                // ordinals: "Sept 2nd"
                list.InsertRange(0, list.Where(x => Regex.IsMatch(x, @"\d$")).Select(x => x + Ordinal(d.Day)).ToList());
                return list.Distinct().ToList();
            }
            return Regex.Split(l, @"[^\p{L}\p{N}]+").Where(t => t.Length >= 3 && !Regex.IsMatch(t, @"^\d{4}$")).ToList();
        }

        private static string Ordinal(int n) => (n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };

        private static bool MentionsNear(string sentence, List<string> stems, double value, string format)
        {
            var words = Regex.Split(sentence.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length >= 4).Select(w => w[..Math.Min(5, w.Length)]).ToHashSet();
            if (!stems.Any(words.Contains)) return false;
            return NumbersIn(sentence).Any(n => Math.Abs(n) >= 1 && !Same(n, value, format));
        }

        /// <summary>Word stems (first five letters of words of four or more letters): "cancelled" and "cancellations" meet.</summary>
        public static HashSet<string> Stems(string s) =>
            Regex.Split((s ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length >= 4).Select(w => w[..Math.Min(5, w.Length)]).ToHashSet();

        /// <summary>Numbers written in a text: "1,234", "12.5%", "3.2K", "1.4 million".</summary>
        public static List<double> NumbersIn(string text)
        {
            var list = new List<double>();
            foreach (Match m in Regex.Matches(text ?? "", @"(?<![\w.])(-?\d{1,3}(,\d{3})+|-?\d+)(\.\d+)?\s*(?<unit>%|k\b|m\b|bn\b|million\b|billion\b|thousand\b)?", RegexOptions.IgnoreCase))
            {
                if (!double.TryParse(m.Value.Split(new[] { '%', 'k', 'K', 'm', 'M', 'b', 'B', 't', 'T' }, 2)[0].Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
                var unit = m.Groups["unit"].Value.ToLowerInvariant();
                v *= unit switch { "k" or "thousand" => 1e3, "m" or "million" => 1e6, "bn" or "billion" => 1e9, _ => 1 };
                list.Add(v);
            }
            return list;
        }

        private static bool Quoted(double value, string format, List<double> numbers) => numbers.Any(n => Same(n, value, format));

        private static bool Same(double written, double value, string format)
        {
            var candidates = new List<double> { value };
            if (format == "percent") candidates.Add(value * 100);
            foreach (var v in candidates)
            {
                // written numbers are rounded: 12.34 may read 12.3 or 12; 1,234,567 may read 1.2 million. Counts under
                // a thousand must match exactly (66 is not 68)
                var a = Math.Abs(v);
                var tol = a >= 10000 ? a * 0.05 : a >= 1000 ? a * 0.01 : a >= 1 ? 0.5 : 0.005;
                if (Math.Abs(written - v) <= tol) return true;
            }
            return false;
        }
    }
}
