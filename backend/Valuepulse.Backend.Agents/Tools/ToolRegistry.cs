namespace Valuepulse.Backend.Agents.Tools
{

namespace Valuepulse.Backend.Agents.Tools
    {
        public class ToolRegistry
        {
            private readonly IReadOnlyDictionary<string, ITool> _tools;

            public ToolRegistry(IEnumerable<ITool> tools)
            {
                _tools = tools.ToDictionary(t => t.Name, t => t);
            }

            public ITool GetTool(string name)
            {
                _tools.TryGetValue(name, out var tool);
                return tool;
            }

            public List<ITool> GetAllTools() => _tools.Values.ToList();
        }
    }
}
