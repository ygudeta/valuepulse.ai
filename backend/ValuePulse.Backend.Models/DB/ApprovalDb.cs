using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A request for a person's yes. The action text never changes after creation.</summary>
public class ApprovalRequestDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RequesterUserId { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(2000)] public string Why { get; set; } = "";
    /// <summary>spec | merge | data_access | write_send | spend | other</summary>
    [MaxLength(16)] public string Kind { get; set; } = "other";
    /// <summary>low | medium | high</summary>
    [MaxLength(8)] public string Risk { get; set; } = "low";
    [MaxLength(4000)] public string Action { get; set; } = "";
    public string EvidenceJson { get; set; } = "[]";
    public List<long> ApproverUserIds { get; set; } = new();
    public List<long> ApproverRoleIds { get; set; } = new();
    [MaxLength(120)] public string? RequestKey { get; set; }
    /// <summary>pending | approved | rejected | expired | withdrawn</summary>
    [MaxLength(12)] public string Status { get; set; } = "pending";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public long? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(2000)] public string? Comment { get; set; }
    public long? DelegateUserId { get; set; }
    public DateTime? UsedAt { get; set; }
    /// <summary>Raised on every change a waiting agent should see; also the concurrency token.</summary>
    [ConcurrencyCheck] public int Version { get; set; }
}

/// <summary>One line of a request's history.</summary>
public class ApprovalEventDb
{
    public long Id { get; set; }
    public long RequestId { get; set; }
    public long CompanyId { get; set; }
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
    public long? UserId { get; set; }
    [MaxLength(24)] public string Type { get; set; } = "";
    [MaxLength(2000)] public string? Text { get; set; }
}
