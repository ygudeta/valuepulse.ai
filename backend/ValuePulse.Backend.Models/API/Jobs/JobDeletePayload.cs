namespace ValuePulse.Backend.Models.API.Jobs
{
    /// <summary>
    /// Payload for deleting one or more jobs (by their job execution ids).
    /// Follows the same pattern as ProductDeletePayload.
    /// </summary>
    public class JobDeletePayload
    {
        public List<string> Jobs { get; set; } = new();
    }
}
