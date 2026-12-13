using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>What one eval question got in one run.</summary>
public sealed class EvalResultDoc
{
    [JsonPropertyName("questionKey")] public string QuestionKey { get; set; } = "";
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    /// <summary>figures | value | sql</summary>
    [JsonPropertyName("expectation")] public string Expectation { get; set; } = "figures";
    /// <summary>running | pass | fail | error</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "running";
    [JsonPropertyName("actual")] public string? Actual { get; set; }
    [JsonPropertyName("expected")] public string? Expected { get; set; }
    [JsonPropertyName("generatedSql")] public string? GeneratedSql { get; set; }
    [JsonPropertyName("groundTruthSql")] public string? GroundTruthSql { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

/// <summary>One run of a product's eval questions (kept per product, latest 90).</summary>
public sealed class EvalRunDoc
{
    [JsonPropertyName("_key")] public string? Key { get; set; }
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("productId")] public long ProductId { get; set; }
    /// <summary>manual | scheduled</summary>
    [JsonPropertyName("trigger")] public string Trigger { get; set; } = "manual";
    [JsonPropertyName("startedBy")] public long StartedBy { get; set; }
    [JsonPropertyName("startedAt")] public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("finishedAt")] public DateTime? FinishedAt { get; set; }
    /// <summary>running | done</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "running";
    [JsonPropertyName("passed")] public int Passed { get; set; }
    [JsonPropertyName("failed")] public int Failed { get; set; }
    [JsonPropertyName("errors")] public int Errors { get; set; }
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("results")] public List<EvalResultDoc> Results { get; set; } = new();
}

/// <summary>A product's eval schedule; runs as the person who set it.</summary>
public sealed class EvalScheduleDoc
{
    [JsonPropertyName("_key")] public string? Key { get; set; }
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("productId")] public long ProductId { get; set; }
    /// <summary>off | daily | weekly</summary>
    [JsonPropertyName("frequency")] public string Frequency { get; set; } = "off";
    /// <summary>Who scheduled runs act as. Only the id is kept: their identity and permissions are read again at each run.</summary>
    [JsonPropertyName("userId")] public long UserId { get; set; }
    [JsonPropertyName("nextRunAt")] public DateTime? NextRunAt { get; set; }
    [JsonPropertyName("lastRunAt")] public DateTime? LastRunAt { get; set; }
    /// <summary>Why the schedule is not running ("" when it is fine).</summary>
    [JsonPropertyName("pausedReason")] public string PausedReason { get; set; } = "";
}

/// <summary>A question whose result differs from the previous run.</summary>
public sealed class EvalChange
{
    [JsonPropertyName("questionKey")] public string QuestionKey { get; set; } = "";
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("from")] public string From { get; set; } = "";
    [JsonPropertyName("to")] public string To { get; set; } = "";
}

/// <summary>What the agent answered, in the figures the eval compares.</summary>
public sealed class EvalAgentAnswer
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public AnswerFiguresDto? Figures { get; set; }
    public string? GeneratedSql { get; set; }
    /// <summary>The rows the generated SQL returns, run again read-only (null when they could not be read).</summary>
    public QueryModel? Result { get; set; }
}

/// <summary>The decisions of the evals feature, free of storage and the web so they can be tested on their own.</summary>
public static class PulseIqEvalLogic
{
    public const int MaxQuestions = 50;
    public const int MaxRuns = 90;

    private static readonly Regex Forbidden = new(
        @"\b(insert|update|delete|drop|alter|create|truncate|merge|grant|revoke|call|exec|execute|copy|into|attach|detach|pragma|vacuum|unload)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // functions that change state, hold the connection, read server files or reach another server: a SELECT can call them
    private static readonly Regex ForbiddenFunction = new(
        @"\b(nextval|setval|set_config|sleep|pg_sleep\w*|benchmark|get_lock|release_lock|load_file|pg_advisory\w*|pg_try_advisory\w*|pg_terminate_backend|pg_cancel_backend|pg_reload_conf|pg_read_\w+|pg_ls_\w+|pg_stat_file|lo_\w+|dblink\w*|query_to_xml\w*)\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // strings, quoted names and comments, matched in one pass so that a "--" or "/*" inside a string is not a comment
    private static readonly Regex Quoted = new(
        @"'(?:[^']|'')*'|""(?:[^""]|"""")*""|`[^`]*`|\$(?<tag>(?:[A-Za-z_]\w*)?)\$.*?\$\k<tag>\$|/\*.*?\*/|--[^\r\n]*",
        RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>Null when the SQL is a single read-only SELECT; otherwise a plain message saying why not.</summary>
    public static string? ValidateGroundTruthSql(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) return "Write the SQL that gives the expected answer.";
        // engines disagree on where these end a string or comment, so what would run cannot be told for sure
        const string unclear = "The ground truth must be a plain read-only SELECT: backslashes, \"#\", nested or executable comments and unclosed quotes are not allowed.";
        if (sql.Contains('\\') || sql.Contains("/*!") || sql.Contains("/*M!")) return unclear;
        var ambiguous = false;
        var names = new List<string>();
        var clean = Quoted.Replace(sql, m =>
        {
            var v = m.Value;
            if (v.StartsWith("--")) { if (v.Length > 2 && !char.IsWhiteSpace(v[2])) ambiguous = true; return " "; }
            if (v.StartsWith("/*")) { if (v.IndexOf("/*", 2, StringComparison.Ordinal) >= 0) ambiguous = true; return " "; }
            if (v[0] is '"' or '`') { names.Add(v[1..^1]); return $" _q{names.Count - 1}_ "; }
            return "''";
        }).Trim();
        if (ambiguous || clean.Contains('#') || clean.Contains("/*") || clean.Replace("''", "").IndexOfAny(new[] { '\'', '"', '`' }) >= 0) return unclear;
        while (clean.EndsWith(';')) clean = clean[..^1].TrimEnd();
        if (clean.Contains(';')) return "Use a single statement: only one SELECT is allowed.";
        if (!Regex.IsMatch(clean, @"^\(*\s*(select|with)\b", RegexOptions.IgnoreCase)) return "The ground truth must be a read-only SELECT.";
        var bad = Forbidden.Match(clean);
        if (bad.Success) return $"The ground truth must be a read-only SELECT; \"{bad.Value.ToUpperInvariant()}\" is not allowed.";
        // a quoted function name is still a call: put the names back before looking for functions
        var calls = Regex.Replace(clean, @" _q(\d+)_ ", m => names[int.Parse(m.Groups[1].Value)]);
        var fn = ForbiddenFunction.Match(calls);
        if (fn.Success) return $"The ground truth must be a read-only SELECT; the function \"{fn.Groups[1].Value.ToLowerInvariant()}\" is not allowed.";
        return null;
    }

    /// <summary>Null when the question may be saved; otherwise a plain message.</summary>
    public static string? ValidateQuestion(BenchmarkItemDoc item, int existingCount)
    {
        if (string.IsNullOrWhiteSpace(item.Question)) return "Write the question PulseIQ should be asked.";
        if (existingCount >= MaxQuestions) return $"A data product can have at most {MaxQuestions} eval questions.";
        var type = TypeOf(item);
        if (type == "sql") return ValidateGroundTruthSql(item.GroundTruthSql);
        if (type == "value")
        {
            if (item.ExpectedValue == null || double.IsNaN(item.ExpectedValue.Value) || double.IsInfinity(item.ExpectedValue.Value)) return "Enter the expected number.";
            if (item.Tolerance != null && (item.Tolerance < 0 || double.IsNaN(item.Tolerance.Value) || double.IsInfinity(item.Tolerance.Value))) return "The tolerance must be 0 or more.";
            if (item.ToleranceMode is not (null or "absolute" or "percent")) return "The tolerance is either absolute or a percent.";
        }
        else if (type != "figures") return "The expectation is a value, SQL ground truth or accepted figures.";
        return null;
    }

    public static string TypeOf(BenchmarkItemDoc item) =>
        string.IsNullOrWhiteSpace(item.Expectation) ? "figures" : item.Expectation!.ToLowerInvariant();

    /// <summary>A value is right when it is within the tolerance (tolerance 0 means exact).</summary>
    public static bool WithinTolerance(double expected, double actual, double tolerance, string? mode)
    {
        var allowed = mode == "percent" ? Math.Abs(expected) * tolerance / 100.0 : tolerance;
        return Math.Abs(expected - actual) <= allowed + 1e-9 * Math.Max(1, allowed);
    }

    public static string FormatNumber(double v) =>
        v.ToString(Math.Abs(v) >= 100 && Math.Abs(v - Math.Round(v)) < 1e-9 ? "#,##0" : "#,##0.####", CultureInfo.InvariantCulture);

    /// <summary>The single number an answer stands for: its total, else its highest value, else its average.</summary>
    public static double? AnswerNumber(AnswerFiguresDto? f) => f == null ? null : f.Total ?? f.Max ?? f.Average;

    /// <summary>
    /// The figures an answer is judged by. The agent only reports figures for some answers (a plain COUNT(*) has none),
    /// so they are read from the rows its SQL returns: for ground truth both sides are then measured the same way.
    /// Accepted-figures (benchmark) items keep comparing what the agent reported.
    /// </summary>
    public static AnswerFiguresDto? FiguresFor(string expectation, EvalAgentAnswer a)
    {
        if (expectation == "figures") return a.Figures;
        var run = a.Result is { Success: not false } ? FiguresOf(a.Result) : null;
        if (expectation == "sql") return run ?? a.Figures;
        if (run is { Rows: 1, Total: not null }) return run;
        return AnswerNumber(a.Figures) != null ? a.Figures : run;
    }

    /// <summary>True when every value of each expected row is in its own row of the answer (extra columns are fine).</summary>
    public static bool SameRows(QueryModel expected, QueryModel? got)
    {
        static List<string> Cells(List<object> row) => row.Where(x => x != null).Select(x => (Convert.ToString(x, CultureInfo.InvariantCulture) ?? "").Trim().ToLowerInvariant()).ToList();
        var want = expected.Output?.Rows?.Data;
        var have = got?.Output?.Rows?.Data?.Select(Cells).ToList();
        if (want == null || have == null || want.Count != have.Count) return false;
        foreach (var row in want)
        {
            var cells = Cells(row);
            var at = have.FindIndex(h => cells.All(h.Contains));
            if (at < 0) return false;
            have.RemoveAt(at);
        }
        return true;
    }

    /// <summary>Ends a run that could not finish: what was not checked is an error, never a pass.</summary>
    public static void Abandon(EvalRunDoc run, DateTime now)
    {
        foreach (var r in run.Results.Where(r => r.Status == "running"))
        {
            r.Status = "error";
            r.Reason = "The run stopped before this question was checked.";
        }
        run.Status = "done";
        run.FinishedAt ??= now;
        Tally(run);
    }

    /// <summary>
    /// The person a scheduled run acts as, built from their account and role as they are now. Null when they no longer
    /// have an active account in the company that owns the schedule.
    /// </summary>
    public static ClaimsPrincipal? SchedulePrincipal(UserDB? user, RoleDB? role, long companyId, IDictionary<string, List<string>>? extras = null) =>
        user == null || user.CompanyId != companyId || !string.Equals(user.Status, "active", StringComparison.OrdinalIgnoreCase)
            ? null
            : ApplicationSessionPrincipalFactory.Create(user, role, extras);

    public static string DescribeFigures(AnswerFiguresDto? f)
    {
        if (f == null) return "no figures";
        var parts = new List<string> { $"{f.Rows:N0} rows" };
        if (f.Total != null) parts.Add($"total {FormatNumber(f.Total.Value)}");
        else if (f.Average != null) parts.Add($"average {FormatNumber(f.Average.Value)}");
        if (f.Max != null) parts.Add($"highest {FormatNumber(f.Max.Value)}" + (string.IsNullOrWhiteSpace(f.MaxLabel) ? "" : $" ({f.MaxLabel})"));
        return string.Join(" · ", parts);
    }

    /// <summary>The figures of a query result: rows, the last all-numeric column's total and highest value, and the label of the highest row.</summary>
    public static AnswerFiguresDto? FiguresOf(QueryModel? q)
    {
        var rows = q?.Output?.Rows?.Data;
        if (rows == null) return null;
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        int numCol = -1;
        for (var c = width - 1; c >= 0; c--)
        {
            var any = false; var all = true;
            foreach (var r in rows)
            {
                if (c >= r.Count || r[c] == null) continue;
                if (TryNumber(r[c], out _)) any = true; else { all = false; break; }
            }
            if (any && all) { numCol = c; break; }
        }
        var f = new AnswerFiguresDto { Rows = rows.Count };
        if (numCol < 0) return f;
        double total = 0; double? max = null; string? label = null;
        foreach (var r in rows)
        {
            if (numCol >= r.Count || r[numCol] == null || !TryNumber(r[numCol], out var v)) continue;
            total += v;
            if (max == null || v > max) { max = v; label = r.Where((x, i) => i != numCol && x != null && !TryNumber(x, out _)).Select(x => x.ToString()).FirstOrDefault(); }
        }
        f.Total = total; f.Max = max; f.MaxLabel = label;
        return f;
    }

    private static bool TryNumber(object? o, out double v)
    {
        v = 0;
        if (o == null) return false;
        if (o is string s0 && string.IsNullOrWhiteSpace(s0)) return false;
        if (o is bool) return false;
        if (o is IConvertible c && o is not string && o is not DateTime && o is not char) { try { v = c.ToDouble(CultureInfo.InvariantCulture); return true; } catch { return false; } }
        return double.TryParse(o.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    /// <summary>
    /// Compares the agent's figures with the ground truth's: same rows, the same total and highest value, and the same label
    /// for the highest row. Ground truth is exact: only floating-point noise is forgiven, and whole numbers must be equal.
    /// </summary>
    public static (string Status, string Reason) CompareFigures(AnswerFiguresDto? expected, AnswerFiguresDto? got)
    {
        if (expected == null) return ("error", "The ground-truth query returned no result to compare with.");
        if (got == null) return ("fail", "PulseIQ's answer has no comparable figures.");
        static bool Same(double? a, double? b)
        {
            if (a is not { } x || b is not { } y || x == y) return true;
            if (x == Math.Floor(x) && y == Math.Floor(y)) return false;
            return Math.Abs(x - y) <= Math.Max(1e-9, Math.Abs(x) * 1e-12);
        }
        static string Differ(string what, double a, double b)
        {
            var (x, y) = (FormatNumber(a), FormatNumber(b));
            if (x == y) (x, y) = (a.ToString("R", CultureInfo.InvariantCulture), b.ToString("R", CultureInfo.InvariantCulture));
            return $"{what} {x} → {y}";
        }
        var diffs = new List<string>();
        if (expected.Rows != got.Rows) diffs.Add($"rows {expected.Rows:N0} → {got.Rows:N0}");
        if (expected.Total != null && got.Total == null) diffs.Add("no total in the answer");
        else if (!Same(expected.Total, got.Total)) diffs.Add(Differ("total", expected.Total!.Value, got.Total!.Value));
        if (!Same(expected.Max, got.Max)) diffs.Add(Differ("highest", expected.Max!.Value, got.Max!.Value));
        if (!string.IsNullOrWhiteSpace(expected.MaxLabel)
            && !string.Equals(expected.MaxLabel.Trim(), got.MaxLabel?.Trim(), StringComparison.OrdinalIgnoreCase))
            diffs.Add($"top row {expected.MaxLabel} → {(string.IsNullOrWhiteSpace(got.MaxLabel) ? "not named" : got.MaxLabel)}");
        return diffs.Count == 0 ? ("pass", "Same rows, total and highest value as the ground truth.") : ("fail", "Differs from the ground truth: " + string.Join("; ", diffs));
    }

    /// <summary>
    /// Judges one question. An answer the agent could not give, a ground-truth query that cannot run, or an answer with no
    /// number to compare is an error or a fail, never a pass.
    /// </summary>
    public static async Task<EvalResultDoc> EvaluateAsync(
        BenchmarkItemDoc item,
        Func<Task<EvalAgentAnswer>> askAgent,
        Func<string, Task<QueryModel>> runGroundTruth)
    {
        var r = new EvalResultDoc { QuestionKey = item.Key ?? "", Question = item.Question, Expectation = TypeOf(item) };
        try
        {
            if (r.Expectation == "sql")
            {
                var invalid = ValidateGroundTruthSql(item.GroundTruthSql);
                r.GroundTruthSql = item.GroundTruthSql;
                if (invalid != null) return Err(r, invalid);
                var gt = await runGroundTruth(item.GroundTruthSql!);
                if (gt == null || gt.Success == false) return Err(r, "The ground-truth SQL could not run: " + Short(gt?.ErrorMessage));
                var expected = FiguresOf(gt);
                r.Expected = DescribeFigures(expected);
                var a = await askAgent();
                r.GeneratedSql = a.GeneratedSql;
                if (!a.Success) return Err(r, "PulseIQ could not answer the question" + (string.IsNullOrWhiteSpace(a.Error) ? "." : ": " + Short(a.Error)));
                var got = FiguresFor(r.Expectation, a);
                r.Actual = DescribeFigures(got);
                (r.Status, r.Reason) = CompareFigures(expected, got);
                // with no numbers to compare, a matching row count says nothing: the values themselves must match
                if (r.Status == "pass" && expected!.Total == null)
                    (r.Status, r.Reason) = SameRows(gt, a.Result)
                        ? ("pass", "Same rows and values as the ground truth.")
                        : ("fail", "Differs from the ground truth: the answer's values are not the expected ones.");
            }
            else if (r.Expectation == "value")
            {
                var tol = item.Tolerance ?? 0;
                var mode = item.ToleranceMode == "percent" ? "percent" : "absolute";
                r.Expected = $"{FormatNumber(item.ExpectedValue ?? 0)} (± {FormatNumber(tol)}{(mode == "percent" ? "%" : "")})";
                var a = await askAgent();
                r.GeneratedSql = a.GeneratedSql;
                if (!a.Success) return Err(r, "PulseIQ could not answer the question" + (string.IsNullOrWhiteSpace(a.Error) ? "." : ": " + Short(a.Error)));
                var n = AnswerNumber(FiguresFor(r.Expectation, a));
                if (n == null) { r.Status = "fail"; r.Actual = "no number"; r.Reason = "PulseIQ's answer has no single number to compare."; return r; }
                r.Actual = FormatNumber(n.Value);
                var ok = WithinTolerance(item.ExpectedValue ?? 0, n.Value, tol, mode);
                r.Status = ok ? "pass" : "fail";
                r.Reason = ok ? "Within the tolerance." : $"{FormatNumber(n.Value)} is outside {FormatNumber(item.ExpectedValue ?? 0)} ± {FormatNumber(tol)}{(mode == "percent" ? "%" : "")}.";
            }
            else // accepted figures (the existing benchmark)
            {
                r.Expected = DescribeFigures(item.Expected);
                var a = await askAgent();
                r.GeneratedSql = a.GeneratedSql;
                if (!a.Success) return Err(r, "The agent could not answer the question.");
                r.Actual = DescribeFigures(a.Figures);
                (r.Status, r.Reason) = PulseIqFeedbackService.Compare(item.Expected, a.Figures);
            }
        }
        catch (Exception ex)
        {
            return Err(r, "The question could not be checked: " + Short(ex.Message));
        }
        return r;
    }

    private static EvalResultDoc Err(EvalResultDoc r, string reason) { r.Status = "error"; r.Reason = reason; return r; }
    private static string Short(string? s) => string.IsNullOrWhiteSpace(s) ? "unknown error" : (s.Length > 300 ? s[..300] : s).Replace('\n', ' ');

    public static void Tally(EvalRunDoc run)
    {
        run.Total = run.Results.Count;
        run.Passed = run.Results.Count(x => x.Status == "pass");
        run.Failed = run.Results.Count(x => x.Status == "fail");
        run.Errors = run.Results.Count(x => x.Status == "error");
    }

    /// <summary>Keys of the runs to remove so that only the latest <paramref name="keep"/> remain.</summary>
    public static List<string> RunsToPrune(IEnumerable<EvalRunDoc> runs, int keep = MaxRuns) =>
        runs.OrderByDescending(r => r.StartedAt).Skip(keep).Where(r => r.Key != null).Select(r => r.Key!).ToList();

    /// <summary>Questions whose status differs between the previous finished run and the latest one.</summary>
    public static List<EvalChange> Changes(EvalRunDoc? latest, EvalRunDoc? previous)
    {
        var list = new List<EvalChange>();
        if (latest == null || previous == null) return list;
        var before = previous.Results.GroupBy(x => x.QuestionKey).ToDictionary(g => g.Key, g => g.First().Status);
        foreach (var r in latest.Results)
            if (before.TryGetValue(r.QuestionKey, out var was) && was != r.Status && r.Status != "running" && was != "running")
                list.Add(new EvalChange { QuestionKey = r.QuestionKey, Question = r.Question, From = was, To = r.Status });
        return list;
    }

    /// <summary>Defence in depth: a record belongs to the product only when both its company and product match.</summary>
    public static bool Belongs(long docCompany, long docProduct, long company, long product) => docCompany == company && docProduct == product;

    public static DateTime? NextRun(string frequency, DateTime from) => frequency switch
    {
        "daily" => from.AddDays(1),
        "weekly" => from.AddDays(7),
        _ => null,
    };

    public enum ScheduleAction { Skip, Run, Pause }

    /// <summary>A schedule that is due runs while its owner can still update the product; otherwise it pauses and says why.</summary>
    public static ScheduleAction Decide(EvalScheduleDoc s, bool ownerCanUpdate, DateTime now)
    {
        if (s.Frequency is not ("daily" or "weekly")) return ScheduleAction.Skip;
        if (s.NextRunAt == null || s.NextRunAt > now) return ScheduleAction.Skip;
        return ownerCanUpdate ? ScheduleAction.Run : ScheduleAction.Pause;
    }
}
