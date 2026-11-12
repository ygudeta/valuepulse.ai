using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Tools
{


    public interface ITool
    {
        string Name { get; }
        string Description { get; }
        string GetParametersSchema();
        Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context);
    }
}
 
 