using ValuePulse.Backend.Models.API.Threads;

namespace Valuepulse.Backend.Agents.Pipeline
{ 

    public class OrchestrationResult
    {
        public object Output { get; set; }
        public List<AgentStepResult> Steps { get; set; } = new List<AgentStepResult>();
        public bool ShouldTerminate { get; set; } = false;   
        public bool Success { get; set; } = true;
        public bool RequiresReRoute { get; set; } = false;
        public string ReRouteToIntent { get; set; }
    }


}
