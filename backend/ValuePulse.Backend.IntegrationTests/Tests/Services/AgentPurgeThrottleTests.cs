using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Agents;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The schedule tick runs the 30-day purge once an hour, not every 10 seconds. In-memory database.</summary>
public class AgentPurgeThrottleTests
{
    private const long Company = 10, Agent = 2;

    private sealed class Db : AppDbContext
    {
        public Db(DbContextOptions<AppDbContext> options) : base(options) { }
        public bool FailStaleSave { get; set; }
        public int StaleSaves { get; private set; }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (ChangeTracker.Entries<AgentEventDb>().Any(e => e.State == EntityState.Modified && e.Entity.Summary == AgentEventService.Purged))
            {
                StaleSaves++;
                if (FailStaleSave) { FailStaleSave = false; throw new InvalidOperationException("db down"); }
            }
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class Audit : AccessEventLog
    {
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;
        public FakeTimeProvider(DateTimeOffset start) => _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed record World(Db Db, AgentEventService Events, FakeTimeProvider Clock);

    private static async Task<World> MakeAsync(bool withThrottle = true)
    {
        var db = new Db(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var services = new ServiceCollection();
        services.AddLogging();
        if (withThrottle) services.AddSingleton(new AgentPurgeThrottle(clock));
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        db.Users.Add(new UserDB { Id = Agent, RoleId = 1, CompanyId = Company, Name = "Ada (AI agent)", Email = "u2@factory-test.local", Status = "active", Kind = "service" });
        db.AgentProfiles.Add(new AgentProfileDb { UserId = Agent, CompanyId = Company, ScheduleOn = true, Enabled = true });
        await db.SaveChangesAsync();
        return new World(db, new AgentEventService(db, new Audit(db), services.BuildServiceProvider()), clock);
    }

    private static async Task<AgentEventDb> OldEventAsync(World w, int days = 31)
    {
        var e = new AgentEventDb
        {
            CompanyId = Company, AgentId = Agent, Source = "mention", State = "done", Summary = "factory-test ask", Reply = "what the agent wrote",
            CreatedAt = DateTime.UtcNow.AddDays(-days), UpdatedAt = DateTime.UtcNow.AddDays(-days),
        };
        w.Db.AgentEvents.Add(e);
        await w.Db.SaveChangesAsync();
        return e;
    }

    [Fact]
    public async Task First_tick_purges_old_text()
    {
        var w = await MakeAsync();
        var e = await OldEventAsync(w);
        await w.Events.TickAsync(default);
        (e.Summary, e.Reply).Should().Be((AgentEventService.Purged, AgentEventService.Purged));
    }

    [Fact]
    public async Task Second_tick_straight_after_does_not_scan_again_and_the_next_due_purge_catches_up()
    {
        var w = await MakeAsync();
        await OldEventAsync(w);
        await w.Events.TickAsync(default);

        var late = await OldEventAsync(w);
        await w.Events.TickAsync(default);
        late.Reply.Should().Be("what the agent wrote", "the purge ran a moment ago, so this tick skips it");

        w.Clock.Advance(TimeSpan.FromMinutes(59));
        await w.Events.TickAsync(default);
        late.Reply.Should().Be("what the agent wrote", "59 minutes is not an hour");

        w.Clock.Advance(TimeSpan.FromMinutes(1));
        await w.Events.TickAsync(default);
        late.Reply.Should().Be(AgentEventService.Purged);
    }

    [Fact]
    public async Task Schedules_still_fire_on_a_tick_that_skips_the_purge()
    {
        var w = await MakeAsync();
        await w.Events.TickAsync(default); // the purge for this hour
        var p = await w.Db.AgentProfiles.FirstAsync();
        (p.Cron, p.TimeZone, p.NextRunAt) = ("0 9 * * *", "UTC", DateTime.UtcNow.AddMinutes(-1));
        await w.Db.SaveChangesAsync();

        await w.Events.TickAsync(default);

        w.Db.AgentEvents.Count(e => e.Source == "schedule").Should().Be(1);
        p.NextRunAt.Should().BeAfter(DateTime.UtcNow);
    }

    [Fact]
    public async Task Expired_claims_are_still_released_on_a_tick_that_skips_the_purge()
    {
        var w = await MakeAsync();
        await w.Events.TickAsync(default);
        var e = await OldEventAsync(w, days: 0);
        (e.State, e.LeaseUntil) = ("in_progress", DateTime.UtcNow.AddMinutes(-1));
        await w.Db.SaveChangesAsync();

        await w.Events.TickAsync(default);

        e.State.Should().Be("pending");
        e.LeaseUntil.Should().BeNull();
    }

    [Fact]
    public async Task A_failed_purge_is_retried_on_the_next_tick()
    {
        var w = await MakeAsync();
        var e = await OldEventAsync(w);
        w.Db.FailStaleSave = true;

        await w.Events.Invoking(s => s.TickAsync(default)).Should().ThrowAsync<InvalidOperationException>();
        await w.Events.TickAsync(default);

        e.Reply.Should().Be(AgentEventService.Purged);
    }

    [Fact]
    public async Task Without_the_throttle_every_tick_purges()
    {
        var w = await MakeAsync(withThrottle: false);
        await OldEventAsync(w);
        await w.Events.TickAsync(default);
        var late = await OldEventAsync(w);
        await w.Events.TickAsync(default);
        late.Reply.Should().Be(AgentEventService.Purged);
    }
}
