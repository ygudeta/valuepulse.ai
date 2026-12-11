namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static partial class VizDataHelper
    {
        // Helper Class and Method for Tree structures
        public class Node
        {
            public string Name { get; set; }
            public double Value { get; set; }
            public Dictionary<string, Node> Children { get; set; }
        }

    }
}