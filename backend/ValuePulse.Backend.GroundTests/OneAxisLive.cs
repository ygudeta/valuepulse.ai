using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.Explorer;

namespace GroundTests;

/// <summary>Month x cabin x three % measures (the shape of the user's chart): what the chart directive plots. ONEAXIS_OUT.</summary>
public class OneAxisLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("ONEAXIS_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var tool = scope.ServiceProvider.GetRequiredService<VisualIntelligenceTool>();
        var cabins = new[] { "Delta_One", "Main_Cabin", "First", "Comfort_Plus", "Basic_Economy" };
        var months = new[] { "2024-02-01", "2024-04-01", "2024-09-01", "2024-11-01", "2025-01-01", "2025-08-01", "2025-10-01", "2025-12-01" };
        var rnd = new Random(1);
        var rows = months.SelectMany(mo => cabins.Select(c => new List<object> { mo, c, Math.Round(-rnd.NextDouble() * 0.4, 4), Math.Round(0.05 + rnd.NextDouble() * 0.2, 4), Math.Round(-rnd.NextDouble() * 0.4, 4) })).ToList();
        var q = new QueryModel
        {
            Success = true, Title = "Below-trend months by cabin", ExecutedSql = "select 1",
            Output = new OutputModel
            {
                Columns = new ColumnDataModel { Data = new() {
                    new() { Name = "booking_month", Type = "date", Kind = "Time" },
                    new() { Name = "cabin_class", Type = "string", Kind = "Dimension" },
                    new() { Name = "pct_deviation_from_trend", Type = "double", Kind = "Metric", Format = "Percent" },
                    new() { Name = "share_of_month_revenue", Type = "double", Kind = "Metric", Format = "Percent" },
                    new() { Name = "pct_deviation_bookings", Type = "double", Kind = "Metric", Format = "Percent" } } },
                Rows = new RowDataModel { Data = rows, Total = rows.Count.ToString() },
            },
        };
        var question = "Which months are below trend, and which cabins drive the shortfall?";
        var ctx = await tool.AnalyzeAndMapDataForSqlExecutionAsync(q, question);
        var d = ctx.Directive;
        var log = new List<string> { $"AI choice: type={d.ChartType} x={d.AxisMapping?.XAxisColumn} y=[{string.Join(",", d.AxisMapping?.YAxisColumns ?? new())}] series={d.AxisMapping?.SeriesColumn} plotOnly=[{string.Join(",", d.PlotOnly ?? new())}]" };
        // the user's case: bars with all three measures and no series column
        var bar = new Valuepulse.Backend.Agents.Agents.Dashboard.VisualDirective
        {
            ChartType = "bar",
            AxisMapping = new() { XAxisColumn = "booking_month", YAxisColumns = new() { "pct_deviation_from_trend", "share_of_month_revenue", "pct_deviation_bookings" } },
        };
        var profile = tool.BuildDataPhysicsProfile(q);
        typeof(VisualIntelligenceTool).GetMethod("OneAxis", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { bar, profile, question });
        log.Add($"bar case: type={bar.ChartType} y=[{string.Join(",", bar.AxisMapping.YAxisColumns)}] series={bar.AxisMapping.SeriesColumn} plotOnly=[{string.Join(",", bar.PlotOnly ?? new())}]");
        File.WriteAllLines(outPath, log);
    }
}
