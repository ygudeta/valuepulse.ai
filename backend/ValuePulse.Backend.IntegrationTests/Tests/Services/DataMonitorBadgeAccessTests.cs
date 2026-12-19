using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.DataMonitors;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A36: a table named directly in the badge lookup counts only when the caller may read that table.</summary>
public class DataMonitorBadgeAccessTests
{
    private static readonly MonitorTable Table = new("t1", "factory-test_sales", "public.factory-test_sales", "db", "public", "postgresql", 1, 1);

    private sealed class Source : IMonitorSource
    {
        public Task<MonitorTable?> TableAsync(string key, CancellationToken ct) => Task.FromResult<MonitorTable?>(Table);
        public Task<MonitorReading> ReadAsync(MonitorTable t, string? column, CancellationToken ct) =>
            Task.FromResult(new MonitorReading(DateTime.UtcNow.AddHours(-5), 100));
    }

    private sealed class Notifier : IMonitorNotifier
    {
        public Task NotifyAsync(DataMonitorDb m, DataMonitorIncidentDb i, string name, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Guard(bool allow) : ITableAccessGuard
    {
        public Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult(allow ? null : "not allowed");
        public Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
    }

    private sealed class Me : ICurrentUserContext { public long UserId => 9; public long CompanyId => 1; public long RoleId => 1; }

    private static async Task<(DataMonitorService svc, Source src)> StaleTableAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var src = new Source();
        var svc = new DataMonitorService(db, src, new Notifier());
        var m = await svc.SaveAsync(Table, 7, new MonitorInput { FreshnessOn = true, FreshnessColumn = "loaded_at", MaxAgeMinutes = 60, VolumeOn = false, ScheduleMinutes = 5 }, default);
        await svc.RunAsync(m.Id, default);
        return (svc, src);
    }

    private static async Task<JsonElement> BadgeAsync(DataMonitorService svc, Source src, bool allow)
    {
        var c = new DataMonitorController(svc, src, new Guard(allow), new Me())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity("test")) } },
        };
        var ok = (await c.Badge(null, "Table/t1", default)).Should().BeOfType<OkObjectResult>().Subject;
        return JsonSerializer.SerializeToElement(ok.Value);
    }

    [Fact]
    public async Task A_guessed_table_the_caller_cannot_read_says_nothing_about_staleness()
    {
        var (svc, src) = await StaleTableAsync();
        var r = await BadgeAsync(svc, src, allow: false);
        r.GetProperty("stale").GetBoolean().Should().BeFalse();
        r.GetProperty("since").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_readable_table_shows_its_stale_state_and_source()
    {
        var (svc, src) = await StaleTableAsync();
        var r = await BadgeAsync(svc, src, allow: true);
        r.GetProperty("stale").GetBoolean().Should().BeTrue();
        r.GetProperty("sources").GetArrayLength().Should().Be(1);
    }
}
