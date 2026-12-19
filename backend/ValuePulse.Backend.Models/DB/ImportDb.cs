using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// One import of wiki pages (a zip) or work items (a CSV): first a preview (a parsed plan, nothing created), then a commit
/// that creates things and records their ids in <see cref="ImportRunItemDb"/>, so the whole import can be undone.
/// </summary>
public class ImportRunDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>wiki | work</summary>
    [Required, MaxLength(8)] public string Kind { get; set; } = "wiki";
    /// <summary>The space (wiki) or project (work) the import goes into.</summary>
    public long TargetId { get; set; }
    /// <summary>preview | queued | running | done | failed | undone</summary>
    [Required, MaxLength(12)] public string State { get; set; } = "preview";
    [MaxLength(200)] public string? SourceName { get; set; }
    public int Total { get; set; }
    public int Done { get; set; }
    public int Skipped { get; set; }
    /// <summary>What was cleaned, skipped or kept as text, as json (shown before and after the import).</summary>
    public string ReportJson { get; set; } = "{}";
    /// <summary>The parsed plan while the run is a preview or running; emptied when it is finished.</summary>
    public string? PlanJson { get; set; }
    public long StartedBy { get; set; }
    /// <summary>person | agent | integration</summary>
    [MaxLength(12)] public string StartedByKind { get; set; } = "person";
    public long? CommittedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>A preview that is not committed by then is dropped.</summary>
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddHours(1);
    public DateTime? FinishedAt { get; set; }
    public DateTime? UndoneAt { get; set; }
    public long? UndoneBy { get; set; }
}

/// <summary>One thing an import created (a wiki page id or a work item id).</summary>
public class ImportRunItemDb
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    /// <summary>wikipage | workitem</summary>
    [Required, MaxLength(12)] public string Kind { get; set; } = "";
    public long CreatedId { get; set; }
}
