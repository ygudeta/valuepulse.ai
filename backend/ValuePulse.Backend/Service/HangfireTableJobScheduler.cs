using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;

namespace ValuePulse.Backend.API.Service
{
    public class HangfireTableJobScheduler : ITableJobScheduler
    {
        private readonly IBackgroundJobClient _backgroundJobClient;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<HangfireTableJobScheduler> _logger;

        public HangfireTableJobScheduler(
            IBackgroundJobClient backgroundJobClient,
            IServiceScopeFactory scopeFactory,
            ILogger<HangfireTableJobScheduler> logger)
        {
            _backgroundJobClient = backgroundJobClient;
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public async Task EnqueueTablePipeline(long parentJobId, string tableId, string tableKey, long connectionId, string dialect = "databricks")
        {
            using (var scope = _scopeFactory.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var arangoGraphService = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();

                try
                {
                    var table = await arangoGraphService.GetTableByIdAsync(tableId);

                    var connectionRow = await context.Connections.AsNoTracking().FirstAsync(c => c.Id == connectionId);
                    long tenantId = connectionRow.CompanyId;

                    // 1. Create DB Records
                    var classJob = CreateJobRecord(context, parentJobId, connectionId, tableId, JobType.ColumnClassification, "Column Classification for table " + table.FullName, tenantId);
                    var kpiJob = CreateJobRecord(context, parentJobId, connectionId, tableId, JobType.KpiGeneration, "KPI generation for table " + table.FullName, tenantId);
                    var dqJob = CreateJobRecord(context, parentJobId, connectionId, tableId, JobType.QualityRuleGeneration, "DQ Rule Suggestion for table " + table.FullName, tenantId);  
                    var profileJob = CreateJobRecord(context, parentJobId, connectionId, tableId, JobType.ProfilingSetup, "Profiling Setup for table " + table.FullName, tenantId);
                    var summaryJob = CreateJobRecord(context, parentJobId, connectionId, tableId, JobType.TableSummaryGeneration, "Summary for table " + table.FullName, tenantId);
                    var semanticJob = CreateJobRecord(context, parentJobId, connectionId, tableId, JobType.SemanticAnalysis, "Semantic Analysis for table " + table.FullName, tenantId);
                    var vectorJob = CreateJobRecord(context, parentJobId, connectionId, tableId, JobType.Vectorization, "Indexed and Vectorized data for table " + table.FullName, tenantId);

                    await context.SaveChangesAsync();

                    string connectionDialect = dialect;

                    // 2. Chain Jobs

                    // A. Classification (The root of the enrichment)
                    string classHfId = _backgroundJobClient.Enqueue<TablePipelineService>(
                        s => s.RunClassificationAsync(classJob.Id, tableId, tableKey));
                    UpdateHfId(classJob, classHfId);
                    // Persist the root Hangfire id immediately so the status filter can match it
                    // before any worker picks the job up (closes the "pending" window).
                    await context.SaveChangesAsync();

                    // B. DQ Rules (Runs after Classification)
                    string dqHfId = _backgroundJobClient.ContinueJobWith<TablePipelineService>(
                        classHfId,
                        s => s.RunQualityRuleGenerationAsync(dqJob.Id, tableId, table.FullName));
                    UpdateHfId(dqJob, dqHfId);

                    // C. KPI (Runs after Classification)
                    string kpiHfId = _backgroundJobClient.ContinueJobWith<TablePipelineService>(
                        classHfId,
                        s => s.RunKpiGenerationAsync(kpiJob.Id, tableId, tableKey, connectionDialect));
                    UpdateHfId(kpiJob, kpiHfId);

                    // D. Profiling (Parallel)
                    string profileHfId = _backgroundJobClient.Enqueue<TablePipelineService>(
                        s => s.RunProfilingSetupAsync(profileJob.Id, tableId, tableKey, connectionDialect));
                    UpdateHfId(profileJob, profileHfId);

                    // E. Table Summary (Runs after KPI)
                    string summaryHfId = _backgroundJobClient.ContinueJobWith<TablePipelineService>(
                        kpiHfId,
                        s => s.RunTableSummaryGenerationAsync(summaryJob.Id, tableId, tableKey));
                    UpdateHfId(summaryJob, summaryHfId);

                    // F. Semantic View (Runs after Summary)
                    string semanticHfId = _backgroundJobClient.ContinueJobWith<TablePipelineService>(
                        summaryHfId,
                        s => s.RunSemanticViewBuildAsync(semanticJob.Id, tableId));
                    UpdateHfId(semanticJob, semanticHfId);

                    // G. Vectorization (Last step)
                    string vectorHfId = _backgroundJobClient.ContinueJobWith<TablePipelineService>(
                        semanticHfId,
                        s => s.RunVectorizationAsync(vectorJob.Id, tableId, tableKey, tenantId));
                    UpdateHfId(vectorJob, vectorHfId);

                    await context.SaveChangesAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to enqueue table pipeline for {TableId} on connection {ConnectionId}", tableId, connectionId);
                    throw;
                }
            }
        }

        private JobExecution CreateJobRecord(AppDbContext context, long parentId, long connId, string tableId, JobType type, string JobName, long companyId)
        {
            var job = new JobExecution
            {
                JobName = JobName,
                ParentJobId = parentId,
                ConnectionId = connId,
                TableId = tableId,
                CompanyId = companyId,
                JobType = type,
                Status = JobStatus.Queued,
                HangfireJobId = "pending",
                CreatedAt = DateTime.UtcNow
            };
            context.JobExecutions.Add(job);
            return job;
        }

        private void UpdateHfId(JobExecution job, string hfId)
        {
            job.HangfireJobId = hfId;
        }
    }
}