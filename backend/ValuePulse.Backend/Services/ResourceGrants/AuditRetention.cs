using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Deletes audit events older than Audit:RetentionDays (default 365). Runs daily (Hangfire "audit-retention").</summary>
public static class AuditRetention
{
    public static IServiceProvider? Services { get; set; }

    public static async Task PurgeAsync()
    {
        if (Services == null) return;
        using var scope = Services.CreateScope();
        var cfg = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var days = Math.Max(30, cfg.GetValue("Audit:RetentionDays", 365));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cutoff = DateTime.UtcNow.AddDays(-days);
        var n = await db.AccessEvents.Where(e => e.AtUtc < cutoff).ExecuteDeleteAsync();
        scope.ServiceProvider.GetRequiredService<ILogger<AccessEventLog>>().LogInformation("Audit retention: removed {Count} events older than {Days} days", n, days);
    }
}
