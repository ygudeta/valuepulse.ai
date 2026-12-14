using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Sandboxes;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Sandboxes: a computer of its own for an agent's task, its hosts, templates and quotas.</summary>
[ApiController]
[Authorize]
public sealed class SandboxesController : ControllerBase
{
    private readonly SandboxService _sandboxes;
    private readonly SandboxDbContext _db;
    private readonly AppDbContext _app;
    private readonly ICurrentUserContext _current;

    private readonly IConfiguration _config;

    public SandboxesController(SandboxService sandboxes, SandboxDbContext db, AppDbContext app, ICurrentUserContext current, IConfiguration config) =>
        (_sandboxes, _db, _app, _current, _config) = (sandboxes, db, app, current, config);

    public sealed record HostPayload(string? Name, string? Provider, decimal RatePerHour);
    public sealed record TemplatePayload(Guid? Id, string? Name, Guid HostId, string? Image, decimal Cpu, int MemoryMb, int DiskMb, string? Network,
        int IdleMinutes, int TimeLimitMinutes, string? Repository, string? Branch, string? SetupCommands, List<SandboxAppProcess>? Apps, string? SavePaths,
        string? AllowedHosts = null);
    public sealed record QuotaPayload(long Subject, int? MaxAtOnce, decimal? MaxCpu, int? MaxMemoryMb, decimal? HoursPerMonth, decimal? SpendPerMonth);
    public sealed record TaskPayload(string? Key, string? Title, string? WorkItemId);
    public sealed record RequestPayload(string? Template, TaskPayload? Task);
    public sealed record CommandPayload(string? Command);
    public sealed record FilePayload(string? Path, string? ContentBase64);
    public sealed record StopPayload(string? Reason);

    private SandboxCaller Me => new(_current.UserId, _current.CompanyId,
        DirectoryGuard.Has(User, "sandboxes", "sandboxUse"),
        DirectoryGuard.Has(User, "sandboxes", "sandboxManage"));

    /// <summary>Runs one call. A refusal is put on record under what was tried, so every endpoint names it.</summary>
    private async Task<IActionResult> Run(Func<SandboxCaller, Task<IActionResult>> action, CancellationToken ct,
        string audit, object? resource = null, string? attempted = null)
    {
        // off unless an operator switches it on: until then nothing touches the database or the container engine
        if (!string.Equals(_config["Sandboxes:LocalDocker:Enabled"], "true", StringComparison.OrdinalIgnoreCase))
            return StatusCode(409, new { message = "Sandboxes are switched off in this server's settings (Sandboxes:LocalDocker:Enabled)." });
        try
        {
            await _db.EnsureSchemaAsync(ct);
            return await action(Me);
        }
        catch (SandboxException e)
        {
            await _sandboxes.RefusedAsync(Me, audit, resource?.ToString() ?? "sandboxes", attempted, e);
            return StatusCode(e.Status, new { message = e.Message, field = e.Data["field"] });
        }
    }

    [HttpGet("sandboxes/access")]
    public Task<IActionResult> Access(CancellationToken ct) => Run(async me =>
    {
        var responsible = await _app.ServicePrincipals.AsNoTracking().AnyAsync(p => p.CompanyId == me.CompanyId && p.OwnerUserId == me.UserId, ct);
        return Ok(new
        {
            canManage = me.CanManage, canSee = me.CanManage || me.CanUse || responsible,
            providers = SandboxProviderCatalog.All.Select(p => new { key = p.Key, label = p.Label, available = p.Available }),
        });
    }, ct, "sandbox.access");

    [HttpGet("sandbox-hosts")]
    public Task<IActionResult> Hosts(CancellationToken ct) =>
        Run(async me => Ok(await _sandboxes.HostsAsync(me, ct)), ct, "sandbox.host.list", "hosts");

    [HttpPost("sandbox-hosts")]
    public Task<IActionResult> AddHost([FromBody] HostPayload p, CancellationToken ct) =>
        Run(async me => Ok(await _sandboxes.AddHostAsync(me, p.Name, p.Provider, p.RatePerHour, ct)), ct, "sandbox.host.add", "hosts", p.Name);

    [HttpPost("sandbox-hosts/{id:guid}/test")]
    public Task<IActionResult> TestHost(Guid id, CancellationToken ct) =>
        Run(async me => Ok(await _sandboxes.TestHostAsync(me, id, ct)), ct, "sandbox.host.test", id);

    [HttpGet("sandbox-templates")]
    public Task<IActionResult> Templates(CancellationToken ct) =>
        Run(async me => Ok((await _sandboxes.TemplatesAsync(me, ct)).Select(TemplateView)), ct, "sandbox.template.list", "templates");

    private static object TemplateView(SandboxTemplateDb t) => new
    {
        t.Id, t.Name, t.HostId, t.Image, t.Cpu, t.MemoryMb, t.DiskMb, t.Network, t.IdleMinutes, t.TimeLimitMinutes, t.Repository, t.Branch,
        t.SetupCommands, t.AllowedHosts, apps = JsonSerializer.Deserialize<List<SandboxAppProcess>>(t.Apps), t.SavePaths,
    };

    [HttpPost("sandbox-templates")]
    public Task<IActionResult> SaveTemplate([FromBody] TemplatePayload p, CancellationToken ct) => Run(async me => Ok(TemplateView(
        await _sandboxes.SaveTemplateAsync(me, new SandboxTemplateDb
        {
            Id = p.Id ?? Guid.NewGuid(), Name = p.Name?.Trim() ?? "", HostId = p.HostId, Image = p.Image?.Trim() ?? "", Cpu = p.Cpu, MemoryMb = p.MemoryMb,
            DiskMb = p.DiskMb, Network = p.Network ?? "allowlist", IdleMinutes = p.IdleMinutes, TimeLimitMinutes = p.TimeLimitMinutes,
            Repository = p.Repository?.Trim() ?? "", Branch = p.Branch?.Trim() is { Length: > 0 } b ? b : "main", SetupCommands = p.SetupCommands ?? "",
            Apps = JsonSerializer.Serialize(p.Apps ?? new()), SavePaths = p.SavePaths ?? "",
            AllowedHosts = p.AllowedHosts?.Trim() ?? "",
        }, ct))), ct, "sandbox.template.save", "templates", p.Name);

    [HttpGet("sandbox-quotas")]
    public Task<IActionResult> Quotas(CancellationToken ct) => Run(async me =>
    {
        var quotas = await _sandboxes.QuotasAsync(me, ct);
        var agents = await AgentRules.Agents(_app, me.CompanyId).AsNoTracking().OrderBy(u => u.Name).Select(u => new { u.Id, u.Name }).ToListAsync(ct);
        var rows = new List<object>();
        foreach (var (subject, name) in new[] { (SandboxQuotaDb.Company, "Company"), (SandboxQuotaDb.AgentDefault, "Each agent (default)") }
                     .Concat(agents.Select(a => (a.Id, a.Name))))
            rows.Add(new
            {
                subject, name, limit = quotas.FirstOrDefault(q => q.Subject == subject),
                use = subject == SandboxQuotaDb.AgentDefault ? null : await _sandboxes.UseAsync(me.CompanyId, subject == SandboxQuotaDb.Company ? null : subject, ct),
            });
        return Ok(rows);
    }, ct, "sandbox.quota.list", "quotas");

    [HttpPost("sandbox-quotas")]
    public Task<IActionResult> SaveQuota([FromBody] QuotaPayload p, CancellationToken ct) => Run(async me =>
    {
        await _sandboxes.SaveQuotaAsync(me, new SandboxQuotaDb
        {
            Subject = p.Subject, MaxAtOnce = p.MaxAtOnce, MaxCpu = p.MaxCpu, MaxMemoryMb = p.MaxMemoryMb, HoursPerMonth = p.HoursPerMonth, SpendPerMonth = p.SpendPerMonth,
        }, ct);
        return NoContent();
    }, ct, "sandbox.quota.save", "quotas", $"limits for {p.Subject}");

    [HttpGet("sandboxes")]
    public Task<IActionResult> List([FromQuery] bool history, CancellationToken ct) => Run(async me =>
    {
        var rows = await _sandboxes.ListAsync(me, history, ct);
        var usage = await Task.WhenAll(history ? rows.Select(_ => Task.FromResult<SandboxUsage?>(null)).ToArray() : await UsagesAsync(rows, ct));
        // what each one left behind: uploads are the agent's own input, so they don't count as saved
        var ids = rows.Select(s => s.Id).ToList();
        var saved = history
            ? await _db.SandboxFiles.AsNoTracking().Where(f => ids.Contains(f.SandboxId) && f.Kind != "upload")
                .GroupBy(f => f.SandboxId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct)
            : new Dictionary<Guid, int>();
        return Ok(rows.Select((s, i) => _sandboxes.View(s, usage[i], saved.GetValueOrDefault(s.Id))));
    }, ct, "sandbox.list");

    private async Task<Task<SandboxUsage?>[]> UsagesAsync(List<SandboxDb> rows, CancellationToken ct)
    {
        // one at a time: the database context behind it can't be shared by parallel reads
        var usage = new Task<SandboxUsage?>[rows.Count];
        for (var i = 0; i < rows.Count; i++) usage[i] = Task.FromResult(await _sandboxes.UsageOfAsync(rows[i], ct));
        return usage;
    }

    [HttpPost("sandboxes")]
    public Task<IActionResult> Start([FromBody] RequestPayload p, CancellationToken ct) => Run(async me =>
    {
        if (p.Task?.WorkItemId != null) throw new SandboxException(400, "Work items can't be linked to sandboxes yet.");
        var sandbox = await _sandboxes.RequestAsync(me, p.Template, p.Task?.Key, p.Task?.Title, ct);
        return Ok(_sandboxes.View(sandbox, null));
    }, ct, "sandbox.request", "request", $"task {p.Task?.Key}, template {p.Template}");

    [HttpGet("sandboxes/{id:guid}")]
    public Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Run(async me => Ok(await _sandboxes.DetailAsync(me, id, ct)), ct, "sandbox.view", id);

    [HttpDelete("sandboxes/{id:guid}")]
    public Task<IActionResult> Release(Guid id, CancellationToken ct) => Run(async me =>
    {
        await _sandboxes.ReleaseAsync(me, id, ct);
        return Ok(await _sandboxes.DetailAsync(me, id, ct));
    }, ct, "sandbox.release", id);

    [HttpPost("sandboxes/{id:guid}/stop")]
    public Task<IActionResult> Stop(Guid id, [FromBody] StopPayload p, CancellationToken ct) => Run(async me =>
    {
        await _sandboxes.StopAsync(me, id, p.Reason, ct);
        return NoContent();
    }, ct, "sandbox.stop", id);

    [HttpPost("sandboxes/{id:guid}/discard")]
    public Task<IActionResult> Discard(Guid id, [FromQuery] bool confirm, CancellationToken ct) => Run(async me =>
    {
        await _sandboxes.DiscardAsync(me, id, confirm, ct);
        return NoContent();
    }, ct, "sandbox.discard", id);

    [HttpPost("sandboxes/{id:guid}/commands")]
    public Task<IActionResult> Command(Guid id, [FromBody] CommandPayload p, CancellationToken ct) =>
        Run(async me => Ok(await _sandboxes.CommandAsync(me, id, p.Command, ct)), ct, "sandbox.command", id, p.Command);

    [HttpPost("sandboxes/{id:guid}/files")]
    [RequestSizeLimit(30_000_000)]
    public Task<IActionResult> Upload(Guid id, [FromBody] FilePayload p, CancellationToken ct) => Run(async me =>
    {
        byte[] content;
        try { content = Convert.FromBase64String(p.ContentBase64 ?? ""); }
        catch (FormatException) { throw new SandboxException(400, "The content must be base64."); }
        var file = await _sandboxes.UploadAsync(me, id, p.Path, content, ct);
        return Ok(new { file.Id, file.Kind, file.Path, file.Size });
    }, ct, "sandbox.file.upload", id, p.Path);

    /// <summary>A file from the running sandbox.</summary>
    [HttpGet("sandboxes/{id:guid}/content")]
    public Task<IActionResult> ReadContent(Guid id, [FromQuery] string? path, CancellationToken ct) => Run(async me =>
        File(await _sandboxes.ReadFileAsync(me, id, path, ct), "application/octet-stream", Path.GetFileName(path)), ct, "sandbox.file.download", id, path);

    /// <summary>A file kept on record: uploaded, saved on removal, or the patch of unsaved work.</summary>
    [HttpGet("sandboxes/{id:guid}/files/{fileId:guid}")]
    public Task<IActionResult> Download(Guid id, Guid fileId, CancellationToken ct) => Run(async me =>
    {
        var file = await _sandboxes.KeptFileAsync(me, id, fileId, ct);
        return File(file.Content, file.Kind == "recording" ? "video/webm" : "application/octet-stream", Path.GetFileName(file.Path));
    }, ct, "sandbox.file.download", id, $"kept file {fileId}");

    [HttpPost("sandboxes/{id:guid}/recording")]
    public Task<IActionResult> StartRecording(Guid id, CancellationToken ct) =>
        Run(async me => Ok(new { state = await _sandboxes.StartRecordingAsync(me, id, ct) }), ct, "sandbox.recording.start", id);

    [HttpDelete("sandboxes/{id:guid}/recording")]
    public Task<IActionResult> StopRecording(Guid id, CancellationToken ct) => Run(async me =>
    {
        await _sandboxes.StopRecordingAsync(me, id, ct);
        return NoContent();
    }, ct, "sandbox.recording.stop", id);
}
