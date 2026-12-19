using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A ceremony moved in the calendar runs when its event says.</summary>
public class CeremonyRescheduleTests
{
    private const long Company = 1, Owner = 2, Atlas = 10;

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
                new UserDB { Id = Atlas, CompanyId = Company, Name = "Atlas · Manager (AI agent)", Email = "u10@acme.test", Kind = "service", Status = "active", RoleId = 1 });
            Db.CollabChannels.Add(new CollabChannelDb { Id = _channel, CompanyId = Company, Kind = "channel", Name = "factory-test-all", CreatedBy = Owner });
            Db.SaveChanges();
        }

        public async Task<long> Schedule(DateTime at, bool weekdays = false) =>
            JsonSerializer.SerializeToElement(await Ceremonies.ScheduleAsync(Company, Owner,
                new CeremonyInput("standup", "factory-test stand-up", _channel, at, weekdays, new() { Atlas }, null, null, null), default)).GetProperty("id").GetInt64();

        public async Task Move(long ceremony, DateTime to)
        {
            var meeting = (await Row(ceremony)).MeetingId;
            await Calendar.UpdateAsync(Company, Owner, meeting, new CollabMeetingInput { StartsAt = to }, default);
        }

        public async Task<CeremonyDb> Row(long id) => await Db.CollabCeremonies.AsNoTracking().FirstAsync(c => c.Id == id);
    }

    private static DateTime Listed(object view, long id) => JsonSerializer.SerializeToElement(view).EnumerateArray()
        .Single(c => c.GetProperty("id").GetInt64() == id).GetProperty("startsAt").GetDateTime().ToUniversalTime();

    [Fact]
    public async Task A_ceremony_moved_later_does_not_start_at_the_old_time()
    {
        var rig = new Rig();
        var id = await rig.Schedule(DateTime.UtcNow.AddSeconds(-5));
        var later = DateTime.UtcNow.AddHours(3);
        await rig.Move(id, later);

        await rig.Ceremonies.StartDueAsync(default);

        (await rig.Row(id)).Status.Should().Be("scheduled");
        Listed(await rig.Ceremonies.ListAsync(Company, Owner, default), id).Should().Be(later);
        var page = JsonSerializer.SerializeToElement(await rig.Ceremonies.GetAsync(Company, Owner, id, default));
        page.GetProperty("startsAt").GetDateTime().ToUniversalTime().Should().Be(later);
    }

    [Fact]
    public async Task A_ceremony_moved_earlier_starts_at_the_new_time()
    {
        var rig = new Rig();
        var id = await rig.Schedule(DateTime.UtcNow.AddHours(3));
        await rig.Move(id, DateTime.UtcNow.AddSeconds(-5));

        await rig.Ceremonies.StartDueAsync(default);

        (await rig.Row(id)).Status.Should().Be("running");
    }

    [Fact]
    public async Task Moving_one_day_of_a_weekday_ceremony_leaves_the_following_days_at_their_time()
    {
        var rig = new Rig();
        var slot = DateTime.UtcNow.AddHours(3);
        var id = await rig.Schedule(slot, weekdays: true);
        await rig.Move(id, DateTime.UtcNow.AddMinutes(-2));
        await rig.Move(id, DateTime.UtcNow.AddSeconds(-5));

        await rig.Ceremonies.StartDueAsync(default);

        var next = await rig.Db.CollabCeremonies.AsNoTracking().SingleAsync(c => c.Id != id);
        next.StartsAt.TimeOfDay.Should().Be(slot.TimeOfDay);
        next.StartsAt.Should().BeAfter(slot);
    }
}
