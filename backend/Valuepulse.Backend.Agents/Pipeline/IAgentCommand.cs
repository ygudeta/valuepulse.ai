 

namespace Valuepulse.Backend.Agents.Pipeline
{
    public interface IAgentCommand
    {
        Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context);
    }

    

}
