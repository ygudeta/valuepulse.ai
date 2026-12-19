using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// One description, tag, owner or grant a warehouse catalog holds for a table or column, kept apart from the values people
/// write in ValuePulse (no existing field is changed to store it). Rows are never duplicated: the same source state reads
/// back as the same row.
/// </summary>
public class SourceDetailDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    [MaxLength(30)] public string Platform { get; set; } = "";
    /// <summary>Key of the table in the catalog graph (without the "Table/" prefix).</summary>
    [MaxLength(200)] public string TableKey { get; set; } = "";
    /// <summary>Key of the column; empty for a table-level detail.</summary>
    [MaxLength(200)] public string ColumnKey { get; set; } = "";
    [MaxLength(200)] public string SchemaName { get; set; } = "";
    [MaxLength(300)] public string TableName { get; set; } = "";
    [MaxLength(300)] public string ColumnName { get; set; } = "";
    /// <summary>description | tag | owner | grant</summary>
    [MaxLength(12)] public string Kind { get; set; } = "";
    /// <summary>Tag or label name, grantee, owner, or "description".</summary>
    [MaxLength(300)] public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    [MaxLength(64)] public string ValueHash { get; set; } = "";
    /// <summary>The description text the sync itself wrote into the catalog (so a later different text is known to be a person's).</summary>
    public string? AppliedText { get; set; }
    public DateTime FirstSeenAt { get; set; } = DateTime.UtcNow;
    public DateTime SyncedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Set when the source no longer holds it; hidden from catalog pages.</summary>
    public DateTime? RemovedAt { get; set; }
}

/// <summary>The summary of one sync run: counts, and each item skipped with the missing privilege or edition and the fix.</summary>
public class SourceSyncRunDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    [MaxLength(30)] public string Platform { get; set; } = "";
    /// <summary>manual | schedule</summary>
    [MaxLength(10)] public string Trigger { get; set; } = "manual";
    public long? ById { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    /// <summary>ok | partial | failed</summary>
    [MaxLength(10)] public string Status { get; set; } = "ok";
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int KeptEdit { get; set; }
    public int Skipped { get; set; }
    /// <summary>JSON list of { area, reason, fix } for every skipped item.</summary>
    public string SkipsJson { get; set; } = "[]";
}

/// <summary>How often a source's catalog details are synced (none | daily | weekly) and when it last ran.</summary>
public class SourceSyncSettingDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    [MaxLength(10)] public string Frequency { get; set; } = "none";
    public DateTime? LastRunAt { get; set; }
    public long? UpdatedById { get; set; }
}

/// <summary>History of a person accepting the source description over the text in ValuePulse (the earlier text is kept here).</summary>
public class SourceDetailAcceptDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long DetailId { get; set; }
    [MaxLength(200)] public string TableKey { get; set; } = "";
    [MaxLength(200)] public string ColumnKey { get; set; } = "";
    public string PreviousText { get; set; } = "";
    public string AcceptedText { get; set; } = "";
    public long ById { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}
