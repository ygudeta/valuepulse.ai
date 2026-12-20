using System.Globalization;

namespace ValuePulse.Backend.API.Services.DataMonitors;

/// <summary>What a check saw: the newest timestamp (when freshness is on) and the row count. Never row values.</summary>
public sealed record MonitorReading(DateTime? Newest, long? Rows);

/// <summary>The table a monitor watches, as the source needs it named.</summary>
public sealed record MonitorTable(string Key, string Name, string? Path, string? Database, string? Schema, string Platform, long ConnectionId, long CompanyId);

/// <summary>An estimate shown before enabling a monitor on a platform that bills for queries.</summary>
public sealed record MonitorCost(string Platform, int ChecksPerDay, string Unit, double PerDay, string Note);

/// <summary>Pure rules: the SQL a check may run, the cost estimate, learned bounds and the breach decision.</summary>
public static class DataMonitorRules
{
    public static readonly int[] SnoozeHours = { 1, 4, 24, 168 };

    private static string Q(string platform, string id) => platform switch
    {
        "bigquery" or "databricks" or "mysql" => "`" + id.Replace("`", "") + "`",
        "mssql" => "[" + id.Replace("]", "") + "]",
        _ => "\"" + id.Replace("\"", "") + "\"",
    };

    private static string Lit(string v) => "'" + v.Replace("'", "''") + "'";

    /// <summary>Platforms whose table metadata holds a last-changed time and a row count.</summary>
    public static bool HasMetadata(string platform) => platform is "bigquery" or "snowflake";

    /// <summary>
    /// The one statement a check runs.
    /// With a timestamp column: one aggregate (MAX of the column, COUNT). Without: a metadata read only.
    /// </summary>
    public static string? CheckSql(MonitorTable t, string? column)
    {
        var p = t.Platform.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(column))
        {
            if (p == "bigquery")
            {
                var proj = string.IsNullOrEmpty(t.Database) ? "" : Q(p, t.Database) + ".";
                return $"SELECT UNIX_SECONDS(TIMESTAMP_MILLIS(last_modified_time)) AS newest, row_count AS rows_total FROM {proj}{Q(p, t.Schema ?? "")}.`__TABLES__` WHERE table_id = {Lit(t.Name)}";
            }
            if (p == "snowflake")
            {
                var db = string.IsNullOrEmpty(t.Database) ? "" : Q(p, t.Database) + ".";
                return $"SELECT DATE_PART(EPOCH_SECOND, LAST_ALTERED) AS newest, ROW_COUNT AS rows_total FROM {db}INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = {Lit(t.Schema ?? "")} AND TABLE_NAME = {Lit(t.Name)}";
            }
            // no metadata on this platform: only the row count is available (the monitor refuses freshness without a column)
            var only = (string.IsNullOrEmpty(t.Schema) ? "" : Q(p, t.Schema) + ".") + Q(p, t.Name);
            return $"SELECT NULL AS newest, COUNT(*) AS rows_total FROM {only}";
        }
        var from = (string.IsNullOrEmpty(t.Schema) ? "" : Q(p, t.Schema) + ".") + Q(p, t.Name);
        return $"SELECT {EpochOfMax(p, Q(p, column))} AS newest, COUNT(*) AS rows_total FROM {from}";
    }

    /// <summary>
    /// The newest timestamp as seconds since 1970 (UTC), so the value does not depend on how a connector writes dates
    /// or on the server's time zone.
    /// </summary>
    private static string EpochOfMax(string platform, string col) => platform switch
    {
        "bigquery" => $"UNIX_SECONDS(TIMESTAMP(MAX({col})))",
        "snowflake" => $"DATE_PART(EPOCH_SECOND, MAX({col}))",
        "mysql" or "databricks" => $"UNIX_TIMESTAMP(MAX({col}))",
        "mssql" => $"DATEDIFF_BIG(SECOND, '1970-01-01', MAX({col}))",
        "oracledb" => $"(CAST(MAX({col}) AS DATE) - DATE '1970-01-01') * 86400",
        _ => $"EXTRACT(EPOCH FROM MAX({col}))",
    };

    /// <summary>Checks per day for a schedule in minutes.</summary>
    public static int ChecksPerDay(int scheduleMinutes) => Math.Max(1, 1440 / Math.Max(5, scheduleMinutes));

    /// <summary>
    /// What a day of checks may cost. Only BigQuery and Snowflake bill per query; the others return null (no cost box).
    /// BigQuery bills at least 10 MB per query; Snowflake at least 60 seconds of an X-Small warehouse if it has to wake.
    /// </summary>
    public static MonitorCost? Cost(string platform, int scheduleMinutes, bool viaColumn)
    {
        var p = (platform ?? "").ToLowerInvariant();
        var n = ChecksPerDay(scheduleMinutes);
        if (p == "bigquery")
            return new MonitorCost(p, n, "MB scanned per day", n * 10.0,
                viaColumn ? "At least 10 MB billed per check; more if the timestamp column is large. Choosing platform metadata keeps it at the 10 MB minimum."
                          : "A metadata read, billed at the 10 MB minimum per check.");
        if (p == "snowflake")
            return new MonitorCost(p, n, "credits per day (at most)", Math.Round(n * (1.0 / 60), 3),
                "Upper bound, if the warehouse has to wake for each check (60 seconds on an X-Small warehouse). Metadata reads use none when it is already running.");
        return null;
    }

    /// <summary>Learned bounds from earlier row counts: mean ± the larger of 3 standard deviations and 10% of the mean. Null until 5 checks exist.</summary>
    public static (long Low, long High)? LearnedBounds(IReadOnlyCollection<long> earlier)
    {
        if (earlier.Count < 5) return null;
        var mean = earlier.Average(x => (double)x);
        var sd = Math.Sqrt(earlier.Average(x => Math.Pow(x - mean, 2)));
        var band = Math.Max(3 * sd, 0.1 * mean);
        return ((long)Math.Max(0, Math.Floor(mean - band)), (long)Math.Ceiling(mean + band));
    }

    public sealed record Verdict(bool FreshnessBreach, bool VolumeBreach, double? AgeMinutes, long? Low, long? High, string? FreshnessDetail, string? VolumeDetail);

    /// <summary>Judges one reading against the monitor's limits (<paramref name="learned"/> is used in learned volume mode).</summary>
    public static Verdict Judge(DateTime now, MonitorSettings m, MonitorReading r, (long Low, long High)? learned)
    {
        double? age = r.Newest is DateTime n ? Math.Max(0, (now - DateTime.SpecifyKind(n, DateTimeKind.Utc)).TotalMinutes) : null;
        var fresh = m.FreshnessOn && age is double a && a > m.MaxAgeMinutes;
        var fd = fresh ? $"The newest data is {Human(age!.Value)} old; the limit is {Human(m.MaxAgeMinutes)}." : null;
        long? lo = null, hi = null;
        if (m.VolumeOn) (lo, hi) = m.VolumeMode == "fixed" ? (m.MinRows, m.MaxRows) : learned is { } l ? (l.Low, l.High) : (null, null);
        var vol = m.VolumeOn && r.Rows is long c && ((lo != null && c < lo) || (hi != null && c > hi));
        var vd = vol ? $"The table has {c_(r.Rows!.Value)} rows; the allowed range is {(lo == null ? "no minimum" : c_(lo.Value))} to {(hi == null ? "no maximum" : c_(hi.Value))}." : null;
        return new Verdict(fresh, vol, age, lo, hi, fd, vd);
    }

    private static string c_(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

    public static string Human(double minutes) =>
        minutes < 90 ? $"{Math.Round(minutes)} min" : minutes < 2880 ? $"{Math.Round(minutes / 60, 1)} h" : $"{Math.Round(minutes / 1440, 1)} days";
}

/// <summary>The settings a judgement needs.</summary>
public sealed record MonitorSettings(bool FreshnessOn, int MaxAgeMinutes, bool VolumeOn, string VolumeMode, long? MinRows, long? MaxRows);
