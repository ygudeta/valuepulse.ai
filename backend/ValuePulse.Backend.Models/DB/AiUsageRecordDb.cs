using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

public class AiUsageRecordDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? UserId { get; set; }
    public string? SessionId { get; set; }
    public string? ThreadId { get; set; }
    public long? JobExecutionId { get; set; }
    public string? ComponentId { get; set; }
    public string? ComponentName { get; set; }
    public string? TierKey { get; set; }
    public string ProviderId { get; set; } = "";
    public string ModelId { get; set; } = "";
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public int ReasoningTokens { get; set; }
    public int CacheReadTokens { get; set; }
    public int CacheWriteTokens { get; set; }
    public int TotalTokens { get; set; }
    public decimal InputCost { get; set; }
    public decimal OutputCost { get; set; }
    public decimal ReasoningCost { get; set; }
    public decimal CacheCost { get; set; }
    public decimal EstimatedTotalCost { get; set; }
    public long LatencyMs { get; set; }
    public bool Succeeded { get; set; }
    public string? ErrorCode { get; set; }
    public bool IsEstimated { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [ForeignKey("CompanyId")]
    public CompanyDB? Company { get; set; }

    [ForeignKey("UserId")]
    public UserDB? User { get; set; }

    [ForeignKey("JobExecutionId")]
    public JobExecution? JobExecution { get; set; }
}
