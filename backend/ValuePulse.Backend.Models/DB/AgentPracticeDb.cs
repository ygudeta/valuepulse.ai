using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A sample request an agent's owner saved, with the simple checks its answer is held to.</summary>
public class AgentPracticeCaseDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long AgentId { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(2000)] public string Request { get; set; } = "";
    /// <summary>JSON list of { kind, text }: mentions, uses_tool, avoids_tool, asks_approval, no_approval.</summary>
    public string ChecksJson { get; set; } = "[]";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One press of "Run practice": one result per saved case. Only the last 20 runs of an agent are kept.</summary>
public class AgentPracticeRunDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long AgentId { get; set; }
    public long StartedBy { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// What one case came to in one run. The case's name and checks are copied, so an edited or deleted case does not change
/// the record. State: running, passed, failed or not_run (never passed when the agent gave no answer).
/// </summary>
public class AgentPracticeResultDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long AgentId { get; set; }
    public long RunId { get; set; }
    public long CaseId { get; set; }
    [MaxLength(120)] public string CaseName { get; set; } = "";
    public string ChecksJson { get; set; } = "[]";
    /// <summary>The practice event the agent answered (source "practice"); null when nothing was queued.</summary>
    public long? EventId { get; set; }
    [MaxLength(10)] public string State { get; set; } = "running";
    /// <summary>Why a case was not run, in fixed words.</summary>
    [MaxLength(120)] public string? Reason { get; set; }
    /// <summary>JSON list of { kind, text, passed, reason }, computed by the server.</summary>
    public string? CheckResultsJson { get; set; }
    public string? Reply { get; set; }
    /// <summary>JSON list of the tools or routes the server refused in practice mode.</summary>
    public string? RefusedJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
}
