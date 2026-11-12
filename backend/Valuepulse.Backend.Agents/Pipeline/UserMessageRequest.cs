 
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
        public string? ParentContextId { get; set; }

        public List<SourceRequest> Sources { get; set; }
    }
}
