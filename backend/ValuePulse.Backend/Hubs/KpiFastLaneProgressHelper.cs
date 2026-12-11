using System;
using System.Threading;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>
    /// Pre-SQL progress for KPI fast lane and direct KPI hub methods so the UI matches
    /// orchestrator + SqlAgent analysis steps without emitting <c>Executing query...</c> here
    /// (that string is reported once inside <see cref="Valuepulse.Backend.Agents.Agents.Sql.SqlAgent"/>).
    /// Inter-step delays let SignalR and the client render each step instead of batching all three.
    /// </summary>
    internal static class KpiFastLaneProgressHelper
    {
        private static readonly TimeSpan DefaultInterStepDelay = TimeSpan.FromMilliseconds(200);

        public static async Task ReportPreSqlOrchestrationParityAsync(
            OrchestrationContext context,
            TimeSpan? interStepDelay = null,
            CancellationToken cancellationToken = default)
        {
            var delay = interStepDelay ?? DefaultInterStepDelay;

            await context.ReportProgressAsync("Identifying relevant data...", "working", null);
            await Task.Delay(delay, cancellationToken);

            await context.ReportProgressAsync("Selecting relevant tables for your question...", "working", null);
            await Task.Delay(delay, cancellationToken);

            await context.ReportProgressAsync("Generating SQL query...", "working", null);
        }
    }
}
