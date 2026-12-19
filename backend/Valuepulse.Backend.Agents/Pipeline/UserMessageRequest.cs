 
namespace Valuepulse.Backend.Agents.Pipeline
{
     
    public class UserMessageRequest
    {
        public string Message { get; set; }
        public string UserPrompt { get; set; }
        public long ProductId { get; set; }
        public string RepositoryId { get; set; }
        public long TenantId { get; set; }
        public long? UserId { get; set; }
        public string SessionId { get; set; }
        public string RequestType { get; set; } = "Chat";
        /// <summary>"research" runs PulseIQ deep research (a planned, multi-step analysis) instead of one query.</summary>
        public string? Mode { get; set; }
        public string? ParentContextId { get; set; }
        /// <summary>The chat's "Certified sources only" toggle (only honoured when the company lets people choose).</summary>
        public bool? CertifiedOnly { get; set; }
        /// <summary>A verified answer the person chose from "Did you mean this verified question?": run that entry.</summary>
        public string? VerifiedId { get; set; }

        public List<SourceRequest> Sources { get; set; }
    }
}
