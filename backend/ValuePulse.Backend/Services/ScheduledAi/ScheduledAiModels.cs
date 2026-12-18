using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.BoardDelivery;

namespace ValuePulse.Backend.API.Services.ScheduledAi;

/// <summary>
/// A PulseIQ question that runs again on its own (daily / weekly / monthly, or checked for a condition on the answer's
/// headline number) and is delivered to a CollabIQ channel, a direct message or in-platform mail. Only its creator sees it.
/// </summary>
public sealed class ScheduledAiTaskDoc
{
    [JsonPropertyName("_key")] public string Key { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("createdById")] public long CreatedById { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("productId")] public long ProductId { get; set; }
    [JsonPropertyName("productName")] public string? ProductName { get; set; }

    /// <summary>schedule | condition</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "schedule";
    /// <summary>daily | weekly | monthly (kind = schedule)</summary>
    [JsonPropertyName("frequency")] public string Frequency { get; set; } = "weekly";
    [JsonPropertyName("hour")] public int Hour { get; set; } = 8;
    [JsonPropertyName("minute")] public int Minute { get; set; }
    /// <summary>weekly: 0 = Sunday … 6 = Saturday</summary>
    [JsonPropertyName("weekday")] public int Weekday { get; set; } = 1;
    /// <summary>monthly: 1-28</summary>
    [JsonPropertyName("day")] public int Day { get; set; } = 1;
    [JsonPropertyName("timeZone")] public string TimeZone { get; set; } = "UTC";
    /// <summary>The cron the recurring job runs (derived from the fields above).</summary>
    [JsonPropertyName("cron")] public string Cron { get; set; } = "";

    /// <summary>&gt; &gt;= &lt; &lt;= = (kind = condition), against the answer's headline number as it is shown.</summary>
    [JsonPropertyName("conditionOp")] public string? ConditionOp { get; set; }
    [JsonPropertyName("conditionValue")] public double? ConditionValue { get; set; }
    /// <summary>hourly | daily (kind = condition)</summary>
    [JsonPropertyName("checkEvery")] public string CheckEvery { get; set; } = "daily";
    /// <summary>Whether the last successful check found the condition met (so a task that stays met sends once).</summary>
    [JsonPropertyName("conditionMet")] public bool ConditionMet { get; set; }

    /// <summary>channel | dm | email</summary>
    [JsonPropertyName("destKind")] public string DestKind { get; set; } = "channel";
    [JsonPropertyName("channelId")] public string? ChannelId { get; set; }
    [JsonPropertyName("personId")] public long? PersonId { get; set; }
    /// <summary>"#airline-360", "Dana Lee (direct message)", "Dana Lee (mail)"</summary>
    [JsonPropertyName("destName")] public string DestName { get; set; } = "";

    [JsonPropertyName("paused")] public bool Paused { get; set; }
    [JsonPropertyName("pausedReason")] public string? PausedReason { get; set; }
    [JsonPropertyName("nextAt")] public DateTime? NextAt { get; set; }
    [JsonPropertyName("lastRunAt")] public DateTime? LastRunAt { get; set; }
    /// <summary>delivered | checked | failed | delivery-failed | no-access</summary>
    [JsonPropertyName("lastStatus")] public string? LastStatus { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One run of a task: what was asked, the answer, its SQL, the checked number and where it went.</summary>
public sealed class ScheduledAiRunDoc
{
    [JsonPropertyName("_key")] public string Key { get; set; } = "";
    [JsonPropertyName("taskKey")] public string TaskKey { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;
    /// <summary>schedule | condition | run-now</summary>
    [JsonPropertyName("trigger")] public string Trigger { get; set; } = "schedule";
    /// <summary>delivered | checked | failed | delivery-failed | no-access</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "failed";
    [JsonPropertyName("answer")] public string? Answer { get; set; }
    [JsonPropertyName("columns")] public List<string>? Columns { get; set; }
    [JsonPropertyName("rows")] public List<List<string>>? Rows { get; set; }
    [JsonPropertyName("sql")] public string? Sql { get; set; }
    /// <summary>The headline number checked (condition tasks).</summary>
    [JsonPropertyName("value")] public double? Value { get; set; }
    [JsonPropertyName("met")] public bool? Met { get; set; }
    [JsonPropertyName("delivered")] public bool Delivered { get; set; }
    /// <summary>"Posted to #airline-360", or why it was not sent.</summary>
    [JsonPropertyName("delivery")] public string? Delivery { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("durationMs")] public long DurationMs { get; set; }
}

public sealed class ScheduledAiTaskInput
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("question")] public string? Question { get; set; }
    [JsonPropertyName("productId")] public long ProductId { get; set; }
    [JsonPropertyName("kind")] public string? Kind { get; set; }
    [JsonPropertyName("frequency")] public string? Frequency { get; set; }
    [JsonPropertyName("hour")] public int? Hour { get; set; }
    [JsonPropertyName("minute")] public int? Minute { get; set; }
    [JsonPropertyName("weekday")] public int? Weekday { get; set; }
    [JsonPropertyName("day")] public int? Day { get; set; }
    [JsonPropertyName("timeZone")] public string? TimeZone { get; set; }
    [JsonPropertyName("conditionOp")] public string? ConditionOp { get; set; }
    /// <summary>A number, or text that should read as one; anything else is refused with a plain message.</summary>
    [JsonPropertyName("conditionValue")] public JsonElement? ConditionValue { get; set; }
    [JsonPropertyName("checkEvery")] public string? CheckEvery { get; set; }
    [JsonPropertyName("destKind")] public string? DestKind { get; set; }
    [JsonPropertyName("channelId")] public string? ChannelId { get; set; }
    [JsonPropertyName("personId")] public long? PersonId { get; set; }
}

/// <summary>The answer of one asked question, as stored and delivered.</summary>
public sealed class ScheduledAiAnswer
{
    public string Text { get; set; } = "";
    public string? Sql { get; set; }
    public List<string>? Columns { get; set; }
    public List<List<string>>? Rows { get; set; }
    /// <summary>The headline number as shown (null when the answer has none).</summary>
    public double? Value { get; set; }
}

/// <summary>A refusal with the HTTP status to send (400 = fix the form, 404 = not yours / not found).</summary>
public sealed class ScheduledAiException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>The creator can't run this any more (account gone, no access to the data product).</summary>
public sealed class ScheduledAiNoAccessException(string message) : Exception(message);

/// <summary>The rules that need no database: cron, words, the headline number, the condition, the message.</summary>
public static class ScheduledAiRules
{
    public static readonly string[] Ops = { ">", ">=", "<", "<=", "=" };
    public static readonly string[] Frequencies = { "daily", "weekly", "monthly" };
    public const int MaxQuestion = 1000;
    public const int MaxTasksPerPerson = 50;
    /// <summary>The largest condition number, either sign (a quadrillion: far above any rate, count or amount in an answer).</summary>
    public const double MaxConditionValue = 1e15;

    /// <summary>
    /// The condition number as sent: a JSON number, or text as shown ("2.3%"). Null when it is missing, not a number,
    /// not finite (NaN, infinity, or too large for a double) or outside ±<see cref="MaxConditionValue"/>: such a threshold
    /// would make every comparison false (or meaningless) and silently turn the alert off.
    /// </summary>
    public static double? ConditionNumber(JsonElement? value)
    {
        double? number = value switch
        {
            { ValueKind: JsonValueKind.Number } v => v.TryGetDouble(out var d) ? d : null,
            { ValueKind: JsonValueKind.String } v => ParseNumber(v.GetString()),
            _ => null,
        };
        return number is { } n && double.IsFinite(n) && Math.Abs(n) <= MaxConditionValue ? n : null;
    }

    /// <summary>
    /// The link back to the task in a message. Uses the app's public address (<c>Collab:AppUrl</c>, the setting every
    /// CollabIQ notification already uses, set by the deploy kit); without it the link is site-relative, so it still opens
    /// the task inside the app instead of pointing at a machine that isn't there.
    /// </summary>
    public static string TaskUrl(string? appUrl, string key) => $"{(appUrl ?? "").Trim().TrimEnd('/')}/?scheduled={Uri.EscapeDataString(key)}";

    public static string BuildCron(ScheduledAiTaskDoc t) => t.Kind == "condition"
        ? (t.CheckEvery == "hourly" ? "0 * * * *" : $"{t.Minute} {t.Hour} * * *")
        : t.Frequency switch
        {
            "daily" => $"{t.Minute} {t.Hour} * * *",
            "monthly" => $"{t.Minute} {t.Hour} {t.Day} * *",
            _ => $"{t.Minute} {t.Hour} * * {t.Weekday}",
        };

    public static Schedule ScheduleOf(ScheduledAiTaskDoc t) =>
        new() { Id = ScheduleRules.MainId, Cron = t.Cron, Timezone = t.TimeZone, Mode = "simple", Paused = t.Paused ? true : null };

    /// <summary>The next scheduled run after <paramref name="after"/> (UTC); null when paused.</summary>
    public static DateTime? NextRun(ScheduledAiTaskDoc t, DateTime after) =>
        t.Paused ? null : ScheduleRules.NextOccurrence(ScheduleOf(t), new DateTimeOffset(DateTime.SpecifyKind(after, DateTimeKind.Utc)))?.UtcDateTime;

    /// <summary>"Every Monday at 8:00 AM (Europe/London)" or "When the answer is above 2, checked every day at 6:00 AM".</summary>
    public static string Cadence(ScheduledAiTaskDoc t)
    {
        if (t.Kind != "condition") return $"{ScheduleRules.Describe(ScheduleOf(t))} ({t.TimeZone})";
        var op = t.ConditionOp switch { ">" => "above", ">=" => "at or above", "<" => "below", "<=" => "at or below", _ => "equal to" };
        var every = t.CheckEvery == "hourly" ? "every hour" : $"every day at {new DateTime(2000, 1, 1, t.Hour, t.Minute, 0).ToString("h:mm tt", CultureInfo.InvariantCulture)} ({t.TimeZone})";
        return $"When the answer is {op} {t.ConditionValue?.ToString(CultureInfo.InvariantCulture)}, checked {every}";
    }

    /// <summary>Whether a condition run delivers: only when met, and not again while it stays met (Run now always delivers).</summary>
    public static bool ShouldSend(bool met, bool wasMet, string trigger) => met && (trigger == "run-now" || !wasMet);

    /// <summary>A number as typed in an answer: "2.3%", "$1,204", "41,016" → 2.3, 1204, 41016. Null when it is not a number.</summary>
    public static double? ParseNumber(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = Regex.Replace(s.Trim(), @"[\s$€£%,]", "");
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;
    }

    // a label column is named by its LAST word (id, year, month ...) or a camelCase "...Id"; 'Paid', 'Valid' or 'Number of Flights' are measures
    static readonly Regex LabelColumn = new(@"(^|[\s_])(?i:id|ids|year|years|month|months|day|week|weeks|quarter|date|dates|rank|no|number|code)$|[a-z]Id$");

    /// <summary>
    /// The answer's headline number for a condition. A one-row result gives its one measure: the only numeric cell, as shown
    /// ("2.3%" is 2.3), ignoring cells in label columns such as year or id. When the row still has several numbers it is
    /// ambiguous and gives null (the run is then recorded as failed with a readable reason) rather than guessing.
    /// Several rows give the total (or, for a rate, the average) over the full result when PulseIQ computed one.
    /// </summary>
    public static double? Headline(List<List<string>>? rows, double? total, double? average, List<string>? columns = null)
    {
        if (rows is { Count: 1 })
        {
            var cells = rows[0];
            var numbers = new List<double>();
            for (var i = 0; i < cells.Count; i++)
            {
                if (ParseNumber(cells[i]) is not { } v) continue;
                if (columns != null && i < columns.Count && LabelColumn.IsMatch(columns[i])) continue;
                numbers.Add(v);
            }
            return numbers.Count == 1 ? numbers[0] : null;
        }
        return rows is { Count: > 1 } || rows == null ? total ?? average : null;
    }

    /// <summary>Text, SQL and first table out of a PulseIQ answer (the chunks serialized as the chat shows them).</summary>
    public static ScheduledAiAnswer Extract(JsonElement chunks)
    {
        var prose = new List<string>();
        var answer = new ScheduledAiAnswer();
        void Walk(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Array) { foreach (var c in node.EnumerateArray()) Walk(c); return; }
            if (node.ValueKind != JsonValueKind.Object) return;
            var type = node.TryGetProperty("type", out var ty) && ty.ValueKind == JsonValueKind.String ? ty.GetString() : null;
            node.TryGetProperty("data", out var data);
            switch (type)
            {
                case "markdown" or "html" when data.ValueKind == JsonValueKind.String:
                    var text = type == "html" ? WebUtility.HtmlDecode(Regex.Replace(data.GetString() ?? "", "<[^>]+>", " ")) : data.GetString() ?? "";
                    text = Regex.Replace(text, @"[ \t]+", " ").Trim();
                    if (text.Length > 0) prose.Add(text);
                    break;
                case "sql" when data.ValueKind == JsonValueKind.String:
                    answer.Sql ??= data.GetString();
                    break;
                case "table" when answer.Columns == null && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("columns", out var cols) && cols.ValueKind == JsonValueKind.Array:
                    answer.Columns = cols.EnumerateArray().Select(c => c.ToString()).ToList();
                    answer.Rows = data.TryGetProperty("rows", out var rs) && rs.ValueKind == JsonValueKind.Array
                        ? rs.EnumerateArray().Take(200).Select(r => r.EnumerateArray().Select(c => c.ToString()).ToList()).ToList() : new();
                    if (data.TryGetProperty("executedSql", out var ex) && ex.ValueKind == JsonValueKind.String) answer.Sql ??= ex.GetString();
                    break;
            }
            // tabs and evidence carry the answer's parts one level down
            if (node.TryGetProperty("chunks", out var inner)) Walk(inner);
            if (data.ValueKind == JsonValueKind.Array) Walk(data);
        }
        Walk(chunks);
        answer.Text = PlainTables(string.Join("\n\n", prose));
        return answer;
    }

    /// <summary>The chat shows markdown tables as raw pipes (and "a_b" as italics): turn each table row in the text into a plain "• column: value" line.</summary>
    public static string PlainTables(string text)
    {
        var lines = text.Split('\n');
        var output = new List<string>();
        List<string>? header = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (!(line.StartsWith('|') && line.EndsWith('|') && line.Length > 1)) { header = null; output.Add(raw); continue; }
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToList();
            if (cells.All(c => c.Length > 0 && c.All(ch => ch is '-' or ':' or ' '))) continue; // the --- line
            if (header == null) { header = cells.Select(c => c.Replace('_', ' ').Replace("*", "")).ToList(); continue; } // the header row names the columns
            output.Add("• " + string.Join(" · ", cells.Select((c, i) => (i < header.Count ? header[i] + ": " : "") + c.Replace("*", ""))));
        }
        return string.Join("\n", output);
    }

    // ---------------------------------------------------------------- the message people read

    /// <summary>Text for a channel or direct message: name, time, answer, a small table, a link to the task.</summary>
    public static string Message(ScheduledAiTaskDoc t, ScheduledAiAnswer a, DateTime at, string taskUrl, double? value, bool condition)
    {
        var sb = new StringBuilder();
        sb.Append("🗓 ").Append(t.Name).Append(" · ").AppendLine(at.ToString("MMM d, yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture)).AppendLine();
        if (condition && value != null) sb.Append("The answer is ").Append(value.Value.ToString("0.##", CultureInfo.InvariantCulture)).Append(", which is ").Append(Cadence(t).Replace("When the answer is ", "").Split(", checked")[0]).AppendLine(".").AppendLine();
        sb.AppendLine(Trim(a.Text, 3000));
        if (a.Columns is { Count: > 0 } && a.Rows is { Count: > 0 })
        {
            // plain lines, not a markdown table: the chat does not draw tables, and "a_b" would turn into italics
            sb.AppendLine();
            foreach (var r in a.Rows.Take(10))
                sb.AppendLine("• " + string.Join(" · ", r.Select((c, i) => (i < a.Columns.Count ? Label(a.Columns[i]) + ": " : "") + Cell(c))));
            if (a.Rows.Count > 10) sb.AppendLine().Append("Showing 10 of ").Append(a.Rows.Count).AppendLine(" rows; the full table is in the task's history.");
        }
        sb.AppendLine().Append("Question: ").AppendLine(t.Question).Append("Open the task: ").Append(taskUrl);
        return Trim(sb.ToString(), 7800);
    }

    public static string Html(ScheduledAiTaskDoc t, ScheduledAiAnswer a, DateTime at, string taskUrl)
    {
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder("<div style=\"font-family:Arial,Helvetica,sans-serif;color:#202124;max-width:640px;margin:0 auto;padding:24px\">");
        sb.Append($"<h2 style=\"font-weight:500;font-size:20px;margin:0 0 4px\">{E(t.Name)}</h2><p style=\"color:#5f6368;font-size:12px;margin:0 0 16px\">{E(at.ToString("MMM d, yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture))}</p>");
        foreach (var p in Trim(a.Text, 3000).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)) sb.Append($"<p style=\"font-size:14px;line-height:21px\">{E(p)}</p>");
        if (a.Columns is { Count: > 0 } && a.Rows is { Count: > 0 })
        {
            sb.Append("<table style=\"border-collapse:collapse;font-size:13px\"><tr>").Append(string.Concat(a.Columns.Select(c => $"<th style=\"text-align:left;border-bottom:1px solid #dadce0;padding:4px 10px\">{E(c)}</th>"))).Append("</tr>");
            foreach (var r in a.Rows.Take(10)) sb.Append("<tr>").Append(string.Concat(r.Select(c => $"<td style=\"padding:4px 10px\">{E(c)}</td>"))).Append("</tr>");
            sb.Append("</table>");
        }
        sb.Append($"<p style=\"font-size:12px;color:#5f6368;margin-top:18px\">Question: {E(t.Question)}</p><p><a href=\"{E(taskUrl)}\">Open the task</a></p></div>");
        return sb.ToString();
    }

    /// <summary>A column name for people: "cancelled_flight_count" reads "cancelled flight count" and cannot turn into italics.</summary>
    static string Label(string? s) => Cell(s).Replace('_', ' ');
    static string Cell(string? s) => (s ?? "").Replace("\n", " ").Replace("*", "");
    static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
