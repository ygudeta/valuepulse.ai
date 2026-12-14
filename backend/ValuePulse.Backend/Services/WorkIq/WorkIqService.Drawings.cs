using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkIq;

public partial class WorkIqService
{
    /// <summary>
    /// Audit log entry for something done with a drawing. The channel (app, API, MCP) comes from the request; the
    /// name goes first in the detail so the audit screen can show it.
    /// </summary>
    public async Task AuditDrawingAsync(long companyId, long userId, Guid drawingId, string name, string action, int? version,
        CancellationToken ct, string? document = null, string? sharedWith = null, string? role = null)
    {
        var log = _services?.GetService<AccessEventLog>();
        if (log == null) return;
        var detail = new Dictionary<string, object?> { [AuditChangesFilter.NameKey] = name };
        if (version != null) detail["version"] = version;
        if (document != null) detail["document"] = document;
        if (sharedWith != null)
        {
            detail["sharedWith"] = sharedWith;
            detail["role"] = string.IsNullOrWhiteSpace(role) ? "removed" : role;
        }
        await log.WriteAsync(companyId, WorkIqDrawingFile.Kind, drawingId.ToString(), userId, action, true, "workiq",
            detail: JsonSerializer.Serialize(detail), collapse: false, ct: ct);
    }

    private Task AuditIfDrawingAsync(WorkIqFileDb f, long userId, string action, CancellationToken ct) =>
        f.Kind == WorkIqDrawingFile.Kind ? AuditDrawingAsync(f.CompanyId, userId, f.Id, f.Name, action, f.Version, ct) : Task.CompletedTask;

    private static readonly SemaphoreSlim[] DrawingWriters = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>
    /// Runs <paramref name="save"/>, which writes the file's next version. A drawing has one writer at a time, on this
    /// server and (through a lock on its database row) across servers: the storage key comes from the version number, so
    /// a writer working from an old number would overwrite the other one's content before the database could refuse it.
    /// </summary>
    /// <param name="from">The version the content was made from: refused with 409 if the file moved on since.</param>
    private async Task SaveVersionAsync(WorkIqFileDb f, Stream content, int? from, Func<Stream, Task> save, CancellationToken ct)
    {
        if (f.Kind != WorkIqDrawingFile.Kind) { await save(content); return; }
        // the body is read once, before the lock: a slow upload holds nobody up, and a retry can read it again
        var body = new MemoryStream();
        await CopyLimitedAsync(content, body, ct);
        var gate = DrawingWriters[(f.Id.GetHashCode() & int.MaxValue) % DrawingWriters.Length];
        await gate.WaitAsync(ct);
        try
        {
            if (!_db.Database.IsRelational()) { await Next(); return; }
            await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await _db.Database.BeginTransactionAsync(ct);
                // changes nothing, but holds the row until the commit: another server's save waits here
                await _db.WorkIqFiles.Where(x => x.Id == f.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Version, x => x.Version), ct);
                await Next();
                await transaction.CommitAsync(ct);
            });
        }
        finally { gate.Release(); }

        async Task Next()
        {
            // what an attempt that was rolled back left behind
            foreach (var left in _db.ChangeTracker.Entries().Where(e => e.Entity is WorkIqFileVersionDb or WorkIqUserFileDb).ToList())
                left.State = EntityState.Detached;
            // the row read by the access check may be old by now
            await _db.Entry(f).ReloadAsync(ct);
            if (from != null && f.Version != from)
                throw new WorkIqException(409, $"The drawing changed (it is now version {f.Version}). Reload it, or save your work as a copy.");
            body.Position = 0;
            await save(body);
        }
    }
}
