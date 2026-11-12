using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class JobsLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("JB_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var since = DateTime.UtcNow.AddHours(-4);
        var jobs = db.JobExecutions.Where(j => j.JobType == ValuePulse.Backend.Models.DB.JobType.QualityRuleGeneration).OrderByDescending(j => j.CreatedAt).Take(40)
            .Select(j => new { j.Id, j.JobName, j.Status, j.CreatedAt, j.UpdatedAt, j.TableId, j.CompanyId }).ToList();
        var lines = jobs.Select(j => $"{j.Id} {j.Status} created={j.CreatedAt:o} updated={j.UpdatedAt:o} company={j.CompanyId} {j.JobName} {j.TableId}").ToList();
        lines.Insert(0, "stuck (queued/running, any age): " + db.JobExecutions.Count(j => j.JobType == ValuePulse.Backend.Models.DB.JobType.QualityRuleGeneration && (j.Status == ValuePulse.Backend.Models.API.Enum.JobStatus.Queued || j.Status == ValuePulse.Backend.Models.API.Enum.JobStatus.Running)));
        File.WriteAllLines(outPath, lines);
        await Task.CompletedTask;
    }
}
