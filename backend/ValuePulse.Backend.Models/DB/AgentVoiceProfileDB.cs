namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// The voice of an agent (an integration, ServicePrincipalDB): which text-to-speech engine, which voice or description,
/// accent and speed. One row per agent, edited by admins only. A reference clip for a zero-shot voice is stored by the
/// voice sidecar inside the deployment; only the fact that one exists is kept here.
/// </summary>
public class AgentVoiceProfileDB
{
    /// <summary>The agent's UserDB row (kind "service").</summary>
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    /// <summary>kokoro, chatterbox, qwen (orpheus is refused until its licence is confirmed).</summary>
    public string Engine { get; set; } = "kokoro";
    /// <summary>A catalog voice id (for example bf_emma). Empty for designed voices.</summary>
    public string? Voice { get; set; }
    /// <summary>For designed voices: the description the voice is created from.</summary>
    public string? Description { get; set; }
    /// <summary>american, british, australian, indian or other.</summary>
    public string Accent { get; set; } = "american";
    public double Speed { get; set; } = 1.0;
    /// <summary>A reference clip is stored for zero-shot voices (the admin confirmed the right to use it).</summary>
    public bool HasReference { get; set; }
    public long UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
