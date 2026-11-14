using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.ControllerModels;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;

namespace GroundTests;

/// <summary>
/// Moving to a fresh (local) graph: deletes company 2's products (their table ids belong to the old graph) and queues a
/// full metadata extraction for RESET_CONNS, as creating the connection does. RESET_OUT.
/// </summary>
public class ResetToLocalLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("RESET_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var conns = Environment.GetEnvironmentVariable("RESET_CONNS")!.Split(',').Select(long.Parse).ToList();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var jobs = sp.GetRequiredService<IBackgroundJobClient>();
        var log = new List<string>();
        var products = await db.Products.Where(p => p.CompanyId == 2).ToListAsync();
        db.Products.RemoveRange(products);
        await db.SaveChangesAsync();
        log.Add($"deleted {products.Count} products");
        foreach (var c in await db.Connections.Where(c => conns.Contains(c.Id)).ToListAsync())
        {
            var exec = new JobExecution
            {
                JobName = $"Metadata extraction (local graph) for {c.Name}",
                ConnectionId = c.Id, CompanyId = c.CompanyId, JobType = JobType.MetadataExtraction, Status = JobStatus.Queued,
                HangfireJobId = "pending", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.JobExecutions.Add(exec);
            await db.SaveChangesAsync();
            var request = new MetadataExtractionRequest { ConnectionId = c.Id, Platform = c.PlatformName };
            exec.HangfireJobId = jobs.Enqueue<ValuePulse.Backend.API.Service.JobExecutionService>(s => s.RunMetadataExtractionJob(exec.Id, request, CancellationToken.None));
            await db.SaveChangesAsync();
            log.Add($"queued extraction for {c.Id} {c.Name} (job {exec.Id})");
        }
        File.WriteAllLines(outPath, log);
    }
}
