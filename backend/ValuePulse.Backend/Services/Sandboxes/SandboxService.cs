using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Sandboxes;

/// <summary>Who is calling: taken from the token, never from the request.</summary>
public sealed record SandboxCaller(long UserId, long CompanyId, bool CanUse, bool CanManage);

/// <summary>Checks a sandbox repository out on the server, into a folder that is then copied into the container.</summary>
public interface ISandboxCheckout
{
    Task CloneAsync(string repository, string branch, string directory, CancellationToken ct);
}

public sealed class SandboxGitCheckout(ISandboxProcessRunner runner) : ISandboxCheckout
{
    public async Task CloneAsync(string repository, string branch, string directory, CancellationToken ct)
    {
        // no credential helper: the server's own sign-ins must never be used for someone's template
        var result = await runner.RunAsync("git", new[]
        {
            "-c", "credential.helper=", "-c", "protocol.allow=never", "-c", "protocol.https.allow=always", "-c", "http.followRedirects=false",
            "clone", "--depth", "50", "--single-branch", "--branch", branch, "--", repository, directory,
        }, null, TimeSpan.FromMinutes(5), 4096, ct);
        if (result.ExitCode != 0)
            throw new SandboxException(409, "The repository could not be read. Check its address and branch. Private repositories are not supported yet.");
    }
}

/// <summary>What must be shared by every request of this server: locks, running commands and starts in progress.</summary>
public sealed class SandboxCoordinator
{
    /// <summary>Quotas are checked and reserved under this lock, so parallel requests can't overshoot.</summary>
    public SemaphoreSlim Reserve { get; } = new(1, 1);
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _removal = new();
    private readonly ConcurrentDictionary<Guid, int> _running = new();
    public ConcurrentDictionary<Guid, (CancellationTokenSource Cancel, Task Task)> Starts { get; } = new();

    public SemaphoreSlim Removal(Guid id) => _removal.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
    public void Began(Guid id) => _running.AddOrUpdate(id, 1, (_, n) => n + 1);
    public void Ended(Guid id) => _running.AddOrUpdate(id, 0, (_, n) => Math.Max(0, n - 1));
    public bool IsBusy(Guid id) => _running.TryGetValue(id, out var n) && n > 0;
}

public sealed partial class SandboxService
{
    public const string Workspace = "/tmp/workspace";
    private const string Released = "Released by the agent";
    private const int OutputCap = 1_048_576;
    private const int FileCap = 20 * 1_048_576;
    private static readonly TimeSpan CommandLimit = TimeSpan.FromMinutes(30);

    private readonly SandboxDbContext _db;
    private readonly AppDbContext _app;
    private readonly IEnumerable<ISandboxProvider> _providers;
    private readonly ISandboxCheckout _checkout;
    private readonly AccessEventLog _audit;
    private readonly SandboxCoordinator _shared;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SandboxService> _log;
    private readonly IAgentProfileStore? _profiles;

    public SandboxService(SandboxDbContext db, AppDbContext app, IEnumerable<ISandboxProvider> providers, ISandboxCheckout checkout,
        AccessEventLog audit, SandboxCoordinator shared, IServiceScopeFactory scopes, ILogger<SandboxService> log, IAgentProfileStore? profiles = null)
    {
        (_db, _app, _providers, _checkout, _audit, _shared, _scopes, _log, _profiles) = (db, app, providers, checkout, audit, shared, scopes, log, profiles);
    }

    [GeneratedRegex(@"^(\*\.)?[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")] private static partial Regex HostNameRule();
    private static string[] HostNames(string text) => text.Split(new[] { ',', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$")] private static partial Regex TaskKeyRule();
    [GeneratedRegex(@"^[a-z0-9][a-z0-9._/:-]{0,200}(:[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}|@sha256:[a-f0-9]{64})$")] private static partial Regex ImageRule();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._/-]{0,100}$")] private static partial Regex BranchRule();
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,30}$")] private static partial Regex AppNameRule();

    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>A path inside the workspace: relative, without "..".</summary>
    public static bool IsSafePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.Length <= 300 && !path.StartsWith('/') && !path.StartsWith('-') && !path.Contains('\0') && !path.Contains('\n')
        && path.Split('/').All(part => part != "..");

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private ISandboxProvider Provider(string key) =>
        _providers.FirstOrDefault(p => p.Key == key) ?? throw new SandboxException(400, "This provider is not configured.");

    private async Task<ISandboxProvider> ProviderOfAsync(Guid hostId, CancellationToken ct)
    {
        var host = await _db.SandboxHosts.AsNoTracking().FirstOrDefaultAsync(h => h.Id == hostId, ct) ?? throw new SandboxException(409, "The host no longer exists.");
        return Provider(host.Provider);
    }

    private static void NeedManage(SandboxCaller me)
    {
        if (!me.CanManage) throw new SandboxException(403, "You need the Manage sandboxes permission.");
    }

    private async Task AuditAsync(long company, string resource, long user, string action, bool allowed, string detail)
    {
        // not WriteAsync: for agents it drops the detail, and here the task, exit code and reason are the record
        try { await _audit.WriteRequiredAsync(company, "sandbox", resource, user, action, allowed, SandboxMask.Apply(detail)); }
        catch (Exception e) { _log.LogWarning(e, "Could not record {Action} of sandbox {Id}", action, resource); }
    }

    /// <summary>
    /// A refused call is on record like an allowed one: who, what was tried and why it was turned down. The reason comes
    /// first, because the log keeps only the start of a long detail.
    /// </summary>
    public async Task RefusedAsync(SandboxCaller me, string action, string resource, string? attempted, SandboxException refusal)
    {
        // provider failures are not refusals, and some refusals are already written where they are decided
        if (refusal.Status is < 400 or >= 500 || refusal.Data["audited"] != null) return;
        var about = "";
        if (Guid.TryParse(resource, out var id)
            && await _db.Sandboxes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == me.CompanyId) is { } s)
            about = $"agent {s.AgentName}, task {s.TaskKey}, ";
        await AuditAsync(me.CompanyId, resource, me.UserId, action, false,
            $"{about}requester {me.UserId}, refused ({refusal.Status}): {refusal.Message}{(string.IsNullOrEmpty(attempted) ? "" : " Tried: " + attempted)}");
    }

    private static SandboxException AlreadyAudited(int status, string message)
    {
        var refusal = new SandboxException(status, message);
        refusal.Data["audited"] = true;
        return refusal;
    }

    // ── hosts, templates, quotas ────────────────────────────────────────────

    public async Task<List<SandboxHostDb>> HostsAsync(SandboxCaller me, CancellationToken ct)
    {
        NeedManage(me);
        return await _db.SandboxHosts.AsNoTracking().Where(h => h.CompanyId == me.CompanyId).OrderBy(h => h.CreatedAt).ToListAsync(ct);
    }

    public async Task<SandboxHostDb> AddHostAsync(SandboxCaller me, string? name, string? provider, decimal rate, CancellationToken ct)
    {
        NeedManage(me);
        if (!SandboxProviderCatalog.All.Any(p => p.Key == provider && p.Available)) throw new SandboxException(400, "This provider is not configured.");
        name = name?.Trim() ?? "";
        if (name.Length is 0 or > 80 || rate is < 0 or > 10_000) throw new SandboxException(400, "Give the host a name (up to 80 characters) and a rate of 0 or more.");
        var host = new SandboxHostDb { CompanyId = me.CompanyId, Name = name, Provider = provider!, RatePerHour = rate, CreatedBy = me.UserId };
        _db.SandboxHosts.Add(host);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(me.CompanyId, host.Id.ToString(), me.UserId, "sandbox.host.add", true, $"{name} ({provider}), rate {rate}");
        return host;
    }

    public async Task<SandboxHostDb> TestHostAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        NeedManage(me);
        var host = await _db.SandboxHosts.FirstOrDefaultAsync(h => h.Id == id && h.CompanyId == me.CompanyId, ct) ?? throw new SandboxException(404, "Not found.");
        try
        {
            var capacity = await Provider(host.Provider).TestAsync(ct);
            (host.TestOk, host.TestMessage, host.CpuCapacity, host.MemoryMbCapacity) = (true, null, capacity.Cpu, capacity.MemoryMb);
        }
        catch (SandboxException e) { (host.TestOk, host.TestMessage) = (false, e.Message); }
        host.TestedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return host;
    }

    public async Task<List<SandboxTemplateDb>> TemplatesAsync(SandboxCaller me, CancellationToken ct)
    {
        if (!me.CanUse && !me.CanManage) throw new SandboxException(403, "You don't have access to sandboxes.");
        return await _db.SandboxTemplates.AsNoTracking().Where(t => t.CompanyId == me.CompanyId).OrderBy(t => t.Name).ToListAsync(ct);
    }

    /// <summary>The first problem with a template, named by field.</summary>
    public static (string Field, string Message)? TemplateProblem(SandboxTemplateDb t)
    {
        if (t.Name.Trim().Length is 0 or > 80) return ("name", "Give the template a name (up to 80 characters).");
        if (!ImageRule().IsMatch(t.Image) || t.Image.EndsWith(":latest", StringComparison.OrdinalIgnoreCase))
            return ("image", "Pin the image to a tag or digest. The tag 'latest' is not allowed.");
        if (t.Cpu is < 0.1m or > 64) return ("cpu", "CPU must be between 0.1 and 64.");
        if (t.MemoryMb is < 128 or > 262_144) return ("memoryMb", "Memory must be between 128 MB and 256 GB.");
        if (t.DiskMb is < 128 or > 1_048_576) return ("diskMb", "Disk must be between 128 MB and 1 TB.");
        if (t.Network is not ("none" or "allowlist" or "open")) return ("network", "Pick None, Allow list or Open.");
        if (HostNames(t.AllowedHosts) is var names && (names.Length > 100 || names.Any(n => n.Length > 253 || !HostNameRule().IsMatch(n))))
            return ("allowedHosts", "List host names such as registry.example.org or *.example.org, without addresses or ports.");
        if (t.IdleMinutes is < 1 or > 1440) return ("idleMinutes", "Idle timeout must be between 1 minute and 24 hours.");
        if (t.TimeLimitMinutes is < 1 or > 10_080) return ("timeLimitMinutes", "Time limit must be between 1 minute and 7 days.");
        if (!Uri.TryCreate(t.Repository, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0
            || url.IsLoopback || IPAddress.TryParse(url.Host, out _))
            return ("repository", "Use an https address of a repository, without a user name or password.");
        if (!BranchRule().IsMatch(t.Branch)) return ("branch", "Enter a branch name.");
        if (Lines(t.SavePaths).Any(p => !IsSafePath(p))) return ("savePaths", "Save paths are relative to the repository and can't contain '..'.");
        List<SandboxAppProcess>? apps;
        try { apps = JsonSerializer.Deserialize<List<SandboxAppProcess>>(t.Apps); }
        catch (JsonException) { apps = null; }
        // the JSON can carry a null entry or a null value, which the types don't say
        if (apps == null || apps.Count > 10 || apps.Any(a => a?.Name == null || a.Command == null || a.HealthPath == null
            || !AppNameRule().IsMatch(a.Name) || a.Command.Trim().Length == 0 || a.Port is < 1 or > 65535 || !a.HealthPath.StartsWith('/')))
            return ("apps", "Each app process needs a name, a start command, a port and a health path starting with '/'.");
        return null;
    }

    public async Task<SandboxTemplateDb> SaveTemplateAsync(SandboxCaller me, SandboxTemplateDb input, CancellationToken ct)
    {
        NeedManage(me);
        if (TemplateProblem(input) is { } problem) throw new SandboxException(400, problem.Message) { Data = { ["field"] = problem.Field } };
        var host = await _db.SandboxHosts.AsNoTracking().FirstOrDefaultAsync(h => h.Id == input.HostId && h.CompanyId == me.CompanyId, ct)
            ?? throw new SandboxException(400, "Pick a host.");
        if (Provider(host.Provider).ImageProblem(input.Image) is { } notAllowed) throw new SandboxException(400, notAllowed) { Data = { ["field"] = "image" } };
        var existing = await _db.SandboxTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == input.Id, ct);
        if (existing != null && existing.CompanyId != me.CompanyId) throw new SandboxException(404, "Not found.");
        input.CompanyId = me.CompanyId;
        input.UpdatedAt = DateTime.UtcNow;
        if (existing == null) _db.SandboxTemplates.Add(input); else _db.SandboxTemplates.Update(input);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(me.CompanyId, input.Id.ToString(), me.UserId, "sandbox.template.save", true, $"{input.Name}: {input.Image}, network {input.Network}");
        return input;
    }

    public async Task<List<SandboxQuotaDb>> QuotasAsync(SandboxCaller me, CancellationToken ct)
    {
        NeedManage(me);
        return await _db.SandboxQuotas.AsNoTracking().Where(q => q.CompanyId == me.CompanyId).ToListAsync(ct);
    }

    public async Task SaveQuotaAsync(SandboxCaller me, SandboxQuotaDb input, CancellationToken ct)
    {
        NeedManage(me);
        if (input.Subject < SandboxQuotaDb.Company || input.MaxAtOnce < 0 || input.MaxCpu < 0 || input.MaxMemoryMb < 0 || input.HoursPerMonth < 0 || input.SpendPerMonth < 0)
            throw new SandboxException(400, "Limits must be 0 or more.");
        var quota = await _db.SandboxQuotas.FirstOrDefaultAsync(q => q.CompanyId == me.CompanyId && q.Subject == input.Subject, ct);
        if (quota == null) _db.SandboxQuotas.Add(quota = new SandboxQuotaDb { CompanyId = me.CompanyId, Subject = input.Subject });
        (quota.MaxAtOnce, quota.MaxCpu, quota.MaxMemoryMb, quota.HoursPerMonth, quota.SpendPerMonth) =
            (input.MaxAtOnce, input.MaxCpu, input.MaxMemoryMb, input.HoursPerMonth, input.SpendPerMonth);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(me.CompanyId, quota.Id.ToString(), me.UserId, "sandbox.quota.save", true,
            $"subject {quota.Subject}: at once {quota.MaxAtOnce}, cpu {quota.MaxCpu}, memory {quota.MaxMemoryMb}, hours {quota.HoursPerMonth}, spend {quota.SpendPerMonth}");
    }

    public sealed record Use(int AtOnce, decimal Cpu, int MemoryMb, decimal Hours, decimal Spend);

    /// <summary>Current use of the company, or of one agent, this calendar month.</summary>
    public async Task<Use> UseAsync(long company, long? agent, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = await _db.Sandboxes.AsNoTracking()
            .Where(s => s.CompanyId == company && (agent == null || s.AgentId == agent) && s.State != SandboxStates.Refused
                && (s.EndedAt == null || s.EndedAt >= month))
            .Select(s => new { s.State, s.Cpu, s.MemoryMb, s.CreatedAt, s.EndedAt, s.RatePerHour })
            .ToListAsync(ct);
        var live = rows.Where(r => SandboxStates.Live.Contains(r.State)).ToList();
        decimal Hours(DateTime from, DateTime? to) => (decimal)Math.Max(0, ((to ?? now) - (from > month ? from : month)).TotalHours);
        return new Use(live.Count, live.Sum(r => r.Cpu), live.Sum(r => r.MemoryMb),
            Math.Round(rows.Sum(r => Hours(r.CreatedAt, r.EndedAt)), 2), Math.Round(rows.Sum(r => Hours(r.CreatedAt, r.EndedAt) * r.RatePerHour), 2));
    }

    private async Task<string?> QuotaProblemAsync(long company, long agent, SandboxTemplateDb t, CancellationToken ct)
    {
        var quotas = await _db.SandboxQuotas.AsNoTracking().Where(q => q.CompanyId == company).ToListAsync(ct);
        var scopes = new (string Name, SandboxQuotaDb? Quota, long? Agent)[]
        {
            ("Company", quotas.FirstOrDefault(q => q.Subject == SandboxQuotaDb.Company), null),
            ("Agent", quotas.FirstOrDefault(q => q.Subject == agent) ?? quotas.FirstOrDefault(q => q.Subject == SandboxQuotaDb.AgentDefault), agent),
        };
        foreach (var (name, quota, subject) in scopes)
        {
            if (quota == null) continue;
            var use = await UseAsync(company, subject, ct);
            var problem =
                quota.MaxAtOnce is { } n && use.AtOnce + 1 > n ? $"sandboxes at once: {use.AtOnce} of {n} in use"
                : quota.MaxCpu is { } cpu && use.Cpu + t.Cpu > cpu ? $"CPU: {use.Cpu} of {cpu} in use, {t.Cpu} needed"
                : quota.MaxMemoryMb is { } memory && use.MemoryMb + t.MemoryMb > memory ? $"memory: {use.MemoryMb} of {memory} MB in use, {t.MemoryMb} MB needed"
                : quota.HoursPerMonth is { } hours && use.Hours >= hours ? $"hours per month: {use.Hours} of {hours} used"
                : quota.SpendPerMonth is { } spend && use.Spend >= spend ? $"spend per month: {use.Spend} of {spend} used"
                : null;
            if (problem != null) return $"{name} limit reached, {problem}. Ask someone with Manage sandboxes to raise it.";
        }
        return null;
    }

    // ── lifecycle ───────────────────────────────────────────────────────────

    private async Task<string> AgentSlugAsync(long user, CancellationToken ct)
    {
        var name = await _app.Users.AsNoTracking().Where(u => u.Id == user).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "";
        var (shortName, title) = AgentRules.Split(name);
        var external = await ExternalIdAsync(user);
        var slug = Regex.Replace((external ?? $"{shortName} {title}").ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? $"user-{user}" : slug;
    }

    /// <summary>The id an agent is known by outside, when its profile has one.</summary>
    private async Task<string?> ExternalIdAsync(long user)
    {
        if (_profiles == null) return null;
        var company = await _app.Users.AsNoTracking().Where(u => u.Id == user).Select(u => u.CompanyId).FirstOrDefaultAsync();
        try
        {
            var profiles = await _profiles.ForCompanyAsync(Convert.ToInt64(company));
            return profiles.TryGetValue(user, out var profile) && !string.IsNullOrWhiteSpace(profile.ExternalId) ? profile.ExternalId : null;
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Could not read the profile of agent {User}", user);
            return null; // the name still gives a usable branch
        }
    }

    public async Task<SandboxDb> RequestAsync(SandboxCaller me, string? template, string? taskKey, string? taskTitle, CancellationToken ct)
    {
        if (!me.CanUse)
        {
            await AuditAsync(me.CompanyId, "request", me.UserId, "sandbox.request", false, $"task {taskKey}: no Use sandboxes permission");
            throw AlreadyAudited(403, "You need the Use sandboxes permission.");
        }
        if (taskKey == null || !TaskKeyRule().IsMatch(taskKey)) throw new SandboxException(400, "The task needs a key of letters, digits, '.', '_' or '-' (up to 40).");
        taskTitle = SandboxMask.Apply(taskTitle?.Trim());
        if (taskTitle.Length > 200) taskTitle = taskTitle[..200];
        var templates = await _db.SandboxTemplates.AsNoTracking().Where(t => t.CompanyId == me.CompanyId).ToListAsync(ct);
        var t = templates.FirstOrDefault(x => x.Id.ToString() == template) ?? templates.FirstOrDefault(x => x.Name == template)
            ?? throw new SandboxException(404, "No such template.");

        SandboxDb sandbox = null!;
        string? refusal = null;
        var existing = await LockedAsync(async () =>
        {
            var open = await _db.Sandboxes.FirstOrDefaultAsync(s => s.CompanyId == me.CompanyId && s.AgentId == me.UserId && s.TaskKey == taskKey
                && (s.State == SandboxStates.Starting || s.State == SandboxStates.Ready), ct);
            if (open != null) { open.LastActivityAt = DateTime.UtcNow; await _db.SaveChangesAsync(ct); return open; }

            var host = await _db.SandboxHosts.AsNoTracking().FirstOrDefaultAsync(h => h.Id == t.HostId && h.CompanyId == me.CompanyId, ct)
                ?? throw new SandboxException(409, "The template's host no longer exists.");
            var provider = Provider(host.Provider);
            if (!provider.EnforcedNetworks.Contains(t.Network))
                throw new SandboxException(409, $"{host.Name} can't enforce this template's network policy.");

            var user = await _app.Users.AsNoTracking().FirstAsync(u => u.Id == me.UserId, ct);
            sandbox = new SandboxDb
            {
                CompanyId = me.CompanyId, AgentId = me.UserId, AgentName = user.Name, RequestedBy = me.UserId,
                TemplateId = t.Id, TemplateName = t.Name, HostId = host.Id, HostName = host.Name, TaskKey = taskKey, TaskTitle = taskTitle,
                Branch = $"agent/{await AgentSlugAsync(me.UserId, ct)}/{taskKey}", Cpu = t.Cpu, MemoryMb = t.MemoryMb, DiskMb = t.DiskMb,
                IdleMinutes = t.IdleMinutes, TimeLimitMinutes = t.TimeLimitMinutes, RatePerHour = host.RatePerHour, SavePaths = t.SavePaths,
            };

            refusal = await QuotaProblemAsync(me.CompanyId, me.UserId, t, ct);
            var reserved = await _db.Sandboxes.Where(s => s.HostId == host.Id && SandboxStates.Live.Contains(s.State)).SumAsync(s => s.MemoryMb, ct);
            if (refusal == null && host.MemoryMbCapacity > 0 && reserved + t.MemoryMb > host.MemoryMbCapacity)
                refusal = $"The host lacks free memory: {host.MemoryMbCapacity - reserved} MB free, {t.MemoryMb} MB needed. Ask someone with Manage sandboxes.";
            // what is really free on the host, not only what sandboxes have reserved
            if (refusal == null && await provider.FreeMemoryMbAsync(ct) is { } free && free < t.MemoryMb)
                refusal = $"The host lacks free memory: {free} MB free, {t.MemoryMb} MB needed. Ask someone with Manage sandboxes.";
            if (refusal != null) (sandbox.State, sandbox.Reason, sandbox.EndedAt) = (SandboxStates.Refused, refusal, DateTime.UtcNow);
            _db.Sandboxes.Add(sandbox);
            await _db.SaveChangesAsync(ct);
            return (SandboxDb?)null;
        }, ct);
        if (existing != null) return existing;

        await AuditAsync(me.CompanyId, sandbox.Id.ToString(), me.UserId, "sandbox.request", refusal == null, $"task {taskKey}, template {t.Name}{(refusal == null ? "" : ": " + refusal)}");
        if (refusal != null) throw AlreadyAudited(429, refusal);

        var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(Math.Min(t.TimeLimitMinutes, 60)));
        var id = sandbox.Id;
        var start = new TaskCompletionSource();
        _shared.Starts[id] = (cancel, start.Task);
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SandboxService>().StartAsync(id, cancel.Token);
            }
            catch (Exception e) { _log.LogError(e, "Sandbox {Id} did not start", id); }
            finally { _shared.Starts.TryRemove(id, out _); start.SetResult(); }
        });
        return sandbox;
    }

    private async Task StartAsync(Guid id, CancellationToken ct)
    {
        var sandbox = await _db.Sandboxes.FirstAsync(s => s.Id == id, ct);
        var template = await _db.SandboxTemplates.AsNoTracking().FirstAsync(t => t.Id == sandbox.TemplateId, ct);
        var folder = Path.Combine(Path.GetTempPath(), $"vp-checkout-{id:N}");
        ISandboxProvider? provider = null;
        async Task StepAsync(string step)
        {
            ct.ThrowIfCancellationRequested();
            sandbox.Step = step;
            await _db.SaveChangesAsync(ct);
        }
        async Task RunAsync(string script, TimeSpan limit, string failure)
        {
            var result = await provider!.ExecAsync(sandbox.ContainerId!, script, limit, 8192, null, ct);
            if (result.ExitCode != 0) throw new SandboxException(409, $"{failure} (exit {result.ExitCode}): {SandboxMask.Apply(Tail(result.Text))}");
        }
        try
        {
            provider = await ProviderOfAsync(sandbox.HostId, ct);
            await StepAsync("Creating container");
            sandbox.ContainerId = await provider.CreateAsync(new SandboxSpec(id, template.Image, template.Cpu, template.MemoryMb, template.Network,
                string.Join(',', HostNames(template.AllowedHosts))), ct);
            await StepAsync("Checking out");
            await _checkout.CloneAsync(template.Repository, template.Branch, folder, ct);
            await provider.CopyInAsync(sandbox.ContainerId, folder, Workspace, ct);
            var head = await provider.ExecAsync(sandbox.ContainerId, $"cd {Workspace} && git checkout -q -b {Quote(sandbox.Branch)} && git rev-parse HEAD", TimeSpan.FromMinutes(1), 4096, null, ct);
            if (head.ExitCode != 0) throw new SandboxException(409, $"The task branch could not be created: {SandboxMask.Apply(Tail(head.Text))}");
            sandbox.BaseCommit = head.Text.Trim();
            await StepAsync("Setup");
            foreach (var command in Lines(template.SetupCommands))
                await RunAsync($"cd {Workspace} && exec 2>&1\n{command}", TimeSpan.FromMinutes(20), $"Setup command '{SandboxMask.Apply(command)}' failed");
            await StepAsync("Starting app");
            foreach (var app in JsonSerializer.Deserialize<List<SandboxAppProcess>>(template.Apps) ?? new())
            {
                await provider.StartProcessAsync(sandbox.ContainerId, $"cd {Workspace} && exec sh -c {Quote(app.Command)} > /tmp/app-{app.Name}.log 2>&1", ct);
                await RunAsync($"for i in $(seq 1 60); do curl -fsS -o /dev/null {Quote($"http://127.0.0.1:{app.Port}{app.HealthPath}")} && exit 0; sleep 2; done; tail -n 5 /tmp/app-{app.Name}.log; exit 1",
                    TimeSpan.FromMinutes(4), $"The app process '{app.Name}' did not pass its health check");
            }
            await StepAsync("Checking browser and recorder");
            await StartScreenAsync(provider, sandbox.ContainerId, ct);
            ct.ThrowIfCancellationRequested();
            (sandbox.State, sandbox.Step, sandbox.LastActivityAt) = (SandboxStates.Ready, null, DateTime.UtcNow);
            await _db.SaveChangesAsync(ct);
            await AuditAsync(sandbox.CompanyId, id.ToString(), sandbox.AgentId, "sandbox.start", true, $"task {sandbox.TaskKey}, branch {sandbox.Branch}");
        }
        catch (Exception e)
        {
            // cancelled means someone is removing it: that path records what happened
            var stopped = e is OperationCanceledException;
            var reason = e is SandboxException ? e.Message : stopped ? "Starting took too long or was stopped." : "Starting failed.";
            if (!stopped) _log.LogWarning(e, "Sandbox {Id} failed at {Step}", id, sandbox.Step);
            await _db.SaveChangesAsync(CancellationToken.None); // keeps the container id for removal
            await _db.Entry(sandbox).ReloadAsync(CancellationToken.None);
            if (sandbox.State != SandboxStates.Starting) return;
            (sandbox.State, sandbox.Reason, sandbox.EndedAt) = (SandboxStates.Failed, $"Failed at '{sandbox.Step}': {reason}", DateTime.UtcNow);
            try { if (provider != null && sandbox.ContainerId != null) await provider.DestroyAsync(sandbox.ContainerId, CancellationToken.None); }
            catch (SandboxException x) { sandbox.Reason += " " + x.Message; }
            await _db.SaveChangesAsync(CancellationToken.None);
            await AuditAsync(sandbox.CompanyId, id.ToString(), sandbox.AgentId, "sandbox.start", false, $"task {sandbox.TaskKey}: {sandbox.Reason}");
        }
        finally
        {
            if (Directory.Exists(folder))
                try { Directory.Delete(folder, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.LogWarning(e, "Could not delete {Folder}", folder); }
        }
    }

    private static string Tail(string text) => text.Length <= 500 ? text.Trim() : text[^500..].Trim();

    /// <summary>
    /// Saves the work, then removes the container. If saving fails the container is stopped and kept
    /// ("Needs attention"). Every way a sandbox ends goes through here.
    /// </summary>
    public async Task RemoveAsync(Guid id, string reason, long by, CancellationToken ct)
    {
        if (_shared.Starts.TryGetValue(id, out var start)) { start.Cancel.Cancel(); await start.Task; }
        var gate = _shared.Removal(id);
        await gate.WaitAsync(ct);
        try
        {
            var sandbox = await _db.Sandboxes.FirstAsync(s => s.Id == id, ct);
            await _db.Entry(sandbox).ReloadAsync(ct);
            if (!SandboxStates.Live.Contains(sandbox.State))
            {
                // stopped while it was starting: the start has cleaned up, the record still says who asked and why
                if (start.Task != null && sandbox.State == SandboxStates.Failed)
                {
                    (sandbox.State, sandbox.StopReason) = (SandboxStates.Removed, reason);
                    await _db.SaveChangesAsync(ct);
                    await AuditAsync(sandbox.CompanyId, id.ToString(), by, "sandbox.stop", true, $"agent {sandbox.AgentName}, task {sandbox.TaskKey}: {reason}");
                }
                return;
            }
            var wasReady = sandbox.State is SandboxStates.Ready or SandboxStates.Stopping;
            sandbox.State = SandboxStates.Stopping;
            sandbox.StopReason ??= reason;
            await _db.SaveChangesAsync(ct);
            var provider = await ProviderOfAsync(sandbox.HostId, ct);
            if (sandbox.ContainerId != null)
            {
                if (wasReady && sandbox.BaseCommit != null)
                {
                    try { await SaveWorkAsync(provider, sandbox, ct); }
                    catch (SandboxException e)
                    {
                        (sandbox.State, sandbox.Reason, sandbox.EndedAt) = (SandboxStates.Attention, "Saving the work failed: " + e.Message, DateTime.UtcNow);
                        await provider.StopAsync(sandbox.ContainerId, ct);
                        await _db.SaveChangesAsync(ct);
                        await AuditAsync(sandbox.CompanyId, id.ToString(), by, "sandbox.stop", false, $"agent {sandbox.AgentName}, task {sandbox.TaskKey}: {sandbox.Reason}");
                        return;
                    }
                }
                await provider.DestroyAsync(sandbox.ContainerId, ct); // on failure it stays Stopping and is retried
            }
            (sandbox.State, sandbox.Step, sandbox.EndedAt, sandbox.RecordingState) = (SandboxStates.Removed, null, DateTime.UtcNow, null);
            await _db.SaveChangesAsync(ct);
            await AuditAsync(sandbox.CompanyId, id.ToString(), by, sandbox.StopReason == Released ? "sandbox.release" : "sandbox.stop", true,
                $"agent {sandbox.AgentName}, task {sandbox.TaskKey}: {sandbox.StopReason}");
            await NextRecordingAsync(sandbox.HostId, ct);
        }
        finally { gate.Release(); }
    }

    private async Task SaveWorkAsync(ISandboxProvider provider, SandboxDb sandbox, CancellationToken ct)
    {
        // a retried removal replaces what an earlier attempt saved
        _db.SandboxFiles.RemoveRange(await _db.SandboxFiles.Where(f => f.SandboxId == sandbox.Id && (f.Kind == "patch" || f.Kind == "saved")).ToListAsync(ct));
        async Task<byte[]> Collect(string script)
        {
            var result = await provider.ExecAsync(sandbox.ContainerId!, script, TimeSpan.FromMinutes(5), FileCap, null, ct);
            if (result.ExitCode != 0) throw new SandboxException(409, "A file could not be read from the sandbox.");
            if (result.Truncated) throw new SandboxException(409, "The work to save is larger than 20 MB.");
            return result.Output;
        }
        void Keep(string kind, string path, byte[] content) => _db.SandboxFiles.Add(new SandboxFileDb
        {
            SandboxId = sandbox.Id, CompanyId = sandbox.CompanyId, Kind = kind, Path = path, Content = content, Size = content.Length,
        });

        if (sandbox.RecordingState == Recording) await FinishRecordingAsync(provider, sandbox, ct);

        // everything since the checkout: unsaved changes, new files and commits that went nowhere
        var patch = await Collect($"cd {Workspace} && git add -A && git diff --cached --binary {sandbox.BaseCommit}");
        if (patch.Length > 0) Keep("patch", "changes.patch", patch);
        foreach (var path in Lines(sandbox.SavePaths))
        {
            var exists = await provider.ExecAsync(sandbox.ContainerId!, $"cd {Workspace} && test -e {Quote(path)}", TimeSpan.FromMinutes(1), 16, null, ct);
            if (exists.ExitCode == 0) Keep("saved", path.TrimEnd('/') + ".tar", await Collect($"cd {Workspace} && tar -cf - -- {Quote(path)}"));
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task DiscardAsync(SandboxCaller me, Guid id, bool confirmed, CancellationToken ct)
    {
        NeedManage(me);
        var sandbox = await _db.Sandboxes.FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == me.CompanyId, ct) ?? throw new SandboxException(404, "Not found.");
        if (sandbox.State != SandboxStates.Attention) throw new SandboxException(409, "Only a sandbox that needs attention can be discarded.");
        if (!confirmed) throw new SandboxException(400, "Confirm that the unsaved work can be lost.");
        if (sandbox.ContainerId != null) await (await ProviderOfAsync(sandbox.HostId, ct)).DestroyAsync(sandbox.ContainerId, ct);
        sandbox.State = SandboxStates.Removed;
        await _db.SaveChangesAsync(ct);
        await AuditAsync(me.CompanyId, id.ToString(), me.UserId, "sandbox.discard", true, $"agent {sandbox.AgentName}, task {sandbox.TaskKey}: unsaved work discarded");
    }

    // ── access ──────────────────────────────────────────────────────────────

    /// <summary>The agents a person is responsible for (the owner recorded on the integration).</summary>
    private Task<List<long>> ResponsibleForAsync(SandboxCaller me, CancellationToken ct) =>
        _app.ServicePrincipals.AsNoTracking().Where(p => p.CompanyId == me.CompanyId && p.OwnerUserId == me.UserId).Select(p => p.UserId).ToListAsync(ct);

    public async Task<List<SandboxDb>> ListAsync(SandboxCaller me, bool history, CancellationToken ct)
    {
        var mine = await ResponsibleForAsync(me, ct);
        if (me.CanUse) mine.Add(me.UserId);
        if (!me.CanManage && mine.Count == 0) throw new SandboxException(403, "You don't have access to sandboxes.");
        var live = new[] { SandboxStates.Starting, SandboxStates.Ready, SandboxStates.Stopping, SandboxStates.Attention };
        return await _db.Sandboxes.AsNoTracking()
            .Where(s => s.CompanyId == me.CompanyId && (me.CanManage || mine.Contains(s.AgentId)) && live.Contains(s.State) != history)
            .OrderByDescending(s => s.CreatedAt).Take(200).ToListAsync(ct);
    }

    /// <summary>Anyone who may not see it gets "not found".</summary>
    public async Task<SandboxDb> VisibleAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        var sandbox = await _db.Sandboxes.FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == me.CompanyId, ct);
        if (sandbox != null && (me.CanManage || (me.CanUse && sandbox.AgentId == me.UserId) || (await ResponsibleForAsync(me, ct)).Contains(sandbox.AgentId)))
            return sandbox;
        throw new SandboxException(404, "Not found.");
    }

    /// <summary>Only the owning agent acts inside its sandbox.</summary>
    private async Task<SandboxDb> OwnAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        var sandbox = await VisibleAsync(me, id, ct);
        if (sandbox.AgentId != me.UserId || !me.CanUse) throw new SandboxException(403, "Only the agent that owns this sandbox can do that.");
        return sandbox;
    }

    private async Task<SandboxDb> ReadyAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        var sandbox = await OwnAsync(me, id, ct);
        if (sandbox.State != SandboxStates.Ready) throw new SandboxException(409, $"The sandbox is not ready ({sandbox.State}{(sandbox.StopReason is { } r ? ": " + r : "")}).");
        return sandbox;
    }

    public async Task ReleaseAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        await OwnAsync(me, id, ct);
        await RemoveAsync(id, Released, me.UserId, ct);
    }

    public async Task StopAsync(SandboxCaller me, Guid id, string? why, CancellationToken ct)
    {
        NeedManage(me);
        await VisibleAsync(me, id, ct);
        why = why?.Trim() ?? "";
        if (why.Length is 0 or > 200) throw new SandboxException(400, "Say why you are stopping it (up to 200 characters).");
        var name = await _app.Users.AsNoTracking().Where(u => u.Id == me.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        await RemoveAsync(id, SandboxMask.Apply($"Stopped by {name}: {why}"), me.UserId, ct);
    }

    // ── commands and files ──────────────────────────────────────────────────

    private async Task TouchAsync(SandboxDb sandbox)
    {
        sandbox.LastActivityAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(CancellationToken.None);
    }

    public async Task<SandboxCommandDb> CommandAsync(SandboxCaller me, Guid id, string? command, CancellationToken ct)
    {
        var sandbox = await ReadyAsync(me, id, ct);
        if (string.IsNullOrWhiteSpace(command) || command.Length > 10_000) throw new SandboxException(400, "Send a command of up to 10,000 characters.");
        var provider = await ProviderOfAsync(sandbox.HostId, ct);
        var masked = SandboxMask.Apply(command);
        var row = new SandboxCommandDb { SandboxId = id, CompanyId = me.CompanyId, RequestedBy = me.UserId, Command = masked };
        // on record first: if either write fails, the command does not run
        _db.SandboxCommands.Add(row);
        await TouchAsync(sandbox);
        await _audit.WriteRequiredAsync(me.CompanyId, "sandbox", id.ToString(), me.UserId, "sandbox.command", true, $"task {sandbox.TaskKey}, requester {me.UserId}: {masked}", ct);

        var timer = Stopwatch.StartNew();
        _shared.Began(id);
        try
        {
            var left = sandbox.CreatedAt.AddMinutes(sandbox.TimeLimitMinutes) - DateTime.UtcNow;
            var limit = left < CommandLimit ? TimeSpan.FromSeconds(Math.Max(1, left.TotalSeconds)) : CommandLimit;
            var result = await provider.ExecAsync(sandbox.ContainerId!, $"cd {Workspace} && exec 2>&1\n{command}", limit, OutputCap, null, ct);
            (row.ExitCode, row.Output, row.Truncated) = (result.ExitCode, SandboxMask.Apply(result.Text), result.Truncated);
        }
        finally
        {
            _shared.Ended(id);
            row.DurationMs = timer.ElapsedMilliseconds;
            await TouchAsync(sandbox);
            // the command was allowed whatever it returned: "denied" means refused, the exit code is in the detail
            await AuditAsync(me.CompanyId, id.ToString(), me.UserId, "sandbox.command.done", true,
                $"task {sandbox.TaskKey}: exit {(row.ExitCode?.ToString() ?? "unknown")}, {row.DurationMs} ms");
        }
        return row;
    }

    public async Task<SandboxFileDb> UploadAsync(SandboxCaller me, Guid id, string? path, byte[] content, CancellationToken ct)
    {
        var sandbox = await ReadyAsync(me, id, ct);
        if (!IsSafePath(path) || path!.EndsWith('/')) throw new SandboxException(400, "Use a file path relative to the repository.");
        if (content.Length > FileCap) throw new SandboxException(413, "A file can be up to 20 MB.");
        var provider = await ProviderOfAsync(sandbox.HostId, ct);
        using var input = new MemoryStream(content);
        var result = await provider.ExecAsync(sandbox.ContainerId!, $"cd {Workspace} && mkdir -p \"$(dirname {Quote(path)})\" && cat > {Quote(path)}", TimeSpan.FromMinutes(2), 4096, input, ct);
        if (result.ExitCode != 0) throw new SandboxException(409, "The file could not be written.");
        var file = new SandboxFileDb { SandboxId = id, CompanyId = me.CompanyId, Kind = "upload", Path = path, Content = content, Size = content.Length };
        _db.SandboxFiles.Add(file);
        await TouchAsync(sandbox);
        await AuditAsync(me.CompanyId, id.ToString(), me.UserId, "sandbox.file.upload", true, $"task {sandbox.TaskKey}: {path} ({content.Length} bytes)");
        return file;
    }

    public async Task<byte[]> ReadFileAsync(SandboxCaller me, Guid id, string? path, CancellationToken ct)
    {
        var sandbox = await ReadyAsync(me, id, ct);
        if (!IsSafePath(path)) throw new SandboxException(400, "Use a file path relative to the repository.");
        var provider = await ProviderOfAsync(sandbox.HostId, ct);
        var result = await provider.ExecAsync(sandbox.ContainerId!, $"cd {Workspace} && cat -- {Quote(path!)}", TimeSpan.FromMinutes(2), FileCap, null, ct);
        if (result.ExitCode != 0) throw new SandboxException(404, "No such file.");
        if (result.Truncated) throw new SandboxException(413, "A file can be up to 20 MB.");
        await TouchAsync(sandbox);
        await AuditAsync(me.CompanyId, id.ToString(), me.UserId, "sandbox.file.download", true, $"task {sandbox.TaskKey}: {path}");
        return result.Output;
    }

    public async Task<object> DetailAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        var sandbox = await VisibleAsync(me, id, ct);
        if (sandbox.AgentId == me.UserId && SandboxStates.Live.Contains(sandbox.State)) await TouchAsync(sandbox);
        var commands = await _db.SandboxCommands.AsNoTracking().Where(c => c.SandboxId == id).OrderBy(c => c.StartedAt).Take(500).ToListAsync(ct);
        var files = await _db.SandboxFiles.AsNoTracking().Where(f => f.SandboxId == id).OrderBy(f => f.CreatedAt)
            .Select(f => new { f.Id, f.Kind, f.Path, f.Size, f.CreatedAt }).ToListAsync(ct);
        var host = await _db.SandboxHosts.AsNoTracking().FirstOrDefaultAsync(h => h.Id == sandbox.HostId, ct);
        return new
        {
            sandbox = View(sandbox, null), commands, files,
            diskEnforcement = host?.Provider == SandboxProviderCatalog.LocalDocker ? "Measured: the sandbox is stopped when over its limit" : null,
        };
    }

    public object View(SandboxDb s, SandboxUsage? usage, int savedFiles = 0)
    {
        var live = SandboxStates.Live.Contains(s.State);
        var timeLimit = s.CreatedAt.AddMinutes(s.TimeLimitMinutes);
        var idle = s.LastActivityAt.AddMinutes(s.IdleMinutes);
        return new
        {
            s.Id, s.AgentId, s.AgentName, s.TaskKey, s.TaskTitle, s.TemplateName, s.HostName, s.Branch, s.State, s.Step, s.Reason, s.StopReason,
            s.Cpu, s.MemoryMb, s.DiskMb, s.CreatedAt, s.EndedAt, s.RecordingState,
            StopsAt = !live ? (DateTime?)null : idle < timeLimit && !_shared.IsBusy(s.Id) ? idle : timeLimit,
            CpuPercent = usage?.CpuPercent, MemoryUsed = usage?.Memory, SavedFiles = savedFiles,
        };
    }

    public async Task<SandboxUsage?> UsageOfAsync(SandboxDb s, CancellationToken ct)
    {
        if (s.State != SandboxStates.Ready || s.ContainerId == null) return null;
        try { return await (await ProviderOfAsync(s.HostId, ct)).UsageAsync(s.ContainerId, ct); }
        catch (SandboxException) { return null; }
    }

    // ── housekeeping ────────────────────────────────────────────────────────

    /// <summary>Stops what is idle, over time or over disk, finishes removals and squares the records with the host.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var live = await _db.Sandboxes.AsNoTracking().Where(s => SandboxStates.Live.Contains(s.State)).ToListAsync(ct);
        foreach (var provider in _providers)
        {
            IReadOnlyDictionary<Guid, string> containers;
            try { containers = await provider.ListAsync(ct); }
            catch (SandboxException e) { _log.LogWarning("Sandbox host unavailable: {Message}", e.Message); continue; }
            var hosts = await _db.SandboxHosts.AsNoTracking().Where(h => h.Provider == provider.Key).Select(h => h.Id).ToListAsync(ct);

            foreach (var s in live.Where(s => hosts.Contains(s.HostId)))
            {
                // the minute covers the moment between a request being recorded and its start being registered
                if (_shared.Starts.ContainsKey(s.Id) || (s.State == SandboxStates.Starting && now < s.CreatedAt.AddMinutes(1))) continue;
                string? reason = null;
                if (s.ContainerId != null && !containers.ContainsKey(s.Id)) reason = "Container no longer exists";
                else if (s.State == SandboxStates.Starting) reason = "The server restarted while it was starting";
                else if (s.State == SandboxStates.Stopping) reason = s.StopReason ?? "Stopped";
                else if (now >= s.CreatedAt.AddMinutes(s.TimeLimitMinutes)) reason = "Time limit reached";
                else if (!_shared.IsBusy(s.Id) && now >= s.LastActivityAt.AddMinutes(s.IdleMinutes)) reason = $"Idle for {s.IdleMinutes} min";
                else
                {
                    if (await provider.DiskKbAsync(s.ContainerId!, ct) is { } kb && kb > s.DiskMb * 1024L) reason = "Over the disk limit";
                }
                if (reason == null) continue;
                try
                {
                    if (reason == "Container no longer exists")
                    {
                        var row = await _db.Sandboxes.FirstAsync(x => x.Id == s.Id, ct);
                        await provider.DestroyAsync(s.ContainerId!, ct); // its proxy and network may still be there
                        (row.State, row.StopReason, row.EndedAt, row.RecordingState) = (SandboxStates.Removed, reason, now, null);
                        await _db.SaveChangesAsync(ct);
                        await AuditAsync(s.CompanyId, s.Id.ToString(), s.AgentId, "sandbox.stop", true, $"task {s.TaskKey}: {reason}");
                    }
                    else await RemoveAsync(s.Id, reason, s.AgentId, ct);
                }
                catch (SandboxException e) { _log.LogWarning("Sandbox {Id} will be retried: {Message}", s.Id, e.Message); }
            }

            // containers nothing on record accounts for
            var kept = await _db.Sandboxes.AsNoTracking().Where(s => SandboxStates.Live.Contains(s.State) || s.State == SandboxStates.Attention).Select(s => s.Id).ToListAsync(ct);
            foreach (var (sandbox, container) in containers.Where(c => !kept.Contains(c.Key) && !_shared.Starts.ContainsKey(c.Key)))
            {
                try { await provider.DestroyAsync(container, ct); }
                catch (SandboxException e) { _log.LogWarning("Orphan sandbox {Id}: {Message}", sandbox, e.Message); }
            }
            foreach (var host in hosts) await NextRecordingAsync(host, ct);
        }
    }
}

public sealed class SandboxSweeper(IServiceScopeFactory scopes, IConfiguration config, ILogger<SandboxSweeper> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!string.Equals(config["Sandboxes:LocalDocker:Enabled"], "true", StringComparison.OrdinalIgnoreCase)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SandboxDbContext>().EnsureSchemaAsync(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<SandboxService>().SweepAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogError(e, "Sandbox housekeeping failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
