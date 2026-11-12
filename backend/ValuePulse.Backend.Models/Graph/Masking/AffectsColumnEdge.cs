using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Masking
{
    /// <summary>
    /// Connects a masking rule to the column that its condition depends on.
    /// This provides clear lineage for how a rule filters data.
    /// (MaskingRuleVertex) -[AFFECTS_COLUMN]-> (ColumnVertex)
    /// </summary>
    public class AffectsColumnEdge : ArangoEdge
    {
        // The ConditionExpression itself is stored on the MaskingRuleVertex.
        // This edge simply clarifies which column is being used in that expression.
    }
}
