using System.Globalization;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>The outcome of checking a number a second way. Status is one of checked, differs, skipped, unavailable, none.</summary>
    public sealed class AnswerCheckResult
    {
        /// <summary>checked: a second method ran and agreed. differs: it ran and disagreed (Reason says why).
        /// skipped: the time budget ran out. unavailable: a check query failed. none: no check applies (no badge).</summary>
        public string Status { get; set; } = "none";
        public string? Reason { get; set; }
        /// <summary>What was compared, in plain words ("Joined rows against distinct heroes").</summary>
        public string? Method { get; set; }
        /// <summary>The number the answer shows (or its parts' sum) and the number the second method gave.</summary>
        public double? Answer { get; set; }
        public double? Second { get; set; }
        /// <summary>For "Differs by X": Answer - Second.</summary>
        public double? Difference { get; set; }
        public long? Rows { get; set; }
        public long? DistinctRows { get; set; }

        public static AnswerCheckResult None() => new();
    }

    /// <summary>Runs one query and returns the first row as numbers (null cell = not a number); null when the query failed.</summary>
    public delegate Task<double?[]?> ScalarQuery(string sql, CancellationToken ct);

    /// <summary>
    /// Checks the number of an answer a second, independent way, from the answer's SQL alone: a join that repeats rows
    /// (fan-out), parts that must add up to the total, and a recount of a plain total. Each check is a few cheap
    /// aggregate queries. "Checked" is only ever returned when every query ran and agreed.
    /// </summary>
    public static class AnswerCheck
    {
        private static readonly Regex Agg = new(@"^(?<f>SUM|COUNT|AVG|MIN|MAX)\s*\(\s*(?<d>DISTINCT\s+)?(?<a>.+?)\s*\)(?:\s+(?:AS\s+)?(?<n>[\w""`]+))?$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        /// <summary>The single aggregate of a select list (the number a total or ranking is about), with the other items as dimensions.</summary>
        public sealed record Aggregate(string Function, bool Distinct, string Argument, string Expression, string? Alias, int Index, string Raw = "");

        public static Aggregate? AggregateOf(SqlShape shape)
        {
            Aggregate? found = null;
            for (var i = 0; i < shape.SelectItems.Count; i++)
            {
                var m = Agg.Match(shape.SelectItems[i].Trim());
                if (!m.Success) continue;
                if (found != null) return null; // two aggregates: not a single number, nothing to compare
                var arg = m.Groups["a"].Value.Trim();
                var expr = $"{m.Groups["f"].Value.ToUpperInvariant()}({(m.Groups["d"].Success ? "DISTINCT " : "")}{arg})";
                var item = shape.SelectItems[i].Trim();
                var raw = m.Groups["n"].Success ? Regex.Replace(item[..m.Groups["n"].Index].TrimEnd(), @"\s+AS$", "", RegexOptions.IgnoreCase).TrimEnd() : item;
                found = new Aggregate(m.Groups["f"].Value.ToUpperInvariant(), m.Groups["d"].Success, arg, expr, m.Groups["n"].Success ? m.Groups["n"].Value : null, i, raw);
            }
            return found;
        }

        private static string? AliasOf(string expr)
        {
            var m = Regex.Match(expr, @"^\(?\s*([\w""`]+)\.[\w""`]+\s*\)?$");
            return m.Success ? m.Groups[1].Value.Trim('"', '`') : null;
        }

        /// <summary>The group-by columns, resolved when written as positions ("GROUP BY 1").</summary>
        public static List<string> GroupColumns(SqlShape shape)
        {
            if (string.IsNullOrWhiteSpace(shape.GroupBy)) return new();
            return SqlShape.SplitTopLevel(shape.GroupBy!, ",").Select(g =>
            {
                if (int.TryParse(g, out var pos) && pos >= 1 && pos <= shape.SelectItems.Count)
                    return Regex.Replace(shape.SelectItems[pos - 1], @"\s+(?:AS\s+)?[\w""`]+$", "", RegexOptions.IgnoreCase).Trim();
                return g;
            }).ToList();
        }

        /// <summary>
        /// Checks the answer's SQL. <paramref name="budget"/> is the most it may take; when it runs out the result is
        /// "skipped" and the answer, which was shown long before, is untouched.
        /// </summary>
        public static async Task<AnswerCheckResult> RunAsync(string? sql, ScalarQuery query, TimeSpan budget, CancellationToken ct = default)
        {
            var shape = SqlShape.Parse(sql);
            var agg = shape == null ? null : AggregateOf(shape);
            // averages, minimums and ratios have no cheap second method that is honest: no badge
            if (shape == null || agg == null || agg.Function is "AVG" or "MIN" or "MAX") return AnswerCheckResult.None();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(budget);
            try
            {
                return await CheckAsync(shape, agg, query, cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return new AnswerCheckResult { Status = "skipped", Reason = "Check skipped (took too long)", Method = "Second method" };
            }
        }

        private static async Task<AnswerCheckResult> CheckAsync(SqlShape shape, Aggregate agg, ScalarQuery query, CancellationToken ct)
        {
            var groups = GroupColumns(shape);
            var grouped = groups.Count > 0;
            var aggAlias = AliasOf(agg.Argument);
            var onBase = agg.Argument == "*" || aggAlias == null || string.Equals(aggAlias, shape.BaseAlias, StringComparison.OrdinalIgnoreCase);
            var groupOnJoined = groups.Any(g => shape.Joins.Any(j => Regex.IsMatch(g, $@"(?<![\w]){Regex.Escape(j.Alias)}\.", RegexOptions.IgnoreCase)));

            AnswerCheckResult? fan = null;
            // 1. fan-out: a join to a table with several rows per base row repeats the base rows; a non-distinct SUM/COUNT over
            // them counts each one several times. Grouping by the joined table's own column is a many-to-many on purpose.
            var fanKey = shape.Joins.Count > 0 && !agg.Distinct && onBase && !groupOnJoined ? BaseKey(shape) : null;
            if (fanKey != null)
            {
                var key = fanKey;
                // the three queries do not depend on each other: asked together, so the check costs one round trip
                var countsTask = query($"SELECT COUNT(*), COUNT(DISTINCT {key}) {shape.FromWhere}", ct);
                var shownTask = query($"SELECT {agg.Expression} {shape.FromWhere}", ct);
                var onceTask = agg.Argument == "*"
                    ? Task.FromResult<double?[]?>(null)
                    : query($"SELECT {(agg.Function == "COUNT" ? "COUNT" : "SUM")}(d.v) FROM (SELECT DISTINCT {key} AS k, {agg.Argument} AS v {shape.FromWhere}) d", ct);
                await Task.WhenAll(countsTask, shownTask, onceTask);
                var counts = await countsTask;
                if (counts == null || counts.Length < 2 || counts[0] == null || counts[1] == null)
                    return new AnswerCheckResult { Status = "unavailable", Reason = "The check could not run", Method = "Joined rows against distinct " + Plain(shape.BaseTable) };
                long rows = (long)counts[0]!.Value, distinct = (long)counts[1]!.Value;
                if (rows > distinct)
                {
                    var what = Plain(shape.BaseTable);
                    var joined = shape.Joins.First();
                    var res = new AnswerCheckResult
                    {
                        Status = "differs",
                        Method = $"Joined rows against distinct {what} rows",
                        Rows = rows,
                        DistinctRows = distinct,
                        Reason = $"the join to {Plain(joined.Table)} repeats each {what}: {rows:N0} joined rows for {distinct:N0} distinct {what} rows, so a total over the joined rows counts some {what} rows more than once",
                    };
                    // what the number would be without the repeats
                    var shown = (await shownTask)?.FirstOrDefault();
                    double? once = agg.Argument == "*" ? distinct : (await onceTask)?.FirstOrDefault();
                    res.Answer = shown; res.Second = once;
                    if (shown != null && once != null) res.Difference = shown - once;
                    return res;
                }
                // no repeats; the checks below may still add to it
                fan = new AnswerCheckResult
                {
                    Status = "checked", Method = $"Joined rows against distinct {Plain(shape.BaseTable)} rows", Rows = rows, DistinctRows = distinct,
                    Answer = rows, Second = distinct, Difference = 0,
                };
            }

            // 2. parts add up to the total (a ranking or breakdown over every group)
            // (not for DISTINCT: the same value can legitimately fall in several groups, so the parts may exceed the total)
            if (grouped && !agg.Distinct && string.IsNullOrWhiteSpace(shape.Having) && string.IsNullOrWhiteSpace(shape.Limit))
            {
                var r = await query(
                    $"SELECT (SELECT SUM(p.m) FROM (SELECT {agg.Expression} AS m {shape.FromWhere} GROUP BY {shape.GroupBy}) p), (SELECT {agg.Expression} {shape.FromWhere})", ct);
                if (r == null || r.Length < 2 || r[0] == null || r[1] == null)
                    return new AnswerCheckResult { Status = "unavailable", Reason = "The check could not run", Method = "Parts against total" };
                var res = new AnswerCheckResult { Method = "Parts added up against the total computed without grouping", Answer = r[0], Second = r[1], Difference = r[0] - r[1] };
                if (Same(r[0]!.Value, r[1]!.Value))
                {
                    res.Status = "checked";
                    return res;
                }
                res.Status = "differs";
                res.Reason = $"the groups add up to {Fmt(r[0]!.Value)} but the total is {Fmt(r[1]!.Value)}: some rows fall in no group or in several";
                return res;
            }

            // 3. a plain total: recount it from the underlying rows another way
            if (!grouped && (agg.Function is "SUM" or "COUNT"))
            {
                var arg = agg.Argument == "*" ? "1" : agg.Argument;
                var rTask = query($"SELECT {agg.Expression} {shape.FromWhere}", ct);
                var againTask = query($"SELECT {(agg.Function == "COUNT" ? "COUNT" : "SUM")}({(agg.Distinct ? "DISTINCT " : "")}t.c), COUNT(*) FROM (SELECT {arg} AS c {shape.FromWhere}) t", ct);
                await Task.WhenAll(rTask, againTask);
                var (r, again) = (await rTask, await againTask);
                if (r == null || again == null || r.Length < 1 || again.Length < 2 || r[0] == null || again[0] == null)
                    return new AnswerCheckResult { Status = "unavailable", Reason = "The check could not run", Method = "Recount from the underlying rows" };
                var res = new AnswerCheckResult
                {
                    Method = "Recount from the underlying rows", Answer = r[0], Second = again[0], Difference = r[0] - again[0],
                    Rows = (long?)again[1],
                };
                if (Same(r[0]!.Value, again[0]!.Value)) res.Status = "checked";
                else { res.Status = "differs"; res.Reason = $"the recount gave {Fmt(again[0]!.Value)} but the answer shows {Fmt(r[0]!.Value)}"; }
                return res;
            }

            return fan ?? AnswerCheckResult.None();
        }

        /// <summary>The column that identifies one base row: the base side of the first join's equality.</summary>
        public static string? BaseKey(SqlShape shape)
        {
            var table = shape.BaseTable.Split('.').Last().Trim('"', '`', '[', ']').ToLowerInvariant();
            // the base column of a join identifies a base row only when it is the table's own key ("id", "hero_id" of hero);
            // a foreign key (superhero.publisher_id) points at a lookup table, which cannot repeat the base rows
            bool KeyLike(string col)
            {
                var c = col.Trim('"', '`').ToLowerInvariant();
                if (c == "id") return true;
                var stem = c.EndsWith("_id") ? c[..^3] : c.EndsWith("id") ? c[..^2] : null;
                return stem != null && stem.Length > 0 && (table == stem || table.TrimEnd('s') == stem.TrimEnd('s') || table.EndsWith("_" + stem) || table.EndsWith(stem));
            }
            foreach (var j in shape.Joins)
            {
                if (string.Equals(j.LeftAlias, shape.BaseAlias, StringComparison.OrdinalIgnoreCase) && j.LeftColumn != null && KeyLike(j.LeftColumn)) return $"{shape.BaseAlias}.{j.LeftColumn}";
                if (string.Equals(j.RightAlias, shape.BaseAlias, StringComparison.OrdinalIgnoreCase) && j.RightColumn != null && KeyLike(j.RightColumn)) return $"{shape.BaseAlias}.{j.RightColumn}";
            }
            return null;
        }

        private static string Plain(string table)
        {
            var t = table.Split('.').Last().Trim('"', '`', '[', ']').Replace('_', ' ');
            return t.ToLowerInvariant();
        }

        private static bool Same(double a, double b) => Math.Abs(a - b) <= Math.Max(1e-6, Math.Abs(b) * 1e-9);
        private static string Fmt(double v) => v.ToString(Math.Abs(v - Math.Round(v)) < 1e-9 ? "N0" : "N2", CultureInfo.InvariantCulture);
    }
}
