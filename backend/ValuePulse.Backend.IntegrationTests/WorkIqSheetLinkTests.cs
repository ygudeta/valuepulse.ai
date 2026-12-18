using System.Reflection;
using Apache.Arrow;
using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests;

/// <summary>Spreadsheets linked to warehouse queries: schedule maths, cell conversion and the stored-link bookkeeping.</summary>
public sealed class WorkIqSheetLinkTests
{
    private static readonly DateTime T = new(2026, 12, 18, 10, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Hourly_and_daily_schedules_run_one_period_later()
    {
        Assert.Equal(T.AddHours(1), SheetLinkService.NextRun("hourly", T));
        Assert.Equal(T.AddDays(1), SheetLinkService.NextRun("daily", T));
    }

    [Theory]
    [InlineData("off")]
    [InlineData("")]
    [InlineData("weekly")]
    public void No_other_schedule_has_a_next_run(string kind) => Assert.Null(SheetLinkService.NextRun(kind, T));

    [Fact]
    public void An_exception_carries_the_http_status_and_a_plain_message()
    {
        var e = new SheetLinkException(403, "You don't have access to this table.");
        Assert.Equal(403, e.Status);
        Assert.Equal("You don't have access to this table.", e.Message);
    }

    private static object? Cell(IArrowArray a, int i) =>
        typeof(SheetLinkService).GetMethod("Cell", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { a, i });

    [Fact]
    public void Arrow_values_become_plain_cells_and_nulls_stay_empty()
    {
        var ints = new Int64Array.Builder().Append(42).AppendNull().Build();
        Assert.Equal(42L, Cell(ints, 0));
        Assert.Null(Cell(ints, 1));

        var text = new StringArray.Builder().Append("North").Build();
        Assert.Equal("North", Cell(text, 0));

        var dbl = new DoubleArray.Builder().Append(3333.5).Build();
        Assert.Equal(3333.5, Cell(dbl, 0));

        var day = new Date32Array.Builder().Append(new DateTime(2026, 12, 18)).Build();
        Assert.Equal("2026-12-18", Cell(day, 0));

        var flag = new BooleanArray.Builder().Append(true).Build();
        Assert.Equal(true, Cell(flag, 0));
    }

    [Fact]
    public void Applying_a_run_bumps_the_version_and_records_who_and_how()
    {
        var l = new SheetLinkDoc { Version = 2, Rows = 360 };
        typeof(SheetLinkService).GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object?[] { l, 100, 365L, true, T, 15L, "Ana Analyst", "person" });
        Assert.Equal(3, l.Version);
        Assert.Equal(100, l.Rows);
        Assert.Equal(365L, l.TotalRows);
        Assert.True(l.Capped); // a cut is never silent: the banner reads "Showing 100 of 365"
        Assert.Equal("Ana Analyst", l.LastRefreshBy);
        Assert.Equal("person", l.LastOrigin);
        Assert.Equal(T, l.LastRefreshAt);
    }
}
