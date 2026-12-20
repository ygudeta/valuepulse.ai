using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.DataMonitors;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class DataMonitorTests
{
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class FakeSource : IMonitorSource
    {
        public DateTime? Newest; public long? Rows = 100; public bool Fail;
        public List<(string? Column, string? Sql)> Reads = new();
        public Task<MonitorTable?> TableAsync(string key, CancellationToken ct) => Task.FromResult<MonitorTable?>(Table);
        public Task<MonitorReading> ReadAsync(MonitorTable t, string? column, CancellationToken ct)
        {
            Reads.Add((column, DataMonitorRules.CheckSql(t, column)));
            if (Fail) throw new InvalidOperationException("password=secret host=db.internal");
            return Task.FromResult(new MonitorReading(Newest, Rows));
        }
    }

    private sealed class FakeNotifier : IMonitorNotifier
    {
        public List<(long Incident, int Notice)> Sent = new();
        public Task NotifyAsync(DataMonitorDb m, DataMonitorIncidentDb i, string name, CancellationToken ct) { Sent.Add((i.Id, i.Notices)); return Task.CompletedTask; }
    }

    private static readonly MonitorTable Table = new("t1", "factory-test_sales", "public.factory-test_sales", "db", "public", "postgresql", 1, 1);

    private static (DataMonitorService svc, AppDbContext db, FakeSource src, FakeNotifier note) Make()
    {
        var db = Db(); var src = new FakeSource(); var note = new FakeNotifier();
        return (new DataMonitorService(db, src, note), db, src, note);
    }

    private static MonitorInput Fresh(int maxAge = 60) => new() { FreshnessOn = true, FreshnessColumn = "loaded_at", MaxAgeMinutes = maxAge, VolumeOn = false, ScheduleMinutes = 5 };

    [Fact] // A3
    public async Task A_check_runs_exactly_one_aggregate_and_stores_numbers_only()
    {
        var (svc, db, src, _) = Make();
        src.Newest = DateTime.UtcNow.AddMinutes(-5);
        var m = await svc.SaveAsync(Table, 7, Fresh(), default);
        await svc.RunAsync(m.Id, default);
        src.Reads.Should().ContainSingle();
        src.Reads[0].Sql.Should().Be("SELECT EXTRACT(EPOCH FROM MAX(\"loaded_at\")) AS newest, COUNT(*) AS rows_total FROM \"public\".\"factory-test_sales\"");
        var c = db.DataMonitorChecks.Single();
        c.RowCount.Should().Be(100);
        c.Error.Should().BeNull();
    }

    [Theory] // A3: no other SQL, whatever the platform
    [InlineData("bigquery")]
    [InlineData("snowflake")]
    public void Metadata_checks_read_metadata_only(string platform)
    {
        var sql = DataMonitorRules.CheckSql(Table with { Platform = platform }, null)!;
        sql.Should().StartWith("SELECT").And.Contain(platform == "bigquery" ? "__TABLES__" : "INFORMATION_SCHEMA.TABLES").And.NotContain("COUNT(");
    }

    [Fact]
    public void A_table_name_cannot_break_out_of_its_quotes()
    {
        var sql = DataMonitorRules.CheckSql(Table with { Name = "x\"; DROP TABLE y; --" }, "c")!;
        // the quote is dropped, so the whole name stays inside one quoted identifier
        sql.Should().EndWith("FROM \"public\".\"x; DROP TABLE y; --\"");
        DataMonitorRules.CheckSql(Table with { Platform = "snowflake", Name = "a'b" }, null)!.Should().Contain("'a''b'");
    }

    [Fact]
    public void The_newest_timestamp_is_read_as_utc_seconds_whatever_the_server_time_zone()
    {
        var expected = new DateTime(2025, 12, 19, 14, 3, 20, 500, DateTimeKind.Utc); // 1766153000 s after 1970-01-01 UTC
        DataMonitorSource.Time("1766153000.5")!.Value.Should().Be(expected);
        DataMonitorSource.Time("1.7661530005E+9")!.Value.Should().Be(expected);
        DataMonitorSource.Time(null).Should().BeNull();
        DataMonitorSource.Count("360").Should().Be(360);
    }

    [Fact] // A2
    public void Only_bigquery_and_snowflake_show_a_cost()
    {
        DataMonitorRules.Cost("postgresql", 60, true).Should().BeNull();
        var bq = DataMonitorRules.Cost("bigquery", 60, false)!;
        (bq.ChecksPerDay, bq.PerDay).Should().Be((24, 240.0));
        DataMonitorRules.Cost("snowflake", 15, false)!.ChecksPerDay.Should().Be(96);
    }

    [Fact]
    public async Task Metadata_freshness_is_refused_where_the_platform_has_none()
    {
        var (svc, _, _, _) = Make();
        var act = () => svc.SaveAsync(Table, 7, new MonitorInput { FreshnessOn = true, FreshnessColumn = null }, default);
        (await act.Should().ThrowAsync<MonitorException>()).Which.Message.Should().Contain("metadata isn't available");
    }

    [Fact] // A15, A6: one open incident, repeats fold in, one notice
    public async Task Repeated_breaches_make_one_incident_and_one_notice()
    {
        var (svc, db, src, note) = Make();
        src.Newest = DateTime.UtcNow.AddHours(-5);
        var m = await svc.SaveAsync(Table, 7, Fresh(), default);
        for (var n = 0; n < 4; n++) await svc.RunAsync(m.Id, default);
        var i = db.DataMonitorIncidents.Single();
        (i.Status, i.Kind, i.Breaches).Should().Be(("Open", "freshness", 4));
        note.Sent.Should().HaveCount(1);
    }

    [Fact] // A15, A7: closes on recovery and a new breach is a new incident
    public async Task Recovery_closes_the_incident_and_a_later_breach_opens_a_new_one()
    {
        var (svc, db, src, note) = Make();
        src.Newest = DateTime.UtcNow.AddHours(-5);
        var m = await svc.SaveAsync(Table, 7, Fresh(), default);
        await svc.RunAsync(m.Id, default);
        src.Newest = DateTime.UtcNow;
        await svc.RunAsync(m.Id, default);
        db.DataMonitorIncidents.Single().Status.Should().Be("Closed");
        (await svc.StaleAsync(1, new[] { "t1" }, default)).Should().BeEmpty();
        src.Newest = DateTime.UtcNow.AddHours(-9);
        await svc.RunAsync(m.Id, default);
        db.DataMonitorIncidents.Should().HaveCount(2);
        note.Sent.Should().HaveCount(2);
    }

    [Fact] // A8
    public async Task Row_count_outside_fixed_bounds_opens_a_volume_incident_and_closes_when_back()
    {
        var (svc, db, src, _) = Make();
        src.Newest = DateTime.UtcNow;
        var m = await svc.SaveAsync(Table, 7, new MonitorInput { FreshnessOn = false, VolumeOn = true, VolumeMode = "fixed", MinRows = 50, MaxRows = 200 }, default);
        src.Rows = 10; await svc.RunAsync(m.Id, default);
        src.Rows = 5; await svc.RunAsync(m.Id, default);
        db.DataMonitorIncidents.Single().Should().Match<DataMonitorIncidentDb>(i => i.Kind == "volume" && i.Status == "Open" && i.Breaches == 2);
        (await svc.StaleAsync(1, new[] { "t1" }, default)).Should().BeEmpty(); // a volume breach is not "out of date"
        src.Rows = 120; await svc.RunAsync(m.Id, default);
        db.DataMonitorIncidents.Single().Status.Should().Be("Closed");
    }

    [Fact] // A11, A15
    public async Task Snooze_stops_notices_until_it_ends_then_notifies_again_and_the_badge_stays()
    {
        var (svc, db, src, note) = Make();
        src.Newest = DateTime.UtcNow.AddHours(-5);
        var m = await svc.SaveAsync(Table, 7, Fresh(), default);
        await svc.RunAsync(m.Id, default);
        var inc = db.DataMonitorIncidents.Single();
        await svc.SnoozeAsync(1, inc.TableKey, inc.Id, 4, default);
        await svc.RunAsync(m.Id, default);
        note.Sent.Should().HaveCount(1);
        (await svc.StaleAsync(1, new[] { "t1" }, default)).Should().ContainSingle();
        inc.SnoozedUntil = DateTime.UtcNow.AddMinutes(-1); await db.SaveChangesAsync();
        await svc.RunAsync(m.Id, default);
        note.Sent.Should().HaveCount(2);
        note.Sent[1].Notice.Should().Be(2);
        await svc.RunAsync(m.Id, default);
        note.Sent.Should().HaveCount(2);
        var bad = () => svc.SnoozeAsync(1, inc.TableKey, inc.Id, 3, default);
        await bad.Should().ThrowAsync<MonitorException>();
    }

    [Fact] // A13: rights on one table never snooze another table's incident
    public async Task Snooze_of_another_tables_incident_is_not_found_and_changes_nothing()
    {
        var (svc, db, src, note) = Make();
        src.Newest = DateTime.UtcNow.AddHours(-5);
        var m = await svc.SaveAsync(Table, 7, Fresh(), default);
        await svc.RunAsync(m.Id, default);
        var inc = db.DataMonitorIncidents.Single();
        (await svc.SnoozeAsync(1, inc.TableKey + "-other", inc.Id, 4, default)).Should().BeNull();
        (await svc.SnoozeAsync(2, inc.TableKey, inc.Id, 4, default)).Should().BeNull();
        db.DataMonitorIncidents.Single().SnoozedUntil.Should().BeNull();
    }

    [Fact]
    public async Task A_failed_read_records_a_plain_message_and_leaves_incidents_alone()
    {
        var (svc, db, src, note) = Make();
        src.Newest = DateTime.UtcNow.AddHours(-5);
        var m = await svc.SaveAsync(Table, 7, Fresh(), default);
        await svc.RunAsync(m.Id, default);
        src.Fail = true;
        var c = await svc.RunAsync(m.Id, default);
        c.Error.Should().NotContain("secret").And.NotContain("internal");
        db.DataMonitorIncidents.Single().Status.Should().Be("Open");
        note.Sent.Should().HaveCount(1);
    }

    [Fact]
    public void Learned_bounds_need_five_checks_then_follow_the_history()
    {
        DataMonitorRules.LearnedBounds(new long[] { 100, 100, 100, 100 }).Should().BeNull();
        var b = DataMonitorRules.LearnedBounds(new long[] { 100, 100, 100, 100, 100 })!.Value;
        (b.Low, b.High).Should().Be((90, 110));
    }

    [Fact]
    public async Task Disabling_closes_open_incidents()
    {
        var (svc, db, src, _) = Make();
        src.Newest = DateTime.UtcNow.AddHours(-5);
        var m = await svc.SaveAsync(Table, 7, Fresh(), default);
        await svc.RunAsync(m.Id, default);
        await svc.DisableAsync(1, "t1", default);
        db.DataMonitorIncidents.Single().Status.Should().Be("Closed");
    }
}
