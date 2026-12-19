namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// An agent's own AI spend limits in USD (daily and calendar month, UTC). A null limit means no limit for that period.
/// One row per agent. Spend itself is never stored: it is worked out from the AI usage records.
/// </summary>
public class AgentBudgetDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    /// <summary>The agent's account.</summary>
    public long AgentUserId { get; set; }
    public decimal? DailyUsd { get; set; }
    public decimal? MonthlyUsd { get; set; }
    /// <summary>The UTC day for which the 80% warning of the daily limit was already sent.</summary>
    public DateTime? WarnedDay { get; set; }
    /// <summary>The first UTC day of the month for which the 80% warning of the monthly limit was already sent.</summary>
    public DateTime? WarnedMonth { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public long? UpdatedBy { get; set; }
}
