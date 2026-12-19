using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed partial class WorkTrackerService
{
    /// <summary>Importing from a CSV is for people who administer the work tracker (and can write); a refusal is recorded like any other.</summary>
    public async Task<long> RequireImportAsync(WorkActor a, long projectId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var project = await ProjectAsync(a, projectId, ct);
        if (!a.CanWrite || !a.CanAdmin) await DenyAsync(a, "import", "Only people who administer the work tracker can import work items.", null, project.Id, ct);
        if (project.Archived) throw new WorkTrackerException(400, "That project is archived.");
        return project.Id;
    }

    /// <summary>Makes one item the way a person would (same checks, history and audit) and returns its id and key.</summary>
    public async Task<(long Id, string Key)> CreateImportedAsync(WorkActor a, ItemInput input, CancellationToken ct = default)
    {
        var view = await CreateAsync(a, input, ct);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(view));
        return (long.Parse(doc.RootElement.GetProperty("id").GetString()!), doc.RootElement.GetProperty("key").GetString() ?? "");
    }

    /// <summary>Moves the items an import created to the trash (the same soft delete as deleting an item). Others are untouched.</summary>
    public async Task<int> TrashImportedAsync(WorkActor a, long projectId, HashSet<long> ids, bool starter, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        await ProjectAsync(a, projectId, ct);
        if (!a.CanWrite || (!starter && !a.CanAdmin)) await DenyAsync(a, "import.undo", "Only the person who ran the import or someone who administers the work tracker can undo it.", null, projectId, ct);
        var items = await _db.WorkItems.Where(i => i.CompanyId == a.CompanyId && i.ProjectId == projectId && ids.Contains(i.Id) && i.DeletedAt == null).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var item in items)
        {
            item.DeletedAt = now;
            Event(a, "field", item.Id, item.ProjectId, "deleted", newValue: item.Title);
        }
        await _db.SaveChangesAsync(ct);
        foreach (var item in items) await AuditAsync(a, "workitem", item.Id, "work.item.delete", true, "import undo", ct);
        return items.Count;
    }
}
