using System.Globalization;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>One assumption of an answer, shown as an editable chip: period, filter, metric or grain.</summary>
    public sealed class AssumptionChip
    {
        public string Id { get; set; } = "";
        /// <summary>period | filter | metric | grain</summary>
        public string Kind { get; set; } = "filter";
        public string Label { get; set; } = "";
        /// <summary>The condition text for period and filter chips; the reading key for a metric chip.</summary>
        public string Value { get; set; } = "";
        public bool Editable { get; set; }
        public List<ReadingOption> Options { get; set; } = new();
        /// <summary>For an editable period or filter chip: its column, comparison and value, read from the SQL. An edit changes
        /// only the comparison (one of <see cref="AnswerAssumptions.Operators"/>) and the value; the column stays.</summary>
        public string? Column { get; set; }
        public string? Operator { get; set; }
        public string? Literal { get; set; }
        /// <summary>The value is a number (an edit must be one too); otherwise it is text, written as a quoted SQL string.</summary>
        public bool Numeric { get; set; }
    }

    public sealed class ReadingOption
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
    }

    /// <summary>One way to read a ranking question ("top publishers by total power" or "by number of heroes") and what it gives.</summary>
    public sealed class AnswerReading
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Sql { get; set; } = "";
        public string? Leader { get; set; }
        public string? Value { get; set; }
        /// <summary>True for the reading the shown answer used.</summary>
        public bool Current { get; set; }
    }

    public sealed class ReadingsResult
    {
        /// <summary>Show the "Which did you mean?" card: two or more readings gave different leaders.</summary>
        public bool Ask { get; set; }
        /// <summary>Stable id of the ambiguity ("rank:publisher_name"), the key of the thread's memory.</summary>
        public string Term { get; set; } = "";
        public List<AnswerReading> Readings { get; set; } = new();
    }

    /// <summary>Returns the first row as text; null when the query failed.</summary>
    public delegate Task<string?[]?> RowQuery(string sql, CancellationToken ct);

    /// <summary>
    /// Assumption chips and alternative readings, both read from the answer's SQL (no model call). A ranking is ambiguous
    /// only when another reading of its measure puts a different row on top: then, and only then, the reader is asked.
    /// </summary>
    public static class AnswerAssumptions
    {
        private static readonly Regex DateWord = new(@"(?<![a-z])(date|year|month|quarter|day|week|time|created|updated|since|period|dt|ts)(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        public const string Current = "current";

        public static List<AssumptionChip> Chips(string? sql)
        {
            var chips = new List<AssumptionChip>();
            var shape = SqlShape.Parse(sql);
            if (shape == null) return chips;
            var n = 0;
            // a WHERE with a top-level OR can't be changed one condition at a time: its chips are shown, not edited
            var hasOr = !string.IsNullOrWhiteSpace(shape.Where) && Regex.IsMatch(SqlShape.Mask(shape.Where!), @"\bOR\b", RegexOptions.IgnoreCase);
            foreach (var cond in Conditions(shape))
            {
                var period = DateWord.IsMatch(cond);
                var simple = hasOr ? null : Comparison(cond);
                chips.Add(new AssumptionChip
                {
                    Id = $"c{n++}", Kind = period ? "period" : "filter", Label = period ? "Period" : "Filter", Value = cond, Editable = simple != null,
                    Column = simple?.Column, Operator = simple?.Operator, Literal = simple?.Literal, Numeric = simple?.Numeric ?? false,
                });
            }
            var agg = AnswerCheck.AggregateOf(shape);
            if (agg != null)
            {
                var term = Term(shape);
                var alts = Alternatives(shape, agg);
                chips.Add(new AssumptionChip
                {
                    Id = "metric", Kind = "metric", Label = "Metric", Value = Current, Editable = alts.Count > 0,
                    Options = alts.Select(a => new ReadingOption { Key = a.Key, Label = a.Label }).Prepend(new ReadingOption { Key = Current, Label = Describe(shape, agg) }).ToList(),
                });
                var groups = AnswerCheck.GroupColumns(shape);
                if (groups.Count > 0)
                    chips.Add(new AssumptionChip { Id = "grain", Kind = "grain", Label = "Grain", Value = "One row per " + string.Join(", ", groups.Select(Short)), Editable = false });
            }
            return chips;
        }

        /// <summary>The answer's SQL with one condition replaced by the reader's edit (an empty edit removes it).</summary>
        public static string? ApplyChip(string? sql, string oldCondition, string newCondition)
        {
            var shape = SqlShape.Parse(sql);
            if (shape == null || string.IsNullOrWhiteSpace(shape.Where)) return null;
            newCondition = (newCondition ?? "").Trim();
            // one plain condition: no statement break, comment or second statement
            if (newCondition.Length > 300 || Regex.IsMatch(newCondition, @";|--|/\*|\*/")) return null;
            var parts = ConditionParts(shape.Where!);
            var at = parts.FindIndex(p => string.Equals(p.Trim(), oldCondition.Trim(), StringComparison.OrdinalIgnoreCase));
            if (at < 0) return null;
            if (newCondition.Length == 0) parts.RemoveAt(at); else parts[at] = newCondition;
            var where = string.Join(" AND ", parts);
            var text = sql!.Trim().TrimEnd(';');
            var w = Regex.Match(SqlShape.Mask(text), @"\bWHERE\b", RegexOptions.IgnoreCase);
            var after = Regex.Match(SqlShape.Mask(text)[(w.Index + 5)..], @"\b(GROUP\s+BY|HAVING|ORDER\s+BY|LIMIT)\b", RegexOptions.IgnoreCase);
            var tail = after.Success ? " " + text[(w.Index + 5 + after.Index)..] : "";
            var head = text[..w.Index].TrimEnd();
            return where.Length == 0 ? head + tail : $"{head} WHERE {where}{tail}";
        }

        /// <summary>The comparisons a chip edit may use.</summary>
        public static readonly IReadOnlyList<string> Operators = new[] { "=", "<>", "<", "<=", ">", ">=", "LIKE", "NOT LIKE" };

        private static readonly Regex SimpleComparison = new(
            @"^(?<col>(?:[A-Za-z_][A-Za-z0-9_]*|""[A-Za-z0-9_ ]+""|`[A-Za-z0-9_ ]+`)(?:\.(?:[A-Za-z_][A-Za-z0-9_]*|""[A-Za-z0-9_ ]+""|`[A-Za-z0-9_ ]+`)){0,2})\s*(?<op>=|<>|!=|<=|>=|<|>|NOT\s+LIKE|LIKE)\s*(?<val>-?\d{1,18}(?:\.\d{1,12})?|'(?:[^'\\]|'')*')$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Number = new(@"^-?\d{1,18}(?:\.\d{1,12})?$", RegexOptions.Compiled);

        /// <summary>"column op value" with a plain number or quoted text as the value; null for anything else (no chip edit).</summary>
        public static (string Column, string Operator, string Literal, bool Numeric)? Comparison(string condition)
        {
            var m = SimpleComparison.Match((condition ?? "").Trim());
            if (!m.Success) return null;
            var op = Regex.Replace(m.Groups["op"].Value.ToUpperInvariant(), @"\s+", " ");
            if (op == "!=") op = "<>";
            var val = m.Groups["val"].Value;
            var numeric = !val.StartsWith('\'');
            return (m.Groups["col"].Value, op, numeric ? val : val[1..^1].Replace("''", "'"), numeric);
        }

        /// <summary>
        /// A chip edited by the reader, built on the server from structured parts: the chip (by id) of the answer's own SQL
        /// gives the column; the comparison must be one of <see cref="Operators"/>; the value is a plain number when the
        /// chip's value is a number, otherwise a quoted SQL string with its quotes doubled (no backslashes, no control
        /// characters). An empty value removes the condition. Nothing the reader types becomes SQL syntax.
        /// </summary>
        public static (string? Sql, string? Error) EditChip(string? sql, string? chipId, string? op, string? value)
        {
            var shape = SqlShape.Parse(sql);
            if (shape == null || string.IsNullOrWhiteSpace(shape.Where)) return (null, "That change can't be applied.");
            var chip = Chips(sql).FirstOrDefault(c => c.Id == chipId && c.Kind is "period" or "filter");
            if (chip == null || !chip.Editable || chip.Column == null) return (null, "That assumption can't be changed here.");
            value = (value ?? "").Trim();
            string? condition = null;
            if (value.Length > 0)
            {
                var o = Regex.Replace((op ?? chip.Operator ?? "").Trim().ToUpperInvariant(), @"\s+", " ");
                if (o == "!=") o = "<>";
                if (!Operators.Contains(o)) return (null, "Choose one of the listed comparisons.");
                string literal;
                if (chip.Numeric)
                {
                    if (!Number.IsMatch(value)) return (null, "Enter a number.");
                    if (o is "LIKE" or "NOT LIKE") return (null, "Choose one of the listed comparisons.");
                    literal = value;
                }
                else
                {
                    if (value.Length > 200 || value.Any(char.IsControl) || value.Contains('\\')) return (null, "Enter a plain value (up to 200 characters, no backslashes).");
                    literal = "'" + value.Replace("'", "''") + "'";
                }
                condition = $"{chip.Column} {o} {literal}";
            }
            var parts = ConditionParts(shape.Where!);
            var at = parts.FindIndex(p => string.Equals(p.Trim(), chip.Value.Trim(), StringComparison.Ordinal));
            if (at < 0) return (null, "That change can't be applied.");
            if (condition == null) parts.RemoveAt(at); else parts[at] = condition;
            return (WithWhere(sql!, parts), null);
        }

        /// <summary>The SQL with its WHERE made of these conditions (none: no WHERE).</summary>
        private static string WithWhere(string sql, List<string> parts)
        {
            var where = string.Join(" AND ", parts);
            var text = sql.Trim().TrimEnd(';');
            var w = Regex.Match(SqlShape.Mask(text), @"\bWHERE\b", RegexOptions.IgnoreCase);
            var after = Regex.Match(SqlShape.Mask(text)[(w.Index + 5)..], @"\b(GROUP\s+BY|HAVING|ORDER\s+BY|LIMIT)\b", RegexOptions.IgnoreCase);
            var tail = after.Success ? " " + text[(w.Index + 5 + after.Index)..] : "";
            var head = text[..w.Index].TrimEnd();
            return where.Length == 0 ? head + tail : $"{head} WHERE {where}{tail}";
        }

        /// <summary>The top-level AND-ed conditions of a WHERE; "x BETWEEN a AND b" stays one condition.</summary>
        public static List<string> ConditionParts(string where)
        {
            var raw = SqlShape.SplitTopLevel(where, @"\bAND\b");
            var parts = new List<string>();
            foreach (var p in raw)
            {
                if (parts.Count > 0 && Regex.IsMatch(SqlShape.Mask(parts[^1]), @"\bBETWEEN\b(?!.*\bAND\b)", RegexOptions.IgnoreCase | RegexOptions.Singleline))
                    parts[^1] = parts[^1] + " AND " + p;
                else parts.Add(p);
            }
            return parts;
        }

        public static string Term(SqlShape shape) => "rank:" + string.Join(",", AnswerCheck.GroupColumns(shape).Select(Short)).ToLowerInvariant();

        private static string Short(string col) => col.Split('.').Last().Trim('"', '`', ' ');

        private static IEnumerable<string> Conditions(SqlShape shape) =>
            string.IsNullOrWhiteSpace(shape.Where) ? Enumerable.Empty<string>() : ConditionParts(shape.Where!);

        private static string Describe(SqlShape shape, AnswerCheck.Aggregate agg)
        {
            var col = Short(agg.Argument.Replace("(", "").Replace(")", ""));
            if (agg.Function == "SUM") return $"Total of {col.Replace('_', ' ')}";
            if (agg.Function == "COUNT" && agg.Distinct) return $"Distinct {col.Replace('_', ' ')}";
            if (agg.Function == "COUNT") return agg.Argument == "*" ? "Number of rows" : $"Count of {col.Replace('_', ' ')}";
            return agg.Expression;
        }

        /// <summary>The other readings of the answer's measure: a sum or row count as the other, a repeated row as a distinct one.</summary>
        private static List<(string Key, string Label, string Expression)> Alternatives(SqlShape shape, AnswerCheck.Aggregate agg)
        {
            var list = new List<(string, string, string)>();
            var key = BaseKey(shape);
            if (agg.Function == "SUM") list.Add(("count_rows", "Number of rows", "COUNT(*)"));
            else if (agg.Function == "COUNT" && !agg.Distinct && agg.Argument == "*" && key != null)
                list.Add(("count_distinct", "Distinct " + shape.BaseTable.Split('.').Last().Replace('_', ' ').ToLowerInvariant(), $"COUNT(DISTINCT {key})"));
            else if (agg.Function == "COUNT" && agg.Distinct) list.Add(("count_rows", "Number of rows", "COUNT(*)"));
            return list;
        }

        private static string? BaseKey(SqlShape shape) => AnswerCheck.BaseKey(shape);

        /// <summary>The answer's SQL with its measure read another way (same filters, grouping, order and limit).</summary>
        public static string? WithMeasure(string sql, SqlShape shape, AnswerCheck.Aggregate agg, string expression)
        {
            var item = shape.SelectItems[agg.Index].Trim();
            var alias = agg.Alias ?? "vp_measure";
            var text = sql.Trim().TrimEnd(';');
            var replaced = text.Replace(item, $"{expression} AS {alias}");
            // the ranking is by the measure: an ORDER BY that spells the old expression out ("ORDER BY SUM(x) DESC") follows the new one
            var order = Regex.Match(SqlShape.Mask(replaced), @"\bORDER\s+BY\b", RegexOptions.IgnoreCase);
            if (order.Success && !string.IsNullOrWhiteSpace(agg.Raw))
                replaced = replaced[..order.Index] + Regex.Replace(replaced[order.Index..], Regex.Escape(agg.Raw), alias, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
            return replaced;
        }

        /// <summary>
        /// The SQL of one named reading of the answer's measure ("count_rows", "count_distinct"), built from the answer's own
        /// SQL on the server; an unknown key gives nothing. The browser names a reading, never sends SQL.
        /// </summary>
        public static (string? Sql, string? Label) SqlForReading(string? sql, string? key)
        {
            var shape = SqlShape.Parse(sql);
            var agg = shape == null ? null : AnswerCheck.AggregateOf(shape);
            if (shape == null || agg == null || string.IsNullOrWhiteSpace(key)) return (null, null);
            if (key == Current) return (sql, Describe(shape, agg));
            var alt = Alternatives(shape, agg).FirstOrDefault(a => a.Key == key);
            return alt.Key == null ? (null, null) : (WithMeasure(sql!, shape, agg, alt.Expression), alt.Label);
        }

        /// <summary>
        /// The column headings of a reading's rerun: a reading changes what the measure counts but keeps the answer's alias
        /// ("total_weight_kg" over a row count), so the measure's column is headed by the reading's label instead.
        /// </summary>
        public static List<string> ReadingColumns(string? sql, string? label, IReadOnlyList<string> columns)
        {
            var list = columns.ToList();
            if (string.IsNullOrWhiteSpace(label) || SqlShape.Parse(sql) is not { } shape || AnswerCheck.AggregateOf(shape) is not { } measure) return list;
            if (measure.Index < list.Count) list[measure.Index] = label;
            return list;
        }

        /// <summary>
        /// Tries each reading of a ranking question for its leader (a one-row query each) and decides whether to ask.
        /// Only a different leader makes a question ambiguous; the same leader under every reading is not asked.
        /// </summary>
        public static async Task<ReadingsResult?> ReadingsAsync(string? sql, RowQuery query, TimeSpan budget, CancellationToken ct = default)
        {
            var shape = SqlShape.Parse(sql);
            var agg = shape == null ? null : AnswerCheck.AggregateOf(shape);
            // only a ranking (a grouped, ordered measure) has readings that could crown another row
            if (shape == null || agg == null || string.IsNullOrWhiteSpace(shape.GroupBy) || string.IsNullOrWhiteSpace(shape.OrderBy) || agg.Function is "AVG" or "MIN" or "MAX") return null;
            var alts = Alternatives(shape, agg);
            if (alts.Count == 0) return null;

            var result = new ReadingsResult { Term = Term(shape) };
            var dimIndex = Enumerable.Range(0, shape.SelectItems.Count).FirstOrDefault(i => i != agg.Index);
            if (shape.SelectItems.Count < 2) return null;

            try
            {
                var candidates = new List<(string Key, string Label, string Sql)> { (Current, Describe(shape, agg), sql!) };
                foreach (var a in alts)
                {
                    var alt = WithMeasure(sql!, shape, agg, a.Expression);
                    if (alt != null) candidates.Add((a.Key, a.Label, alt));
                }
                // every reading is one small query; they do not depend on each other, so they run together within one budget
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(budget);
                var probes = candidates.Select(c =>
                    query(Regex.Replace(c.Sql.Trim().TrimEnd(';'), @"\bLIMIT\s+\d+\s*(OFFSET\s+\d+)?\s*$", "", RegexOptions.IgnoreCase).TrimEnd() + " LIMIT 1", cts.Token)).ToList();
                var all = Task.WhenAll(probes);
                if (await Task.WhenAny(all, Task.Delay(Timeout.Infinite, cts.Token)) != all) throw new OperationCanceledException(cts.Token);
                var rows = await all;
                for (var i = 0; i < candidates.Count; i++)
                {
                    var (key, label, candidateSql) = candidates[i];
                    var row = rows[i];
                    // a failed probe leaves the reading out: never ask on a guess
                    if (row == null || row.Length <= Math.Max(dimIndex, agg.Index)) continue;
                    result.Readings.Add(new AnswerReading { Key = key, Label = label, Sql = candidateSql, Leader = row[dimIndex], Value = row[agg.Index], Current = key == Current });
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // too slow: the answer stands, nothing is asked
                return null;
            }
            var leaders = result.Readings.Select(r => (r.Leader ?? "").Trim().ToLowerInvariant()).Distinct().Count();
            result.Ask = result.Readings.Count >= 2 && leaders >= 2;
            return result;
        }

        public static string FormatNumber(string? s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString(Math.Abs(d - Math.Round(d)) < 1e-9 ? "N0" : "N2", CultureInfo.InvariantCulture) : s ?? "";
    }
}
