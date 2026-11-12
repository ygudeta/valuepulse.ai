using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Masking
{
    /// <summary>
    /// Represents a user role or group to which rules can be assigned.
    /// </summary>
    public class RoleVertex : ArangoVertex
    {
        public string Name { get; set; } // e.g., "Sales Manager", "BI Analyst"
        public string Description { get; set; }
    }
}
