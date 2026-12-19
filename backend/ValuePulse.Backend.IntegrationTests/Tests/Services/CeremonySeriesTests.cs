using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>An every-weekday ceremony goes on when one day is cancelled or missed, until the organiser stops it.</summary>
public class CeremonySeriesTests
{
    private const long Company = 1, Owner = 2, Member = 3, Atlas = 10;

    private sealed class Rig
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly CeremonyService Ceremonies;
        public readonly CollabService Calendar;
        private readonly Guid _channel = Guid.NewGuid();

        public Rig()
        {
            var audit = new AccessEventLog(Db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
            var services = new ServiceCollection()
                .AddSingleton(new CollabAgentService(Db, null!, audit, null!, NullLogger<CollabAgentService>.Instance))
                .BuildServiceProvider();
            Ceremonies = new CeremonyService(Db, audit, services, new CeremonyAgentMemory(Db), NullLogger<CeremonyService>.Instance);
            Calendar = new CollabService(Db, new ConfigurationBuilder().Build(), null!, NullLogger<CollabService>.Instance, services);
            Db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Agent · Team", Status = "active", Note = "", Scopes = new() { ["collabiq"] = new() { "collabAccess" } } });
            Db.Users.AddRange(
                new UserDB { Id = Owner, CompanyId = Company, Name = "Owner Person", Email = "u2@acme.test", Kind = "user", Status = "active", RoleId = 1 },
                new UserDB { Id = Member, CompanyId = Company, Name = "Other Person", Email = "u3@acme.test", Kind = "user", Status = "active", RoleId = 1 },
                new UserDB { Id = Atlas, CompanyId = Company, Name = "Atlas · Manager (AI agent)", Email = "u10@acme.test", Kind = "service", Status = "active", RoleId = 1 });
            Db.CollabChannels.Add(new CollabChannelDb { Id = _channel, CompanyId = Company, Kind = "channel", Name = "factory-test-all", CreatedBy = Owner });
            Db.SaveChanges();
        }

        public async Task<long> Schedule(DateTime at, bool weekdays = true) =>
            JsonSerializer.SerializeToElement(await Ceremonies.ScheduleAsync(Company, Owner,
                new CeremonyInput("standup", "factory-test stand-up", _channel, at, weekdays, new() { Atlas }, null, null, null), default)).GetProperty("id").GetInt64();

        public async Task Cancel(long ceremony) => await Calendar.CancelAsync(Company, Owner, (await Row(ceremony)).MeetingId, default);

        public async Task<CeremonyDb> Row(long id) => await Db.CollabCeremonies.AsNoTracking().FirstAsync(c => c.Id == id);

        public async Task<List<CeremonyDb>> Others(long id) => await Db.CollabCeremonies.AsNoTracking().Where(c => c.Id != id).ToListAsync();
    }

    private static void ShouldBeTheNextWeekday(CeremonyDb next, DateTime slot)
    {
        next.Status.Should().Be("scheduled");
        next.Weekdays.Should().BeTrue();
        next.StartsAt.Should().BeAfter(DateTime.UtcNow);
        next.StartsAt.TimeOfDay.Should().Be(slot.TimeOfDay);
        next.StartsAt.DayOfWeek.Should().NotBe(DayOfWeek.Saturday).And.NotBe(DayOfWeek.Sunday);
    }

    [Fact]
    public async Task Cancelling_one_day_does_not_end_the_series()
    {
        var rig = new Rig();
        var slot = DateTime.UtcNow.AddSeconds(-5);
        var id = await rig.Schedule(slot);
        await rig.Cancel(id);

        await rig.Ceremonies.StartDueAsync(default);
        await rig.Ceremonies.StartDueAsync(default);

        var cancelled = await rig.Row(id);
        cancelled.Status.Should().Be("missed");
        cancelled.StartedAt.Should().BeNull();
        cancelled.State.Messages.Should().BeEmpty();
        ShouldBeTheNextWeekday((await rig.Others(id)).Should().ContainSingle().Subject, slot);
    }

    [Fact]
    public async Task A_day_missed_by_more_than_a_day_is_skipped_and_the_series_goes_on()
    {
        var rig = new Rig();
        var slot = DateTime.UtcNow.AddDays(-3);
        var id = await rig.Schedule(slot);

        await rig.Ceremonies.StartDueAsync(default);
        await rig.Ceremonies.StartDueAsync(default);

        (await rig.Row(id)).Status.Should().Be("missed");
        (await rig.Row(id)).State.Messages.Should().BeEmpty();
        ShouldBeTheNextWeekday((await rig.Others(id)).Should().ContainSingle().Subject, slot);
    }

    [Fact]
    public async Task A_cancelled_one_off_ceremony_is_left_alone()
    {
        var rig = new Rig();
        var id = await rig.Schedule(DateTime.UtcNow.AddSeconds(-5), weekdays: false);
        await rig.Cancel(id);

        await rig.Ceremonies.StartDueAsync(default);

        (await rig.Row(id)).Status.Should().Be("scheduled");
        (await rig.Others(id)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_organiser_can_stop_the_series()
    {
        var rig = new Rig();
        var id = await rig.Schedule(DateTime.UtcNow.AddSeconds(-5));
        await rig.Cancel(id);

        await rig.Ceremonies.StopRepeatingAsync(Company, Owner, id, default);
        await rig.Ceremonies.StartDueAsync(default);

        (await rig.Row(id)).Weekdays.Should().BeFalse();
        (await rig.Others(id)).Should().BeEmpty();
        (await rig.Db.AccessEvents.CountAsync(e => e.Action == "ceremony.stop-repeating" && e.UserId == Owner)).Should().Be(1);
    }

    [Theory]
    [InlineData(Member)]
    [InlineData(Atlas)]
    public async Task Nobody_but_the_organiser_can_stop_the_series(long who)
    {
        var rig = new Rig();
        var id = await rig.Schedule(DateTime.UtcNow.AddHours(3));

        var stop = () => rig.Ceremonies.StopRepeatingAsync(Company, who, id, default);

        (await stop.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(403);
        (await rig.Row(id)).Weekdays.Should().BeTrue();
    }

    /// <summary>Tables and columns only: column types depend on a switch the running app sets for the whole process.</summary>
    [Fact]
    public void The_migration_snapshot_has_every_table_and_column_of_the_model()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=none", o => o.MigrationsAssembly("ValuePulse.Backend.API")).Options);
        static List<string> Columns(IReadOnlyModel model) =>
            model.GetEntityTypes().SelectMany(e => e.GetProperties().Select(p => $"{e.Name}.{p.Name}")).Order().ToList();

        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot!.Model;

        Columns(snapshot).Should().BeEquivalentTo(Columns(db.GetService<IDesignTimeModel>().Model),
            "the next migration would otherwise create what already exists");
    }
}
