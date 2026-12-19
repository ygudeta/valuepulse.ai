namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// One table's columns as the source showed them at a refresh. A new snapshot is stored only when the table is first
/// seen or its columns changed; older ones are kept (history), the newest is current.
/// </summary>
public class SchemaSnapshotDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    public string TableKey { get; set; } = "";
    public string TableName { get; set; } = "";
    public DateTime TakenAt { get; set; } = DateTime.UtcNow;
    /// <summary>[{name,type,nullable}] as JSON.</summary>
    public string ColumnsJson { get; set; } = "[]";
    /// <summary>True for a snapshot that records the table as dropped (no columns).</summary>
    public bool Dropped { get; set; }
}

/// <summary>The difference between two snapshots of one table, labelled breaking or safe, and its review.</summary>
public class SchemaChangeDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    public string TableKey { get; set; } = "";
    public string TableName { get; set; } = "";
    public DateTime DetectedAt { get; set; } = DateTime.UtcNow;
    public long? FromSnapshotId { get; set; }
    public long ToSnapshotId { get; set; }
    /// <summary>[{kind,column,from,to,breaking}] as JSON.</summary>
    public string ChangesJson { get; set; } = "[]";
    public int Breaking { get; set; }
    public int Safe { get; set; }
    public DateTime? NotifiedAt { get; set; }
    public long? ReviewedBy { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTime? ReviewedAt { get; set; }
}

/// <summary>One metadata refresh of a connection as seen by schema drift: ok, failed, or suspect (too many tables missing to trust).</summary>
public class SchemaRefreshDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    /// <summary>ok, failed, suspect</summary>
    public string Status { get; set; } = "ok";
    public string? Error { get; set; }
    public int Tables { get; set; }
    public int Changes { get; set; }
}
