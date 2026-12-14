using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Sandboxes;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Sandboxes with a stand-in container host: access, quotas, lifecycle, commands, masking and audit.</summary>
public class SandboxTests
{
    private const long Company = 10, Owner = 1, Bea = 13, Nova = 100, Ada = 101;

    private static readonly SandboxCaller Admin = new(Owner, Company, false, true);
    private static readonly SandboxCaller NovaCaller = new(Nova, Company, true, false);
    private static readonly SandboxCaller AdaCaller = new(Ada, Company, true, false);
    private static readonly SandboxCaller Outsider = new(Bea, Company, false, false);

    private sealed class FakeHost : ISandboxProvider
    {
        public readonly Dictionary<string, Guid> Containers = new();
        public readonly List<string> Scripts = new();
        public bool SavingFails;
        public string Output = "ok";
        public string Key => SandboxProviderCatalog.LocalDocker;
        public IReadOnlyCollection<string> EnforcedNetworks { get; } = new[] { "none" };
        public Task<SandboxCapacity> TestAsync(CancellationToken ct) => Task.FromResult(new SandboxCapacity(8, 4096));
        public Task<string> CreateAsync(SandboxSpec spec, CancellationToken ct)
        {
            var id = "c-" + spec.SandboxId.ToString("N");
            lock (Containers) Containers[id] = spec.SandboxId;
            return Task.FromResult(id);
        }
        public Task<SandboxExec> ExecAsync(string id, string script, TimeSpan timeout, int cap, Stream? input, CancellationToken ct)
        {
            lock (Scripts) Scripts.Add(script);
            if (SavingFails && script.Contains("git add -A")) return Task.FromResult(new SandboxExec(1, Array.Empty<byte>(), false));
            var text = script.Contains("rev-parse") ? "abc123" : script.Contains("git add -A") ? "diff --git a/x b/x" : script.Contains("du -skx") ? "10" : Output;
            return Task.FromResult(new SandboxExec(0, Encoding.UTF8.GetBytes(text), false));
        }
        public Task StartProcessAsync(string id, string script, CancellationToken ct) => Task.CompletedTask;
        public Task CopyInAsync(string id, string localDirectory, string targetDirectory, CancellationToken ct) => Task.CompletedTask;
        public Task<SandboxUsage?> UsageAsync(string id, CancellationToken ct) => Task.FromResult<SandboxUsage?>(null);
        public Task StopAsync(string id, CancellationToken ct) => Task.CompletedTask;
        public Task DestroyAsync(string id, CancellationToken ct) { lock (Containers) Containers.Remove(id); return Task.CompletedTask; }
        public Task<IReadOnlyDictionary<Guid, string>> ListAsync(CancellationToken ct)
        {
            lock (Containers) return Task.FromResult<IReadOnlyDictionary<Guid, string>>(Containers.ToDictionary(c => c.Value, c => c.Key));
        }
    }

    private sealed class NoCheckout : ISandboxCheckout
    {
        public Task CloneAsync(string repository, string branch, string directory, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class World
    {
        public readonly FakeHost Host = new();
        public ServiceProvider Services;
        public Guid TemplateId;
        private readonly string database = Guid.NewGuid().ToString();

        /// <summary>A new server process over the same records and the same container host.</summary>
        public void Restart()
        {
            Services.Dispose();
            Services = Build();
        }

        private ServiceProvider Build()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMemoryCache();
            services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
            services.AddDbContext<SandboxDbContext>(o => o.UseInMemoryDatabase(database + "-sandboxes"));
            services.AddScoped<AccessEventLog>();
            services.AddSingleton<SandboxCoordinator>();
            services.AddSingleton<ISandboxProvider>(Host);
            services.AddSingleton<ISandboxCheckout, NoCheckout>();
            services.AddScoped<SandboxService>();
            return services.BuildServiceProvider();
        }

        public World()
        {
            Services = Build();
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var (id, kind, name) in new[] { (Owner, "user", "Olivia Owner"), (Bea, "user", "Bea Business"), (Nova, "service", "factory-test Nova · Builder (AI agent)"), (Ada, "service", "factory-test Ada (AI agent)") })
                db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
            db.SaveChanges();
        }

        public async Task<T> Do<T>(Func<SandboxService, Task<T>> action)
        {
            using var scope = Services.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<SandboxService>());
        }

        public Task Do(Func<SandboxService, Task> action) => Do(async s => { await action(s); return true; });

        public static SandboxTemplateDb Template(Guid host) => new()
        {
            Name = "factory-test web app", HostId = host, Image = "factory-test/app:1.0", Cpu = 1, MemoryMb = 1024, DiskMb = 2048, Network = "none",
            IdleMinutes = 2, TimeLimitMinutes = 60, Repository = "https://example.com/factory-test/app.git", SavePaths = "out",
        };

        public async Task<World> ReadyAsync(Action<SandboxTemplateDb>? change = null)
        {
            var host = await Do(s => s.AddHostAsync(Admin, "factory-test host", "local-docker", 2, default));
            await Do(s => s.TestHostAsync(Admin, host.Id, default));
            var template = Template(host.Id);
            change?.Invoke(template);
            TemplateId = (await Do(s => s.SaveTemplateAsync(Admin, template, default))).Id;
            return this;
        }

        public async Task<SandboxDb> RequestAsync(SandboxCaller who, string task = "T1")
        {
            var sandbox = await Do(s => s.RequestAsync(who, "factory-test web app", task, "factory-test", default));
            var coordinator = Services.GetRequiredService<SandboxCoordinator>();
            if (coordinator.Starts.TryGetValue(sandbox.Id, out var start)) await start.Task;
            return await RowAsync(sandbox.Id);
        }

        public async Task<SandboxDb> RowAsync(Guid id)
        {
            using var scope = Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<SandboxDbContext>().Sandboxes.AsNoTracking().FirstAsync(s => s.Id == id);
        }

        public async Task<List<AccessEventDb>> AuditAsync()
        {
            using var scope = Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        }
    }

    private static async Task<int> StatusOf(Func<Task> action) => (await action.Should().ThrowAsync<SandboxException>()).Which.Status;

    [Theory]
    [InlineData("remote-docker")]
    [InlineData("kubernetes")]
    [InlineData("aws")]
    [InlineData("azure")]
    [InlineData("gcp")]
    public async Task Providers_that_are_not_configured_cannot_be_added(string provider)
    {
        var world = new World();
        (await StatusOf(() => world.Do(s => s.AddHostAsync(Admin, "x", provider, 0, default)))).Should().Be(400);
        (await world.Do(s => s.HostsAsync(Admin, default))).Should().BeEmpty();
    }

    [Theory]
    [InlineData("app:latest")]
    [InlineData("app")]
    [InlineData("--privileged:1")]
    public void An_image_must_be_pinned(string image)
    {
        var template = World.Template(Guid.NewGuid());
        template.Image = image;
        SandboxService.TemplateProblem(template)!.Value.Field.Should().Be("image");
    }

    [Theory]
    [InlineData("http://example.com/a.git")]
    [InlineData("https://user:pw@example.com/a.git")]
    [InlineData("https://127.0.0.1/a.git")]
    [InlineData("file:///etc")]
    public void A_repository_must_be_a_plain_https_address(string repository)
    {
        var template = World.Template(Guid.NewGuid());
        template.Repository = repository;
        SandboxService.TemplateProblem(template)!.Value.Field.Should().Be("repository");
    }

    [Fact]
    public async Task A_request_reaches_ready_on_its_own_branch_and_is_idempotent()
    {
        var world = await new World().ReadyAsync();
        var sandbox = await world.RequestAsync(NovaCaller);
        sandbox.State.Should().Be(SandboxStates.Ready);
        sandbox.Branch.Should().Be("agent/factory-test-nova-builder/T1");
        sandbox.BaseCommit.Should().Be("abc123");
        (await world.RequestAsync(NovaCaller)).Id.Should().Be(sandbox.Id);
        world.Host.Containers.Should().HaveCount(1);
    }

    [Fact]
    public async Task A_network_policy_the_host_cannot_enforce_starts_nothing()
    {
        var world = await new World().ReadyAsync(t => t.Network = "allowlist");
        (await StatusOf(() => world.RequestAsync(NovaCaller))).Should().Be(409);
        world.Host.Containers.Should().BeEmpty();
    }

    [Fact]
    public async Task Only_those_concerned_see_a_sandbox_and_only_its_agent_runs_in_it()
    {
        var world = await new World().ReadyAsync();
        var id = (await world.RequestAsync(NovaCaller)).Id;

        (await StatusOf(() => world.RequestAsync(Outsider))).Should().Be(403);
        foreach (var other in new[] { AdaCaller, Outsider })
        {
            (await StatusOf(() => world.Do(s => s.DetailAsync(other, id, default)))).Should().Be(404);
            (await StatusOf(() => world.Do(s => s.CommandAsync(other, id, "ls", default)))).Should().Be(404);
            (await StatusOf(() => world.Do(s => s.ReleaseAsync(other, id, default)))).Should().Be(404);
        }
        (await StatusOf(() => world.Do(s => s.CommandAsync(Admin, id, "ls", default)))).Should().Be(403);

        using (var scope = world.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Nova, CompanyId = Company, ClientId = "factory-test", OwnerUserId = Bea, CreatedBy = Owner });
            db.SaveChanges();
        }
        (await world.Do(s => s.ListAsync(Outsider, false, default))).Should().ContainSingle(x => x.Id == id);
        await world.Do(s => s.DetailAsync(Outsider, id, default));
    }

    [Fact]
    public void Manage_sandboxes_cannot_be_held_by_an_agent()
    {
        GovernancePermissionDictionary.AsScopePermissionLookup().Should().ContainKey("sandboxes");
        AgentRules.IsForbidden("sandboxes", "sandboxManage").Should().BeTrue();
        AgentRules.IsForbidden("sandboxes", "sandboxUse").Should().BeFalse();
    }

    [Fact]
    public async Task Each_limit_refuses_with_its_own_name_and_the_refusal_is_on_record()
    {
        var limits = new (long Subject, Action<SandboxQuotaDb> Set, string Expected)[]
        {
            (SandboxQuotaDb.AgentDefault, q => q.MaxAtOnce = 0, "Agent limit reached, sandboxes at once"),
            (SandboxQuotaDb.Company, q => q.MaxAtOnce = 0, "Company limit reached, sandboxes at once"),
            (SandboxQuotaDb.Company, q => q.MaxCpu = 0.5m, "Company limit reached, CPU"),
            (Nova, q => q.MaxMemoryMb = 512, "Agent limit reached, memory"),
            (Nova, q => q.HoursPerMonth = 0, "Agent limit reached, hours per month"),
            (Nova, q => q.SpendPerMonth = 0, "Agent limit reached, spend per month"),
        };
        foreach (var (subject, set, expected) in limits)
        {
            var world = await new World().ReadyAsync();
            var quota = new SandboxQuotaDb { Subject = subject };
            set(quota);
            await world.Do(s => s.SaveQuotaAsync(Admin, quota, default));
            var refused = await ((Func<Task>)(() => world.RequestAsync(NovaCaller))).Should().ThrowAsync<SandboxException>();
            refused.Which.Status.Should().Be(429);
            refused.Which.Message.Should().StartWith(expected);
            (await world.Do(s => s.ListAsync(Admin, true, default))).Should().ContainSingle(x => x.State == SandboxStates.Refused);
            (await world.AuditAsync()).Should().Contain(e => e.Action == "sandbox.request" && !e.Allowed);
        }
    }

    [Fact]
    public async Task Two_requests_at_once_cannot_overshoot_a_limit()
    {
        var world = await new World().ReadyAsync();
        await world.Do(s => s.SaveQuotaAsync(Admin, new SandboxQuotaDb { Subject = Nova, MaxAtOnce = 1 }, default));
        var results = await Task.WhenAll(new[] { "A", "B" }.Select(async task =>
        {
            try { await world.RequestAsync(NovaCaller, task); return 1; }
            catch (SandboxException) { return 0; }
        }));
        results.Sum().Should().Be(1);
    }

    [Fact]
    public async Task A_host_without_enough_free_memory_refuses()
    {
        var world = await new World().ReadyAsync(t => t.MemoryMb = 8192);
        (await ((Func<Task>)(() => world.RequestAsync(NovaCaller))).Should().ThrowAsync<SandboxException>()).Which.Message.Should().Contain("lacks free memory");
        world.Host.Containers.Should().BeEmpty();
    }

    [Fact]
    public async Task A_command_is_on_record_with_secrets_masked()
    {
        var world = await new World().ReadyAsync();
        var id = (await world.RequestAsync(NovaCaller)).Id;
        world.Host.Output = "DB_PASSWORD=hunter2-factory-test";
        var result = await world.Do(s => s.CommandAsync(NovaCaller, id, "echo password=hunter2-factory-test", default));

        result.ExitCode.Should().Be(0);
        (result.Command + result.Output).Should().NotContain("hunter2");
        var audit = await world.AuditAsync();
        audit.Select(e => e.Action).Should().Contain(new[] { "sandbox.command", "sandbox.command.done" });
        audit.Should().NotContain(e => (e.Detail ?? "").Contains("hunter2"));
        audit.First(e => e.Action == "sandbox.command").UserId.Should().Be(Nova);
    }

    [Fact]
    public async Task Release_saves_the_work_then_removes_the_container()
    {
        var world = await new World().ReadyAsync();
        var id = (await world.RequestAsync(NovaCaller)).Id;
        await world.Do(s => s.ReleaseAsync(NovaCaller, id, default));

        (await world.RowAsync(id)).State.Should().Be(SandboxStates.Removed);
        world.Host.Containers.Should().BeEmpty();
        using var scope = world.Services.CreateScope();
        var files = await scope.ServiceProvider.GetRequiredService<SandboxDbContext>().SandboxFiles.ToListAsync();
        files.Select(f => f.Path).Should().Contain(new[] { "changes.patch", "out.tar" });
        (await world.AuditAsync()).Should().Contain(e => e.Action == "sandbox.release");
    }

    [Fact]
    public async Task When_saving_fails_the_container_is_kept_until_an_admin_confirms_discarding_it()
    {
        var world = await new World().ReadyAsync();
        var id = (await world.RequestAsync(NovaCaller)).Id;
        world.Host.SavingFails = true;
        await world.Do(s => s.ReleaseAsync(NovaCaller, id, default));

        (await world.RowAsync(id)).State.Should().Be(SandboxStates.Attention);
        await world.Do(s => s.SweepAsync(default));
        world.Host.Containers.Should().HaveCount(1, "housekeeping must not remove unsaved work");
        (await StatusOf(() => world.Do(s => s.DiscardAsync(Admin, id, false, default)))).Should().Be(400);
        await world.Do(s => s.DiscardAsync(Admin, id, true, default));
        world.Host.Containers.Should().BeEmpty();
        (await world.AuditAsync()).Should().Contain(e => e.Action == "sandbox.discard");
    }

    [Fact]
    public async Task An_admin_stop_needs_a_reason_and_the_agent_is_told()
    {
        var world = await new World().ReadyAsync();
        var id = (await world.RequestAsync(NovaCaller)).Id;
        (await StatusOf(() => world.Do(s => s.StopAsync(Admin, id, " ", default)))).Should().Be(400);
        await world.Do(s => s.StopAsync(Admin, id, "factory-test cleanup", default));
        (await world.RowAsync(id)).StopReason.Should().Be("Stopped by Olivia Owner: factory-test cleanup");
    }

    [Fact]
    public async Task Housekeeping_stops_idle_sandboxes_and_records_missing_containers()
    {
        var world = await new World().ReadyAsync();
        var idle = (await world.RequestAsync(NovaCaller)).Id;
        var gone = (await world.RequestAsync(AdaCaller)).Id;
        using (var scope = world.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SandboxDbContext>();
            (await db.Sandboxes.FirstAsync(s => s.Id == idle)).LastActivityAt = DateTime.UtcNow.AddMinutes(-3);
            await db.SaveChangesAsync();
        }
        world.Host.Containers.Remove("c-" + gone.ToString("N"));

        await world.Do(s => s.SweepAsync(default));

        (await world.RowAsync(idle)).StopReason.Should().Be("Idle for 2 min");
        (await world.RowAsync(gone)).StopReason.Should().Be("Container no longer exists");
        world.Host.Containers.Should().BeEmpty();
    }

    [Fact]
    public async Task A_live_sandbox_is_still_listed_and_usable_after_a_server_restart()
    {
        var world = await new World().ReadyAsync();
        var id = (await world.RequestAsync(NovaCaller)).Id;

        world.Restart();
        await world.Do(s => s.SweepAsync(default));

        (await world.Do(s => s.ListAsync(Admin, false, default))).Should().ContainSingle(x => x.Id == id && x.State == SandboxStates.Ready);
        (await world.Do(s => s.CommandAsync(NovaCaller, id, "ls", default))).ExitCode.Should().Be(0);
        world.Host.Containers.Should().HaveCount(1);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("[{\"Name\":null,\"Command\":\"run\",\"Port\":80,\"HealthPath\":\"/\"}]")]
    [InlineData("[{\"Name\":\"web\",\"Command\":null,\"Port\":80,\"HealthPath\":\"/\"}]")]
    [InlineData("[{\"Name\":\"web\",\"Command\":\"run\",\"Port\":80,\"HealthPath\":null}]")]
    public void A_missing_app_process_value_is_refused_by_field(string apps)
    {
        var template = World.Template(Guid.NewGuid());
        template.Apps = apps;
        SandboxService.TemplateProblem(template)!.Value.Field.Should().Be("apps");
    }

    private sealed class Recorder : ISandboxProcessRunner
    {
        public readonly List<string> Calls = new();
        public Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, Stream? input, TimeSpan timeout, int cap, CancellationToken ct)
        {
            Calls.Add(file + " " + string.Join(' ', args));
            return Task.FromResult(new ProcessResult(0, Array.Empty<byte>(), false, ""));
        }
    }

    [Fact]
    public async Task The_container_is_locked_down()
    {
        var on = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sandboxes:LocalDocker:Enabled"] = "true" }).Build();
        var args = string.Join(' ', new LocalDockerProvider(new Recorder(), on).CreateArguments(new SandboxSpec(Guid.NewGuid(), "app:1", 1.5m, 1024, "none")));

        args.Should().Contain("--network none").And.Contain("--user 1000:1000").And.Contain("--cap-drop ALL")
            .And.Contain("--security-opt no-new-privileges").And.Contain("--pids-limit 512").And.Contain("--cpus 1.5").And.Contain("--memory 1024m");
        args.Should().NotContain("--privileged").And.NotContain("docker.sock").And.NotContain("--volume").And.NotContain(" -v ").And.NotContain("--mount");

        var runner = new Recorder();
        var off = new LocalDockerProvider(runner, new ConfigurationBuilder().Build());
        await ((Func<Task>)(() => off.TestAsync(default))).Should().ThrowAsync<SandboxException>().WithMessage("*switched off*");
        runner.Calls.Should().BeEmpty("the engine is not touched unless switched on");
    }
}
