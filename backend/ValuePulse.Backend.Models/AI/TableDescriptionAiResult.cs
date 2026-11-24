namespace ValuePulse.Backend.Models.AI
{
    /// <summary>
    /// Structured output from table description generation (summary + display label).
    /// </summary>
    public class TableDescriptionAiResult
    {
        public string Summary { get; set; } = string.Empty;
        public string? FriendlyName { get; set; }
    }
}
