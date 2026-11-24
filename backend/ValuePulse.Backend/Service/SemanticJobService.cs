using ValuePulse.Backend.Connectors.AI;
// --- CREATE OR UPDATE FILE: SemanticJobService.cs (in API Project) ---
using Hangfire;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    [Queue("default")]
    public class SemanticJobService
    {
        private readonly ILogger<SemanticJobService> _logger;
        private readonly ArangoGraphService _arangoService;
        private readonly ISemanticViewService _semanticViewService;
        private readonly AppDbContext _context;

        public SemanticJobService(
            ILogger<SemanticJobService> logger,
            ArangoGraphService arangoService,
            ISemanticViewService semanticViewService,
            AppDbContext context)
        {
            _logger = logger;
            _arangoService = arangoService;
            _semanticViewService = semanticViewService;
            _context = context;
        }

        [AutomaticRetry(Attempts = 2)] // Allow a couple of retries for transient errors.
        public async Task BuildSemanticViewForTableAsync(long jobExecutionId, string tableId)
        {
            JobExecution jobExecution = null;
            var stopwatch = Stopwatch.StartNew();

            try
            {
                jobExecution = await _context.JobExecutions.FindAsync(jobExecutionId);
                if (jobExecution == null)
                {
                    _logger.LogError("Cannot run semantic job. JobExecution record {Id} not found.", jobExecutionId);
                    return;
                }

                // AI calls below run for the job's company (scope ends when this method returns)
                if (jobExecution.CompanyId > 0) AiCallScope.ForCompany(jobExecution.CompanyId);

                jobExecution.Status = JobStatus.Running;
                jobExecution.StartedAt = DateTime.UtcNow;
                jobExecution.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                _logger.LogInformation("Starting semantic analysis for TableId: {TableId} (JobExecutionId: {JobId})", tableId, jobExecutionId);

                // --- CORE LOGIC ---
                var tableKey = NormalizeTableId(tableId);
                var fullTableId = $"Table/{tableKey}";
                var tableWithColumns = await _arangoService.GetTableWithColumnsByIdAsync(fullTableId);
                if (tableWithColumns?.Table.HasSemantic == true)
                {
                    _logger.LogInformation("Semantic analysis for TableId {TableId} skipped: 'HasSemantic' flag is already true.", tableId);
                }
                else
                {
                    var semanticView = await _semanticViewService.BuildForTableAsync(tableKey, save: true);
                    if (semanticView != null && (semanticView.Dimensions.Count > 0 || semanticView.Measures.Count > 0))
                    {
                        var tableVertex = await _arangoService.GetTableByIdAsync(fullTableId);
                        tableVertex.HasSemantic = true;
                        await _arangoService.UpdateVertexAsync<TableVertex>("Table", tableKey, tableVertex);
                    }
                    else
                    {
                        _logger.LogWarning("Semantic analysis for TableId {TableId} generated no dimensions or measures. Table flag was not updated.", tableId);
                    }
                }
                // --- END CORE LOGIC ---

                jobExecution.Status = JobStatus.Succeeded;
                _logger.LogInformation("Successfully completed semantic analysis for TableId: {TableId}", tableId);
            }
            catch (Exception ex)
            {
                if (jobExecution != null)
                {
                    jobExecution.Status = JobStatus.Failed;
                    jobExecution.Error = ex.Message;
                }
                _logger.LogError(ex, "Semantic analysis job failed for TableId: {TableId}", tableId);
                throw;
            }
            finally
            {
                stopwatch.Stop();
                if (jobExecution != null)
                {
                    jobExecution.FinishedAt = DateTime.UtcNow;
                    jobExecution.DurationMs = stopwatch.ElapsedMilliseconds;
                    jobExecution.UpdatedAt = DateTime.UtcNow;
                    await _context.SaveChangesAsync();
                }
            }
        }

        private static string NormalizeTableId(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId))
            {
                return tableId;
            }

            return tableId.StartsWith("Table/") ? tableId.Substring("Table/".Length) : tableId;
        }
    }
}