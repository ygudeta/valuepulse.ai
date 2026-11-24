using System.Globalization;
using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.Services.DataQuality;

/// <summary>
/// Single source of truth for DQ rule outcomes against a column profile snapshot.
/// Used by the quality job and by profile-detail APIs so pass/fail matches suggester condition IDs (<c>maxMissing</c>, <c>minValue</c>, etc.).
/// </summary>
/// <summary>The outcome of one rule on one snapshot.</summary>
/// <param name="Status">Success | Failed | Skipped (disabled or nothing to check) | Error | Unsupported (not checked automatically)</param>
/// <param name="MeasuredValue">The measured figure (null %, distinct ratio, age in days, or the share of rows that pass)</param>
/// <param name="FailingRows">How many rows break the rule, when it can be counted</param>
/// <param name="Detail">A plain sentence: what was found</param>
public sealed record RuleOutcome(string Status, double? MeasuredValue, long? FailingRows = null, string? Detail = null);

public static class DataQualityRuleEvaluator
{
    public static (string Status, double? MeasuredValue) Evaluate(
        DQRuleVertex rule,
        ColumnProfileSnapshotVertex profile,
        long totalRowCount)
    {
        var o = EvaluateDetailed(rule, profile, totalRowCount);
        return (o.Status, o.MeasuredValue);
    }

    /// <summary>
    /// Evaluates a rule against a column snapshot. Range and allowed-value rules use the failing-row counts the profiling
    /// query computed (so "12 rows out of range", not just pass/fail); numbers are compared as numbers.
    /// </summary>
    public static RuleOutcome EvaluateDetailed(DQRuleVertex rule, ColumnProfileSnapshotVertex profile, long totalRowCount)
    {
        if (!rule.IsEnabled) return new("Skipped", null, null, "The check is turned off");
        if (profile == null) return new("Skipped", null, null, "The column was not profiled in this run");
        try
        {
            var conditions = new RuleConditionHelper(rule.ConfiguredConditionsJson);
            var total = totalRowCount > 0 ? totalRowCount : profile.TotalCount;
            return rule.RuleDefinitionId?.ToLowerInvariant() switch
            {
                "accuracy" => EvaluateRange(rule, conditions, profile, total, "minScore", "maxScore"),
                "plausibility" => EvaluateRange(rule, conditions, profile, total, "minValue", "maxValue"),
                "completeness" => EvaluateCompleteness(conditions, profile, total),
                "uniqueness" => EvaluateUniqueness(conditions, profile, total),
                "timeliness" => EvaluateTimeliness(conditions, profile),
                "conformity" => EvaluateConformity(rule, profile, total),
                "validity" or "integrity" => EvaluateLookup(rule, profile, total),
                "consistency" => new("Unsupported", null, null, "Consistency across systems is reviewed by a person; it is not checked automatically"),
                _ => new("Unsupported", null, null, $"Rule type \"{rule.RuleDefinitionId}\" is not checked automatically")
            };
        }
        catch (Exception ex)
        {
            return new("Error", null, null, ex.Message);
        }
    }

    /// <param name="ok">what passing rows are, e.g. "are between 0 and 40"</param>
    /// <param name="notOk">what failing rows are, e.g. "are outside 0 to 40"</param>
    private static RuleOutcome FromCount(long failing, long total, string ok, string notOk)
    {
        var rate = total > 0 ? (double)failing / total : 0;
        return failing == 0
            ? new("Success", 1.0, 0, $"All {total:N0} rows {ok}")
            : new("Failed", Math.Round(1 - rate, 4), failing, $"{failing:N0} of {total:N0} rows ({rate:P1}) {notOk}");
    }

    private static RuleOutcome EvaluateRange(DQRuleVertex rule, RuleConditionHelper conditions, ColumnProfileSnapshotVertex profile, long total, string minKey, string maxKey)
    {
        var min = GetDouble(conditions, minKey);
        var max = GetDouble(conditions, maxKey);
        if (!min.HasValue && !max.HasValue) return new("Skipped", null, null, "No minimum or maximum is set");
        var bounds = min.HasValue && max.HasValue ? $"between {min} and {max}" : min.HasValue ? $"at least {min}" : $"at most {max}";
        // counted in the warehouse: how many rows are outside the range
        if (profile.RuleMetrics != null && profile.RuleMetrics.TryGetValue(rule.MetricKey("range"), out var outside))
            return FromCount(outside, total, $"are {bounds}", $"are not {bounds}");
        // fallback: the column's min and max, compared as numbers
        bool minOk = !min.HasValue || (TryNum(profile.MinValue, out var pMin) && pMin >= min.Value);
        bool maxOk = !max.HasValue || (TryNum(profile.MaxValue, out var pMax) && pMax <= max.Value);
        if (!TryNum(profile.MinValue, out _) && !TryNum(profile.MaxValue, out _))
            return new("Error", null, null, "The column's values are not numbers, so a range can't be checked");
        return minOk && maxOk
            ? new("Success", 1.0, 0, $"All values are {bounds} (min {profile.MinValue}, max {profile.MaxValue})")
            : new("Failed", 0.0, null, $"Values reach outside {bounds} (min {profile.MinValue}, max {profile.MaxValue})");
    }

    private static RuleOutcome EvaluateCompleteness(RuleConditionHelper conditions, ColumnProfileSnapshotVertex profile, long total)
    {
        var nullCheck = conditions.GetValue<string>("nullCheck");
        if (string.Equals(nullCheck, "disabled", StringComparison.OrdinalIgnoreCase))
            return new("Skipped", null, null, "The blank check is turned off");
        if (!profile.NullCount.HasValue) return new("Skipped", null, null, "Blank count was not measured");
        var nulls = profile.NullCount.Value;
        var maxMissing = GetLong(conditions, "maxMissing") ?? 0;
        var pct = total > 0 ? (double)nulls / total : 0;
        return nulls <= maxMissing
            ? new("Success", pct, nulls, nulls == 0 ? $"No blank values in {total:N0} rows" : $"{nulls:N0} blank values, within the {maxMissing:N0} allowed")
            : new("Failed", pct, nulls, $"{nulls:N0} of {total:N0} rows ({pct:P1}) are blank; {maxMissing:N0} allowed");
    }

    /// <summary>Duplicates among the filled values (blanks are a completeness question), within an optional tolerance.</summary>
    private static RuleOutcome EvaluateUniqueness(RuleConditionHelper conditions, ColumnProfileSnapshotVertex profile, long total)
    {
        if (!profile.DistinctCount.HasValue) return new("Skipped", null, null, "Distinct count was not measured");
        var filled = Math.Max(0, total - (profile.NullCount ?? 0));
        if (filled == 0) return new("Skipped", null, null, "No filled values to compare");
        var duplicates = Math.Max(0, filled - profile.DistinctCount.Value);
        var allowedPct = GetDouble(conditions, "maxDuplicatePercent") ?? 0;
        var pct = (double)duplicates / filled;
        var ratio = (double)profile.DistinctCount.Value / filled;
        return pct * 100 <= allowedPct + 1e-9
            ? new("Success", ratio, duplicates, duplicates == 0 ? $"All {filled:N0} filled values are unique" : $"{duplicates:N0} repeated values, within the {allowedPct}% allowed")
            : new("Failed", ratio, duplicates, $"{duplicates:N0} of {filled:N0} filled values ({pct:P1}) repeat another row");
    }

    private static RuleOutcome EvaluateTimeliness(RuleConditionHelper conditions, ColumnProfileSnapshotVertex profile)
    {
        var maxDays = GetDouble(conditions, "maxAgeDays");
        if (!maxDays.HasValue) return new("Skipped", null, null, "No maximum age is set");
        if (string.IsNullOrWhiteSpace(profile.MaxValue) ||
            !DateTime.TryParse(profile.MaxValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var maxDate))
            return new("Error", null, null, "The newest value is not a date, so freshness can't be checked");
        var age = (DateTime.UtcNow - maxDate.ToUniversalTime()).TotalDays;
        return age <= maxDays.Value
            ? new("Success", age, 0, $"Newest value is {age:0.#} days old (limit {maxDays} days)")
            : new("Failed", age, null, $"Newest value is {age:0.#} days old; the limit is {maxDays} days");
    }

    private static RuleOutcome EvaluateConformity(DQRuleVertex rule, ColumnProfileSnapshotVertex profile, long total)
    {
        var m = profile.RuleMetrics;
        long? regexFails = m != null && (m.TryGetValue(rule.Key ?? "", out var a) || (!string.IsNullOrEmpty(rule.Id) && m.TryGetValue(rule.Id, out a))) ? a : null;
        long? valueFails = m != null && m.TryGetValue(rule.MetricKey("values"), out var b) ? b : null;
        if (regexFails == null && valueFails == null)
            return new("Skipped", null, null, "No format or allowed values to check");
        var failing = Math.Max(regexFails ?? 0, valueFails ?? 0);
        return FromCount(failing, total, valueFails != null ? "have an allowed value" : "match the required format", valueFails != null ? "have a value that is not allowed" : "don't match the required format");
    }

    private static RuleOutcome EvaluateLookup(DQRuleVertex rule, ColumnProfileSnapshotVertex profile, long total)
    {
        if (profile.RuleMetrics != null && profile.RuleMetrics.TryGetValue(rule.MetricKey("lookup"), out var missing))
            return missing < 0
                ? new("Error", null, null, "The lookup table could not be read")
                : FromCount(missing, total, "are found in the lookup table", "are missing from the lookup table");
        return new("Skipped", null, null, "No lookup table and field are set");
    }

    private static bool TryNum(string? s, out double v) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private static long? GetLong(RuleConditionHelper conditions, string key)
    {
        var n = conditions.GetValue<long?>(key);
        if (n.HasValue) return n;
        var s = conditions.GetValue<string>(key);
        if (string.IsNullOrWhiteSpace(s)) return null;
        return long.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var l) ? l : null;
    }

    private static double? GetDouble(RuleConditionHelper conditions, string key)
    {
        var n = conditions.GetValue<double?>(key);
        if (n.HasValue) return n;
        var s = conditions.GetValue<string>(key);
        if (string.IsNullOrWhiteSpace(s)) return null;
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static int? GetInt(RuleConditionHelper conditions, string key)
    {
        var n = conditions.GetValue<int?>(key);
        if (n.HasValue) return n;
        var s = conditions.GetValue<string>(key);
        if (string.IsNullOrWhiteSpace(s)) return null;
        return int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var i) ? i : null;
    }
}
