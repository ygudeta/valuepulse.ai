using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents the edge connecting a DQRule to the data asset it monitors.
    /// (DQRuleVertex) -[APPLIES_TO]-> (ColumnVertex)
    /// (DQRuleVertex) -[APPLIES_TO]-> (TableVertex)
    /// </summary>
    public class AppliesToEdge : ArangoEdge
    {
    }

    /// <summary>
    /// Represents the edge connecting a DQExecution to the specific data snapshot
    /// that was used for its evaluation.
    /// (DQExecutionVertex) -[BASED_ON]-> (ColumnProfileSnapshotVertex)
    /// </summary>
    public class BasedOnEdge : ArangoEdge
    {
    }

    /// <summary>
    /// Represents the edge connecting a DQViolation (an open incident) to the
    /// specific DQExecution that failed and triggered its creation.
    /// (DQViolationVertex) -[TRIGGERED_BY]-> (DQExecutionVertex)
    /// </summary>
    public class TriggeredByEdge : ArangoEdge
    {
    }

    /// <summary>
    /// Represents the edge connecting a DQExecution log to the DQRule it was an execution of.
    /// (DQExecutionVertex) -[EXECUTION_OF]-> (DQRuleVertex)
    /// </summary>
    public class ExecutionOfEdge : ArangoEdge
    {
    }


}
