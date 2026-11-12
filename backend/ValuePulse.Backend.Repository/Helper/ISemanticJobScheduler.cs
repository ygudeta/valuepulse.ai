using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Repository.Helper
{
    /// <summary>
    /// Defines an abstraction for scheduling a semantic view build job.
    /// This allows the repository to request a job without knowing the
    /// underlying implementation (e.g., Hangfire, RabbitMQ, etc.).
    /// </summary>
    public interface ISemanticJobScheduler
    {
        void EnqueueSemanticViewBuild(string tableId, long connectionId);
    }
}
