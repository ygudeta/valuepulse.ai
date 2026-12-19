using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

/// <summary>What one person's PulseIQ thread chose (readings) and edited (assumption chips), kept with the thread.</summary>
public class AnswerThreadMemoryDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
    /// <summary>"t:&lt;thread id&gt;", or "s:&lt;chat session id&gt;" before the first answer is saved as a thread.</summary>
    public string ThreadKey { get; set; } = "";
    public string ChoicesJson { get; set; } = "{}";
    public string EditsJson { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [ForeignKey("CompanyId")]
    public CompanyDB? Company { get; set; }
}
