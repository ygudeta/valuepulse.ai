namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A freshness and row-volume monitor on one table. Checks read metadata or run one aggregate query
/// (MAX of a timestamp column, COUNT); no row values are read or stored.
/// </summary>
public class DataMonitorDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>Graph key of the table (without the "Table/" prefix).</summary>
    public string TableKey { get; set; } = "";
    public long ConnectionId { get; set; }
    /// <summary>The person notified about incidents (whoever enabled the monitor).</summary>
    public long OwnerId { get; set; }
    public bool Enabled { get; set; } = true;
    public bool FreshnessOn { get; set; } = true;
    /// <summary>Timestamp column to take the newest value from; empty: the platform's table metadata.</summary>
    public string? FreshnessColumn { get; set; }
    public int MaxAgeMinutes { get; set; } = 1440;
    public bool VolumeOn { get; set; } = true;
    /// <summary>fixed or learned</summary>
    public string VolumeMode { get; set; } = "learned";
    public long? MinRows { get; set; }
    public long? MaxRows { get; set; }
    public int ScheduleMinutes { get; set; } = 60;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastCheckedAt { get; set; }
}

/// <summary>One check of a monitor: what it saw and what the limits were. Numbers only.</summary>
public class DataMonitorCheckDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long MonitorId { get; set; }
    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
    public double? AgeMinutes { get; set; }
    public long? RowCount { get; set; }
    public double? MaxAgeMinutes { get; set; }
    public long? LowRows { get; set; }
    public long? HighRows { get; set; }
    public bool FreshnessBreach { get; set; }
    public bool VolumeBreach { get; set; }
    /// <summary>A plain message when the check itself could not run.</summary>
    public string? Error { get; set; }
}

/// <summary>One incident: a breach of one kind on one monitor. At most one is open per monitor and kind.</summary>
public class DataMonitorIncidentDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long MonitorId { get; set; }
    public string TableKey { get; set; } = "";
    /// <summary>freshness or volume</summary>
    public string Kind { get; set; } = "freshness";
    /// <summary>Open or Closed</summary>
    public string Status { get; set; } = "Open";
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public int Breaches { get; set; } = 1;
    public string? Detail { get; set; }
    public DateTime? SnoozedUntil { get; set; }
    /// <summary>Times the owner was notified for this incident (1 on opening, +1 after a snooze ends and it still breaches).</summary>
    public int Notices { get; set; }
}
