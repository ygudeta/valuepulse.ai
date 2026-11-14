using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GroundTests;

/// <summary>Usage records grouped by component (incl. none), last 30 days. Runs when AU_OUT is set.</summary>
public class AiUsageProbe
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("AU_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var since = DateTime.UtcNow.AddDays(-30);
        var rows = await db.AiUsageRecords.AsNoTracking().Where(r => r.CreatedAt >= since)
            .GroupBy(r => new { r.ComponentId, r.ModelId })
            .Select(g => new { g.Key.ComponentId, g.Key.ModelId, Calls = g.Count(), Tokens = g.Sum(r => (long)r.InputTokens + r.OutputTokens) })
            .ToListAsync();
        File.WriteAllLines(outPath, rows.OrderByDescending(r => r.Tokens).Select(r => $"{r.ComponentId ?? "(none)",-34} {r.ModelId,-22} {r.Calls,5} calls {r.Tokens,10} tok"));
    }
}
