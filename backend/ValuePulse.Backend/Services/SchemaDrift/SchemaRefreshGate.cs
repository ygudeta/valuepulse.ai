using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.SchemaDrift;

/// <summary>
/// One metadata refresh per connection at a time. "Is one queued or running?" and "queue mine" happen under a lock keyed by
/// the connection: an in-process lock, plus a Postgres advisory transaction lock so that two app instances can't both pass
/// the check either. Two clicks at once therefore start one job.
/// </summary>
public static class SchemaRefreshGate
{
    private static readonly ConcurrentDictionary<long, SemaphoreSlim> Local = new();

    public static string LockName(long connectionId) => "schema-drift-refresh:" + connectionId;

    /// <summary>Takes the advisory lock for this connection until the current transaction ends (Postgres only).</summary>
    public static Task LockAsync(AppDbContext db, long connectionId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({LockName(connectionId)}, 0))", ct);

    /// <summary>
    /// Adds a queued metadata job for the connection unless one is already queued or running. Returns the new job (saved, its
    /// Hangfire id still "pending") or null when another refresh holds the connection.
    /// </summary>
    public static async Task<JobExecution?> TryQueueAsync(AppDbContext db, ConnectionDB connection, CancellationToken ct)
    {
        var gate = Local.GetOrAdd(connection.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            // the app's retrying execution strategy only allows a transaction inside the strategy: a retry starts over
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
            foreach (var e in db.ChangeTracker.Entries<JobExecution>().Where(e => e.State == EntityState.Added).ToList()) e.State = EntityState.Detached;
            var relational = db.Database.IsRelational();
            await using var tx = relational ? await db.Database.BeginTransactionAsync(ct) : null;
            if (relational) await LockAsync(db, connection.Id, ct);
            // only another metadata refresh blocks this one (not the profiling and summary jobs a refresh starts per table)
            var active = await db.JobExecutions.AsNoTracking().AnyAsync(j => j.ConnectionId == connection.Id && j.JobType == JobType.MetadataExtraction
                && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running), ct);
            if (active) return (JobExecution?)null;
            var job = new JobExecution
            {
                ConnectionId = connection.Id, CompanyId = connection.CompanyId, JobName = $"Metadata Extraction for Connection {connection.Name}",
                Status = JobStatus.Queued, HangfireJobId = "pending", JobType = JobType.MetadataExtraction,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.JobExecutions.Add(job);
            await db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
            return (JobExecution?)job;
            });
        }
        finally { gate.Release(); }
    }
}
