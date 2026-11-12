using System.Collections.Concurrent;
using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Session
{
    public class UserSessionState
    {
        public OrchestrationContext ActiveContext { get; set; }
        public ConcurrentDictionary<string, OrchestrationContext> Snapshots { get; set; } = new();
    }
}
