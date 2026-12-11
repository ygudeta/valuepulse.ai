using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.Repository.Helper
{
    /// <summary>
    /// Abstraction for scheduling table-level child jobs.
    /// Implementation will use Hangfire.
    /// </summary>
    public interface ITableJobScheduler
    {
        // This method will trigger the "Chain" of jobs for a specific table
        Task EnqueueTablePipeline(long parentJobId, string tableId, string tableKey, long connectionId, string dialect = "databricks");
    }
}