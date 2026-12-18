using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Sandboxes;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Recording, audit of agents and exports, live free memory, images, networks and permissions.</summary>
public class SandboxReviewTests
{
    private const long Company = 10, Owner = 1, Nova = 100, Ada = 101;
    private static readonly SandboxCaller Admin = new(Owner, Company, false, true);
    private static readonly SandboxCaller NovaCaller = new(Nova, Company, true, false);
    private static readonly SandboxCaller AdaCaller = new(Ada, Company, true, false);

    private sealed class Host : ISandboxProvider
    {
        public long? Free;
        public readonly List<string> Containers = new();
        public string Key => SandboxProviderCatalog.LocalDocker;
        public IReadOnlyCollection<string> EnforcedNetworks { get; } = new[] { "none", "allowlist" };
        public Task<long?> FreeMemoryMbAsync(CancellationToken ct) => Task.FromResult(Free);
        public Task<SandboxCapacity> TestAsync(CancellationToken ct) => Task.FromResult(new SandboxCapacity(8, 16_384));
        public Task<string> CreateAsync(SandboxSpec spec, CancellationToken ct)
        {
            Containers.Add(spec.SandboxId.ToString("N"));
            return Task.FromResult(spec.SandboxId.ToString("N"));
        }
        public Task<SandboxExec> ExecAsync(string id, string script, TimeSpan timeout, int cap, Stream? input, CancellationToken ct) =>
            Task.FromResult(new SandboxExec(0, Encoding.UTF8.GetBytes(script.Contains("rev-parse") ? "abc123" : script.StartsWith("cat /tmp/recordings") ? "video" : ""), false));
        public Task StartProcessAsync(string id, string script, CancellationToken ct) => Task.CompletedTask;
        public Task CopyInAsync(string id, string localDirectory, string targetDirectory, CancellationToken ct) => Task.CompletedTask;
        public Task<SandboxUsage?> UsageAsync(string id, CancellationToken ct) => Task.FromResult<SandboxUsage?>(null);
        public Task StopAsync(string id, CancellationToken ct) => Task.CompletedTask;
        public Task DestroyAsync(string id, CancellationToken ct) { Containers.Remove(id); return Task.CompletedTask; }
        public Task<IReadOnlyDictionary<Guid, string>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(Containers.ToDictionary(Guid.Parse, c => c));
    }

    private sealed class NoCheckout : ISandboxCheckout
    {
        public Task CloneAsync(string repository, string branch, string directory, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Profiles : IAgentProfileStore
    {
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) =>
            Task.FromResult(new Dictionary<long, AgentProfileDoc> { [Nova] = new() { UserId = Nova, CompanyId = companyId, ExternalId = "factory-test.bot_7" } });
        public Task SaveAsync(AgentProfileDoc profile) => Task.CompletedTask;
    }

    private readonly Host _host = new();
    private readonly ServiceProvider _services;

    public SandboxReviewTests()
    {
        var database = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
        services.AddDbContext<SandboxDbContext>(o => o.UseInMemoryDatabase(database + "-sandboxes"));
        services.AddScoped<AccessEventLog>();
        services.AddSingleton<SandboxCoordinator>();
        services.AddSingleton<ISandboxProvider>(_host);
        services.AddSingleton<ISandboxCheckout, NoCheckout>();
        services.AddSingleton<IAgentProfileStore, Profiles>();
        services.AddScoped<SandboxService>();
        _services = services.BuildServiceProvider();
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (id, kind, name) in new[] { (Owner, "user", "Olivia Owner"), (Nova, "service", "factory-test Nova · Builder (AI agent)"), (Ada, "service", "factory-test Ada (AI agent)") })
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        db.SaveChanges();
    }

    private async Task<T> Do<T>(Func<SandboxService, Task<T>> action)
    {
        using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<SandboxService>());
    }

    private Task Do(Func<SandboxService, Task> action) => Do(async s => { await action(s); return true; });

    private async Task<SandboxDb> RequestAsync(SandboxCaller who, string network = "none")
    {
        var templates = await Do(s => s.TemplatesAsync(Admin, default));
        if (templates.Count == 0)
        {
            var host = await Do(s => s.AddHostAsync(Admin, "factory-test host", "local-docker", 0, default));
            await Do(s => s.TestHostAsync(Admin, host.Id, default));
            await Do(s => s.SaveTemplateAsync(Admin, new SandboxTemplateDb
            {
                Name = "factory-test", HostId = host.Id, Image = "factory-test/app:1.0", Cpu = 1, MemoryMb = 1024, DiskMb = 2048, Network = network,
                AllowedHosts = "registry.example.org", IdleMinutes = 5, TimeLimitMinutes = 60, Repository = "https://example.com/factory-test/app.git",
            }, default));
        }
        var sandbox = await Do(s => s.RequestAsync(who, "factory-test", "T1", null, default));
        if (_services.GetRequiredService<SandboxCoordinator>().Starts.TryGetValue(sandbox.Id, out var start)) await start.Task;
        return await RowAsync(sandbox.Id);
    }

    private async Task<SandboxDb> RowAsync(Guid id)
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SandboxDbContext>().Sandboxes.AsNoTracking().FirstAsync(s => s.Id == id);
    }

    private async Task<List<AccessEventDb>> AuditAsync()
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents.AsNoTracking().ToListAsync();
    }

    private async Task<List<SandboxFileDb>> FilesAsync(Guid id)
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SandboxDbContext>().SandboxFiles.AsNoTracking().Where(f => f.SandboxId == id).ToListAsync();
    }

    [Fact]
    public async Task A_second_recording_waits_for_the_first_and_both_are_kept()
    {
        var first = (await RequestAsync(NovaCaller, "allowlist")).Id;
        var second = (await RequestAsync(AdaCaller)).Id;

        (await Do(s => s.StartRecordingAsync(NovaCaller, first, default))).Should().Be("Recording");
        (await Do(s => s.StartRecordingAsync(AdaCaller, second, default))).Should().Be("Waiting");
        await Do(s => s.StopRecordingAsync(NovaCaller, first, default));
        (await RowAsync(second)).RecordingState.Should().Be("Recording");
        await Do(s => s.ReleaseAsync(AdaCaller, second, default));

        (await FilesAsync(first)).Should().Contain(f => f.Kind == "recording");
        (await FilesAsync(second)).Should().Contain(f => f.Kind == "recording");
    }

    [Fact]
    public async Task An_agents_audit_rows_keep_their_detail_and_a_download_is_recorded()
    {
        var id = (await RequestAsync(NovaCaller)).Id;
        await Do(s => s.CommandAsync(NovaCaller, id, "ls", default));
        await Do(s => s.StartRecordingAsync(NovaCaller, id, default));
        await Do(s => s.ReleaseAsync(NovaCaller, id, default));
        var file = (await FilesAsync(id)).First(f => f.Kind == "recording");
        await Do(s => s.KeptFileAsync(Admin, id, file.Id, default));

        var audit = await AuditAsync();
        audit.Single(e => e.Action == "sandbox.command.done").Detail.Should().Contain("task T1").And.Contain("exit 0");
        audit.Single(e => e.Action == "sandbox.release").Detail.Should().Contain("Released by the agent");
        audit.Single(e => e.Action == "sandbox.file.download").Should().Match<AccessEventDb>(e => e.UserId == Owner && e.Detail!.Contains(file.Path));
    }

    [Fact]
    public async Task The_branch_uses_the_external_id()
    {
        (await RequestAsync(NovaCaller)).Branch.Should().Be("agent/factory-test-bot-7/T1");
    }

    [Fact]
    public async Task A_host_whose_free_memory_is_too_low_refuses_and_creates_nothing()
    {
        _host.Free = 512;
        var refused = await ((Func<Task>)(() => RequestAsync(NovaCaller))).Should().ThrowAsync<SandboxException>();
        refused.Which.Message.Should().Contain("lacks free memory: 512 MB free");
        _host.Containers.Should().BeEmpty();
    }

    private sealed class Runner : ISandboxProcessRunner
    {
        public readonly List<string> Calls = new();
        public Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, Stream? input, TimeSpan timeout, int cap, CancellationToken ct)
        {
            Calls.Add(string.Join(' ', args));
            var output = args[0] == "version" ? "28.1.0" : args.Contains("/proc/meminfo") ? "MemTotal: 8000000 kB\nMemAvailable:    2097152 kB\n" : "";
            return Task.FromResult(new ProcessResult(0, Encoding.UTF8.GetBytes(output), false, ""));
        }
    }

    private static LocalDockerProvider Docker(Runner runner) => new(runner,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sandboxes:LocalDocker:Enabled"] = "true" }).Build());

    [Fact]
    public async Task Only_the_operators_images_run_on_the_server()
    {
        var runner = new Runner();
        Docker(runner).ImageProblem("valuepulse/sandbox:1").Should().BeNull();
        await ((Func<Task>)(() => Docker(runner).CreateAsync(new SandboxSpec(Guid.NewGuid(), "someone/else:1", 1, 512, "none"), default)))
            .Should().ThrowAsync<SandboxException>().WithMessage("*only runs these images*");
        runner.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task An_allow_list_sandbox_has_an_internal_network_and_goes_out_only_through_the_proxy()
    {
        var runner = new Runner();
        var spec = new SandboxSpec(Guid.NewGuid(), "valuepulse/sandbox:1", 1, 512, "allowlist", "registry.example.org");
        await Docker(runner).CreateAsync(spec, default);

        runner.Calls.Should().Contain(c => c.StartsWith("network create --internal") && c.Contains("gateway_mode_ipv4=isolated"));
        runner.Calls.Should().Contain(c => c.Contains("VP_MODE=allowlist") && c.Contains("VP_ALLOWED=registry.example.org"));
        var sandbox = runner.Calls.Single(c => c.Contains("--name vp-sandbox-"));
        sandbox.Should().Contain($"--network vp-net-{spec.SandboxId:N}").And.Contain("HTTPS_PROXY=").And.NotContain("--network bridge");
    }

    [Fact]
    public async Task Free_memory_is_read_from_the_host()
    {
        (await Docker(new Runner()).FreeMemoryMbAsync(default)).Should().Be(2048);
    }

    [Fact]
    public void A_company_administrator_can_give_sandbox_permissions_and_nothing_else_new()
    {
        ClaimsPrincipal Person(params Claim[] claims) => new(new ClaimsIdentity(claims, "test"));
        var admin = new Claim("scope", "company:companyUpdate");

        DirectoryGuard.MayGrant(Person(admin), "sandboxes", "sandboxManage").Should().BeTrue();
        DirectoryGuard.MayGrant(Person(admin), "users", "userUpdate").Should().BeFalse();
        DirectoryGuard.MayGrant(Person(), "sandboxes", "sandboxUse").Should().BeFalse();
        DirectoryGuard.MayGrant(Person(admin, new Claim("principal_type", "service")), "sandboxes", "sandboxUse").Should().BeFalse();
        DirectoryGuard.Has(Person(admin), "sandboxes", "sandboxManage").Should().BeFalse("being able to give it is not holding it");
    }
}
