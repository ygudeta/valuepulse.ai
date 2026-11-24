using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Masking
{
    /// <summary>
    /// Connects a User to a Role, establishing membership. This is the first
    /// link in determining which rules apply to a given user.
    /// (UserVertex) -[HAS_ROLE]-> (RoleVertex)
    /// </summary>
    public class HasRoleEdge : ArangoEdge
    {
        // This edge could be extended to include properties like:
        // public DateTime AssignedOn { get; set; }
        // public string AssignedBy { get; set; }

        // For now, its existence is sufficient to denote the relationship.
    }
}
