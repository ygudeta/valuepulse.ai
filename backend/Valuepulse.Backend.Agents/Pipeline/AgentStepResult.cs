using ValuePulse.Backend.Models.API.Threads;

namespace Valuepulse.Backend.Agents.Pipeline
{

    public class AgentStepResult
    {
        public string AgentName { get; set; }
        public object Output { get; set; }
        public AgentStepStatus Status { get; set; } = AgentStepStatus.Success;
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public string? Error { get; set; } // if failed
        public long ElapsedMilliseconds { get; set; }
    }


    public enum AgentStepStatus
    {
        Success,
        Failed,
        Skipped
    }



}
