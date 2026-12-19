using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Import;

/// <summary>
/// Imports of wiki spaces (a zip) and work items (a CSV): a preview that parses and cleans and creates nothing, then a
/// commit that creates through the same services a person uses (so permissions, history, search and audit behave the
/// same), and an undo that moves exactly what the import created to the trash. Runs are attributed and kept.
/// </summary>
public sealed class ImportService(AppDbContext db, WikiService wiki, WorkTrackerService work, AccessEventLog audit, IServiceScopeFactory scopes, ILogger<ImportService> log)
{
    private static readonly JsonSerializerOptions J = new(JsonSerializerDefaults.Web);
    /// <summary>Imports that are running, by run id (so tests and shutdown can wait for them).</summary>
    public static readonly ConcurrentDictionary<Guid, Task> Jobs = new();
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(10);

    // ------------------------------------------------------------------ shared

    private async Task<(string Name, bool Service)> PersonAsync(long companyId, long userId, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId && x.CompanyId == companyId).Select(x => new { x.Name, x.Kind }).FirstOrDefaultAsync(ct);
        return u == null ? ("", true) : (u.Name, u.Kind == "service");
    }

    private async Task<ImportRunDb> RunAsync(long companyId, Guid id, string kind, CancellationToken ct)
    {
        var run = await db.ImportRuns.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == companyId && r.Kind == kind, ct) ?? throw new ImportNotFoundException();
        await db.Entry(run).ReloadAsync(ct);   // the background job changes the run: always read what is stored now
        if (run.State is "queued" or "running" && DateTime.UtcNow - run.UpdatedAt > Stale && !Jobs.ContainsKey(run.Id))
        {
            run.State = "failed"; run.FinishedAt = DateTime.UtcNow; run.PlanJson = null;
            await db.SaveChangesAsync(ct);
        }
        return run;
    }

    /// <summary>
    /// Takes the one start of a preview: only one caller moves it from "preview" to "queued". On a relational database that is
    /// a conditional update (safe across servers); in this process a claim in Jobs stops a second request at once.
    /// </summary>
    private async Task ClaimAsync(ImportRunDb run, long userId, Func<Exception> already, CancellationToken ct)
    {
        if (!Jobs.TryAdd(run.Id, Task.CompletedTask)) throw already();
        try
        {
            if (db.Database.IsRelational())
            {
                var id = run.Id; var now = DateTime.UtcNow; long? by = userId;
                var n = await db.ImportRuns.Where(r => r.Id == id && r.State == "preview")
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.State, "queued").SetProperty(r => r.CommittedBy, by).SetProperty(r => r.UpdatedAt, now), ct);
                if (n == 0) throw already();
                await db.Entry(run).ReloadAsync(ct);
            }
            else
            {
                run.State = "queued"; run.CommittedBy = userId; run.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        }
        catch { Jobs.TryRemove(run.Id, out _); throw; }
    }

    private async Task DropExpiredAsync(long companyId, CancellationToken ct)
    {
        var old = await db.ImportRuns.Where(r => r.CompanyId == companyId && r.State == "preview" && r.ExpiresAt < DateTime.UtcNow).ToListAsync(ct);
        if (old.Count > 0) { db.ImportRuns.RemoveRange(old); await db.SaveChangesAsync(ct); }
    }

    private Task AuditAsync(long companyId, Guid run, long userId, string action, string detail, CancellationToken ct) =>
        audit.WriteAsync(companyId, "import", run.ToString(), userId, action, true, "import", detail: detail, collapse: false, ct: ct);

    private async Task<object> DtoAsync(ImportRunDb r, CancellationToken ct)
    {
        var names = await db.Users.AsNoTracking().Where(u => u.Id == r.StartedBy).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "";
        using var report = JsonDocument.Parse(string.IsNullOrEmpty(r.ReportJson) ? "{}" : r.ReportJson);
        return new
        {
            id = r.Id, kind = r.Kind, targetId = r.TargetId, state = r.State, sourceName = r.SourceName, total = r.Total, done = r.Done, skipped = r.Skipped,
            startedBy = names, startedByKind = r.StartedByKind, startedById = r.StartedBy, createdAt = r.CreatedAt, finishedAt = r.FinishedAt, undoneAt = r.UndoneAt,
            canUndo = r.State is "done" or "failed", report = report.RootElement.Clone(),
        };
    }

    private async Task<List<long>> CreatedAsync(Guid run, string kind, CancellationToken ct) =>
        await db.ImportRunItems.AsNoTracking().Where(i => i.RunId == run && i.Kind == kind).Select(i => i.CreatedId).ToListAsync(ct);

    private static string SafeName(string? name) { var n = System.IO.Path.GetFileName(name ?? "") ?? ""; return n.Length > 200 ? n[..200] : n; }

    // ------------------------------------------------------------------ wiki

    public async Task<object> WikiPreviewAsync(long companyId, long userId, bool admin, long spaceId, Stream file, string? name, CancellationToken ct)
    {
        await wiki.RequireImportAsync(companyId, userId, admin, spaceId, ct);
        await DropExpiredAsync(companyId, ct);
        var limits = ZipLimits.Default;
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = await file.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + n > limits.MaxUploadBytes) throw new ImportRefusedException($"That file is larger than {limits.MaxUploadBytes >> 20} MB. {limits.Describe()}");
            buffer.Write(chunk, 0, n);
        }
        buffer.Position = 0;
        var zip = ImportZip.Read(buffer, limits);
        var (plan, report) = WikiImportPlanner.Build(zip, limits);
        var me = await PersonAsync(companyId, userId, ct);
        var run = new ImportRunDb
        {
            Id = Guid.NewGuid(), CompanyId = companyId, Kind = "wiki", TargetId = spaceId, State = "preview", SourceName = SafeName(name), Total = plan.Pages.Count,
            Skipped = report.Skipped.Count, ReportJson = JsonSerializer.Serialize(report, J), PlanJson = JsonSerializer.Serialize(plan, J),
            StartedBy = userId, StartedByKind = me.Service ? "agent" : "person",
        };
        db.ImportRuns.Add(run);
        await db.SaveChangesAsync(ct);
        await AuditAsync(companyId, run.Id, userId, "import.wiki.preview", $"space {spaceId}, {plan.Pages.Count} pages, {report.Skipped.Count} skipped", ct);
        return new { run = await DtoAsync(run, ct), tree = plan.Pages.Select(p => new { index = p.Index, parentIndex = p.ParentIndex, title = p.Title, folder = p.FolderPage }).ToList() };
    }

    public async Task<object> WikiCommitAsync(long companyId, long userId, bool admin, Guid runId, CancellationToken ct)
    {
        var run = await RunAsync(companyId, runId, "wiki", ct);
        await wiki.RequireImportAsync(companyId, userId, admin, run.TargetId, ct);
        var me = await PersonAsync(companyId, userId, ct);
        if (me.Service) throw new WorkIqException(403, "Only a person can start an import. An agent can prepare the preview.");
        if (run.State != "preview") throw new WorkIqException(409, "This import was already started.");
        if (run.ExpiresAt < DateTime.UtcNow || string.IsNullOrEmpty(run.PlanJson)) throw new WorkIqException(409, "This preview has expired. Upload the file again.");
        await ClaimAsync(run, userId, () => new WorkIqException(409, "This import was already started."), ct);
        await AuditAsync(companyId, run.Id, userId, "import.wiki.start", $"space {run.TargetId}, {run.Total} pages", ct);
        var id = run.Id;
        Jobs[id] = Task.Run(() => ExecuteWikiAsync(id, companyId, userId, admin));
        return await DtoAsync(run, ct);
    }

    private async Task ExecuteWikiAsync(Guid runId, long companyId, long userId, bool admin)
    {
        try
        {
            using var scope = scopes.CreateScope();
            using var bookScope = scopes.CreateScope();
            var sp = scope.ServiceProvider;
            var book = bookScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var run = await book.ImportRuns.FirstAsync(r => r.Id == runId);
            try
            {
                var plan = JsonSerializer.Deserialize<WikiPlan>(run.PlanJson ?? "{}", J) ?? new();
                run.State = "running"; run.UpdatedAt = DateTime.UtcNow;
                await book.SaveChangesAsync();
                await sp.GetRequiredService<WikiService>().ImportPagesAsync(companyId, userId, admin, run.TargetId, plan, async id =>
                {
                    book.ImportRunItems.Add(new ImportRunItemDb { RunId = runId, Kind = "wikipage", CreatedId = id });
                    run.Done++; run.UpdatedAt = DateTime.UtcNow;
                    await book.SaveChangesAsync();
                }, CancellationToken.None);
                run.State = "done";
            }
            catch (Exception e)
            {
                log.LogWarning(e, "wiki import {Run} stopped", runId);
                run.State = "failed";
                var report = JsonSerializer.Deserialize<WikiImportReport>(run.ReportJson, J) ?? new();
                report.Notes.Add(e is WorkIqException w ? $"The import stopped: {w.Message}" : "The import stopped because of a server error. What was created so far can be undone.");
                run.ReportJson = JsonSerializer.Serialize(report, J);
            }
            run.PlanJson = null; run.FinishedAt = DateTime.UtcNow; run.UpdatedAt = DateTime.UtcNow;
            await book.SaveChangesAsync();
            await sp.GetRequiredService<AccessEventLog>().WriteAsync(companyId, "import", runId.ToString(), userId, "import.wiki.finish", run.State == "done", "import", detail: $"{run.Done} of {run.Total} pages", collapse: false);
        }
        finally { Jobs.TryRemove(runId, out _); }
    }

    public async Task<object> WikiRunAsync(long companyId, long userId, bool admin, Guid runId, CancellationToken ct)
    {
        var run = await RunAsync(companyId, runId, "wiki", ct);
        await wiki.RequireImportAsync(companyId, userId, admin, run.TargetId, ct);
        return await DtoAsync(run, ct);
    }

    public async Task<object> WikiListAsync(long companyId, long userId, bool admin, long spaceId, CancellationToken ct)
    {
        await wiki.RequireImportAsync(companyId, userId, admin, spaceId, ct);
        var runs = await db.ImportRuns.Where(r => r.CompanyId == companyId && r.Kind == "wiki" && r.TargetId == spaceId && r.State != "preview").OrderByDescending(r => r.CreatedAt).Take(20).ToListAsync(ct);
        var list = new List<object>();
        foreach (var r in runs) list.Add(await DtoAsync(r, ct));
        return list;
    }

    public async Task<object> WikiUndoAsync(long companyId, long userId, bool admin, Guid runId, CancellationToken ct)
    {
        var run = await RunAsync(companyId, runId, "wiki", ct);
        if (run.State is not ("done" or "failed")) throw new WorkIqException(409, run.State == "undone" ? "This import was already undone." : "This import is not finished.");
        var ids = (await CreatedAsync(run.Id, "wikipage", ct)).ToHashSet();
        var trashed = await wiki.TrashImportedAsync(companyId, userId, admin, run.TargetId, ids, run.StartedBy == userId || run.CommittedBy == userId, ct);
        run.State = "undone"; run.UndoneAt = DateTime.UtcNow; run.UndoneBy = userId; run.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await AuditAsync(companyId, run.Id, userId, "import.wiki.undo", $"{trashed} pages moved to the trash", ct);
        return await DtoAsync(run, ct);
    }

    // ------------------------------------------------------------------ work items

    public async Task<object> WorkUploadAsync(WorkActor a, long projectId, byte[] bytes, string? name, CancellationToken ct)
    {
        await work.RequireImportAsync(a, projectId, ct);
        await DropExpiredAsync(a.CompanyId, ct);
        if (bytes.Length > ImportCsv.MaxBytes) throw new ImportRefusedException($"That file is larger than {ImportCsv.MaxBytes >> 20} MB. A CSV can hold up to {ImportCsv.MaxRows} rows.");
        var text = ImportCsv.Text(bytes);
        var delimiter = ImportCsv.Detect(text);
        var rows = ImportCsv.Parse(text, delimiter);
        if (rows.Count < 2) throw new ImportRefusedException("The file needs a header row and at least one row of items.");
        var headers = rows[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Column {i + 1}" : h.Trim()).ToList();
        for (var i = 0; i < headers.Count; i++) if (headers.IndexOf(headers[i]) != i) headers[i] = $"{headers[i]} ({i + 1})";
        var plan = new WorkPlan { Csv = text, Delimiter = delimiter, Headers = headers };
        var run = new ImportRunDb
        {
            Id = Guid.NewGuid(), CompanyId = a.CompanyId, Kind = "work", TargetId = projectId, State = "preview", SourceName = SafeName(name), Total = rows.Count - 1,
            PlanJson = JsonSerializer.Serialize(plan, J), StartedBy = a.UserId, StartedByKind = a.Kind,
        };
        db.ImportRuns.Add(run);
        await db.SaveChangesAsync(ct);
        await AuditAsync(a.CompanyId, run.Id, a.UserId, "import.work.upload", $"project {projectId}, {rows.Count - 1} rows", ct);
        return new { runId = run.Id, headers, rowCount = rows.Count - 1, sample = rows.Skip(1).Take(5).Select(r => r.Take(headers.Count).ToList()).ToList(), suggested = WorkImportPlanner.Suggest(headers) };
    }

    public async Task<object> WorkPreviewAsync(WorkActor a, Guid runId, WorkMapping? input, CancellationToken ct)
    {
        var run = await RunAsync(a.CompanyId, runId, "work", ct);
        await work.RequireImportAsync(a, run.TargetId, ct);
        if (run.State != "preview" || string.IsNullOrEmpty(run.PlanJson)) throw new WorkTrackerException(409, "This import was already started.");
        var plan = JsonSerializer.Deserialize<WorkPlan>(run.PlanJson, J)!;
        string? Known(string? c) => c != null && plan.Headers.Contains(c) ? c : null;
        var map = new WorkMapping
        {
            Title = Known(input?.Title), Description = Known(input?.Description), Type = Known(input?.Type), Status = Known(input?.Status),
            Priority = Known(input?.Priority), Assignee = Known(input?.Assignee), Due = Known(input?.Due), Labels = Known(input?.Labels),
        };
        if (map.Title == null) throw new WorkTrackerException(400, "Choose the column that holds the title.");
        var people = new Dictionary<string, long>();
        foreach (var u in await db.Users.AsNoTracking().Where(u => u.CompanyId == a.CompanyId && u.Status == "active" && u.Kind != "service" && u.Kind != "support").Select(u => new { u.Id, u.Email }).ToListAsync(ct))
            if (!string.IsNullOrWhiteSpace(u.Email)) people.TryAdd(u.Email.Trim().ToLowerInvariant(), u.Id);
        var report = WorkImportPlanner.Build(plan, map, people);
        plan.Mapping = map;
        run.PlanJson = JsonSerializer.Serialize(plan, J);
        run.ReportJson = JsonSerializer.Serialize(report, J);
        run.Total = report.Create; run.Skipped = report.Skipped; run.UpdatedAt = DateTime.UtcNow; run.ExpiresAt = DateTime.UtcNow.AddHours(1);
        await db.SaveChangesAsync(ct);
        await AuditAsync(a.CompanyId, run.Id, a.UserId, "import.work.preview", $"project {run.TargetId}, {report.Create} to create, {report.Skipped} skipped", ct);
        return new
        {
            runId = run.Id, total = report.Total, create = report.Create, skipped = report.Skipped, withNotes = report.WithNotes, keptAsText = report.KeptAsText,
            rows = report.Rows.Where(r => r.Notes.Count > 0 || r.Skip).Take(300).Select(r => new { row = r.Row, title = r.Title, skip = r.Skip, notes = r.Notes }).ToList(),
            sample = report.Rows.Where(r => r.Notes.Count == 0 && !r.Skip).Take(5).Select(r => new { row = r.Row, title = r.Title, type = r.Type, status = r.Status, priority = r.Priority, due = r.Due, labels = r.Labels, assigned = r.AssigneeId != null }).ToList(),
        };
    }

    public async Task<object> WorkCommitAsync(WorkActor a, Guid runId, CancellationToken ct)
    {
        var run = await RunAsync(a.CompanyId, runId, "work", ct);
        await work.RequireImportAsync(a, run.TargetId, ct);
        if (a.IsService) throw new WorkTrackerException(403, "Only a person can start an import. An agent can prepare the preview.");
        var plan = string.IsNullOrEmpty(run.PlanJson) ? null : JsonSerializer.Deserialize<WorkPlan>(run.PlanJson, J);
        if (run.State != "preview") throw new WorkTrackerException(409, "This import was already started.");
        if (plan?.Mapping == null) throw new WorkTrackerException(409, "Map the columns and preview before importing.");
        if (run.ExpiresAt < DateTime.UtcNow) throw new WorkTrackerException(409, "This preview has expired. Upload the file again.");
        await ClaimAsync(run, a.UserId, () => new WorkTrackerException(409, "This import was already started."), ct);
        await AuditAsync(a.CompanyId, run.Id, a.UserId, "import.work.start", $"project {run.TargetId}, {run.Total} items", ct);
        var id = run.Id;
        var principal = a.Principal;
        Jobs[id] = Task.Run(() => ExecuteWorkAsync(id, a.CompanyId, a.UserId, principal));
        return await DtoAsync(run, ct);
    }

    private async Task ExecuteWorkAsync(Guid runId, long companyId, long userId, ClaimsPrincipal principal)
    {
        try
        {
            using var scope = scopes.CreateScope();
            using var bookScope = scopes.CreateScope();
            var tracker = scope.ServiceProvider.GetRequiredService<WorkTrackerService>();
            var book = bookScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var run = await book.ImportRuns.FirstAsync(r => r.Id == runId);
            var report = JsonSerializer.Deserialize<WorkImportReport>(run.ReportJson, J) ?? new();
            try
            {
                run.State = "running"; run.UpdatedAt = DateTime.UtcNow;
                await book.SaveChangesAsync();
                var actor = await tracker.ActorAsync(principal, companyId, userId, false);
                foreach (var row in report.Rows.Where(r => !r.Skip))
                {
                    try
                    {
                        var (id, key) = await tracker.CreateImportedAsync(actor, new ItemInput(ProjectId: run.TargetId, Title: row.Title, Description: row.Description, Type: row.Type,
                            Status: row.Status, Priority: row.Priority, AssigneeId: row.AssigneeId, Labels: row.Labels, DueDate: row.Due));
                        book.ImportRunItems.Add(new ImportRunItemDb { RunId = runId, Kind = "workitem", CreatedId = id });
                        row.Result = $"created {key}";
                        run.Done++;
                    }
                    catch (WorkTrackerException e) { row.Result = $"skipped: {e.Message}"; row.Skip = true; run.Skipped++; }
                    catch (Exception e) when (WorkTrackerException.From(e) is { } known) { row.Result = $"skipped: {known.Message}"; row.Skip = true; run.Skipped++; }
                    run.UpdatedAt = DateTime.UtcNow;
                    await book.SaveChangesAsync();
                }
                run.State = "done";
            }
            catch (Exception e)
            {
                log.LogWarning(e, "work import {Run} stopped", runId);
                run.State = "failed";
            }
            foreach (var row in report.Rows.Where(r => r.Result == null && !r.Skip)) row.Result = "not created: the import stopped";
            run.ReportJson = JsonSerializer.Serialize(report, J);
            run.PlanJson = null; run.FinishedAt = DateTime.UtcNow; run.UpdatedAt = DateTime.UtcNow;
            await book.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<AccessEventLog>().WriteAsync(companyId, "import", runId.ToString(), userId, "import.work.finish", run.State == "done", "import", detail: $"{run.Done} of {run.Total} items", collapse: false);
        }
        finally { Jobs.TryRemove(runId, out _); }
    }

    public async Task<object> WorkRunAsync(WorkActor a, Guid runId, CancellationToken ct)
    {
        var run = await RunAsync(a.CompanyId, runId, "work", ct);
        await work.RequireImportAsync(a, run.TargetId, ct);
        return await DtoAsync(run, ct);
    }

    public async Task<object> WorkListAsync(WorkActor a, long projectId, CancellationToken ct)
    {
        await work.RequireImportAsync(a, projectId, ct);
        var runs = await db.ImportRuns.Where(r => r.CompanyId == a.CompanyId && r.Kind == "work" && r.TargetId == projectId && r.State != "preview").OrderByDescending(r => r.CreatedAt).Take(20).ToListAsync(ct);
        var list = new List<object>();
        foreach (var r in runs) list.Add(await DtoAsync(r, ct));
        return list;
    }

    public async Task<string> WorkReportCsvAsync(WorkActor a, Guid runId, CancellationToken ct)
    {
        var run = await RunAsync(a.CompanyId, runId, "work", ct);
        await work.RequireImportAsync(a, run.TargetId, ct);
        var report = JsonSerializer.Deserialize<WorkImportReport>(run.ReportJson, J) ?? new();
        return WorkImportPlanner.ReportCsv(report.Rows);
    }

    public async Task<object> WorkUndoAsync(WorkActor a, Guid runId, CancellationToken ct)
    {
        var run = await RunAsync(a.CompanyId, runId, "work", ct);
        if (run.State is not ("done" or "failed")) throw new WorkTrackerException(409, run.State == "undone" ? "This import was already undone." : "This import is not finished.");
        var ids = (await CreatedAsync(run.Id, "workitem", ct)).ToHashSet();
        var trashed = await work.TrashImportedAsync(a, run.TargetId, ids, run.StartedBy == a.UserId || run.CommittedBy == a.UserId, ct);
        run.State = "undone"; run.UndoneAt = DateTime.UtcNow; run.UndoneBy = a.UserId; run.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await AuditAsync(a.CompanyId, run.Id, a.UserId, "import.work.undo", $"{trashed} items moved to the trash", ct);
        return await DtoAsync(run, ct);
    }
}

/// <summary>The run does not exist for this company (another company's run id answers the same).</summary>
public sealed class ImportNotFoundException() : Exception("Import not found.");
