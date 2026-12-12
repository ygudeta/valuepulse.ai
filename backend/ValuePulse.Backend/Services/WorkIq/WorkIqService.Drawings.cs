using System.Text.Json;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed partial class WorkIqService
{
    /// <summary>
    /// Audit log entry for something done with a drawing. The channel (app, API, MCP) comes from the request; the
    /// name goes first in the detail so the audit screen can show it.
    /// </summary>
    public async Task AuditDrawingAsync(long companyId, long userId, Guid drawingId, string name, string action, int? version,
        CancellationToken ct, string? document = null)
    {
        var log = _services?.GetService<AccessEventLog>();
        if (log == null) return;
        var detail = new Dictionary<string, object?> { [AuditChangesFilter.NameKey] = name };
        if (version != null) detail["version"] = version;
        if (document != null) detail["document"] = document;
        await log.WriteAsync(companyId, WorkIqDrawingFile.Kind, drawingId.ToString(), userId, action, true, "workiq",
            detail: JsonSerializer.Serialize(detail), collapse: false, ct: ct);
    }

    private Task AuditIfDrawingAsync(WorkIqFileDb f, long userId, string action, CancellationToken ct) =>
        f.Kind == WorkIqDrawingFile.Kind ? AuditDrawingAsync(f.CompanyId, userId, f.Id, f.Name, action, f.Version, ct) : Task.CompletedTask;
}
