using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
using ValuePulse.Backend.Models.Graph.DataQuality;
public class DriftTests
{
    static QualityReportVertex R(int daysAgo, long rows, double stored, double median, List<ReportDrift>? drift = null, string? extraValue = null) => new()
    {
        CreatedAt = DateTime.UtcNow.AddDays(-daysAgo), Status = "completed", Volume = new() { Rows = rows }, Drift = drift ?? new(),
        Columns = new()
        {
            new() { Name = "status", Kind = "category", BlankPct = 0, Values = new List<ReportValueShare> { new() { Value = "active", Pct = 100 - stored - 10 - (extraValue != null ? 3 : 0) }, new() { Value = "maintenance", Pct = 10 }, new() { Value = "stored", Pct = stored } }.Concat(extraValue != null ? new[] { new ReportValueShare { Value = extraValue, Pct = 3 } } : Array.Empty<ReportValueShare>()).ToList() },
            new() { Name = "capacity", Kind = "measure", Unit = "seats", Quantiles = new double?[] { 110, 178, median, 238, 296 } },
        },
    };
    static List<ReportDrift> Run(QualityReportVertex now, QualityReportVertex? last, List<QualityReportVertex> baseline)
    {
        var m = typeof(ValuePulse.Backend.API.Service.Jobs.QualityJobService).GetMethod("Drift", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        return (List<ReportDrift>)m.Invoke(null, new object?[] { now, last, baseline, "@daily" })!;
    }

    [Fact]
    public void Stable_Is_Quiet()
    {
        var baseline = Enumerable.Range(1, 10).Select(i => R(i, 200, 4, 199)).ToList();
        var d = Run(R(0, 202, 4.2, 199), baseline[0], baseline);
        Assert.DoesNotContain(d, x => x.Level is "drifted" or "shifting");
    }

    [Fact]
    public void Sudden_Mix_And_Volume_Break_Flag_At_Once()
    {
        var baseline = Enumerable.Range(1, 10).Select(i => R(i, 200, 4, 199)).ToList();
        var d = Run(R(0, 120, 30, 199), baseline[0], baseline);
        Assert.Contains(d, x => x.Kind == "mix" && x.Against == "last" && x.Level == "drifted");
        Assert.Contains(d, x => x.Kind == "volume" && x.Text.Contains("fell"));
    }

    [Fact]
    public void Slow_Creep_Needs_Two_Reports_Then_Flags()
    {
        // stored creeps 4 → 11 over the month: each step small against the last report
        var baseline = Enumerable.Range(1, 10).Select(i => R(i, 200, 4, 199)).ToList();
        var first = Run(R(0, 200, 11, 199), R(1, 200, 10, 199), baseline);
        Assert.Contains(first, x => x.Kind == "mix" && x.Against == "baseline" && x.Level == "watch");
        var persisted = Run(R(0, 200, 11.5, 199), R(1, 200, 11, 199, first), baseline);
        Assert.Contains(persisted, x => x.Kind == "mix" && x.Against == "baseline" && x.Level is "shifting" or "drifted");
    }

    [Fact]
    public void New_Value_And_Median_Shift()
    {
        var baseline = Enumerable.Range(1, 10).Select(i => R(i, 200, 4, 199)).ToList();
        var d = Run(R(0, 200, 4, 270, extraValue: "retired"), baseline[0], baseline);
        Assert.Contains(d, x => x.Kind == "values" && x.Text.Contains("retired"));
        Assert.Contains(d, x => x.Kind == "shape" && x.Against == "baseline" && x.Level == "drifted");
    }
}
