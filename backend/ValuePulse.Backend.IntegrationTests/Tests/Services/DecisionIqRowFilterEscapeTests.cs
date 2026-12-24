using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.Models.Graph;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A text filter value is only ever a value: backslashes are doubled where the dialect treats them as an escape.</summary>
public class DecisionIqRowFilterEscapeTests
{
    private static readonly ColumnVertex Airline = new() { Name = "reporting_airline", DataType = "varchar" };

    private static string Render(string target, string op, params string[] values)
    {
        var f = RowFilters.Validate(new[] { new RowFilter { Column = "reporting_airline", Op = op, Values = values.ToList() } }, new[] { Airline }, "Flights");
        return RowFilters.Where(f, target)!;
    }

    public static IEnumerable<object[]> BackslashTargets => new[] { "mysql", "databricks", "spark", "bigquery" }.Select(t => new object[] { t });
    public static IEnumerable<object[]> PlainTargets => new[] { "postgres", "sqlserver", "trino", "duckdb" }.Select(t => new object[] { t });

    [Theory, MemberData(nameof(BackslashTargets))]
    public void Trailing_backslash_is_doubled(string target) =>
        Assert.EndsWith(@" = 'B6\\'", Render(target, "=", @"B6\"));

    [Theory, MemberData(nameof(BackslashTargets))]
    public void Quote_after_backslash_cannot_end_the_string(string target) =>
        Assert.EndsWith(@" = 'x\\'' OR 1=1 --'", Render(target, "=", @"x\' OR 1=1 --"));

    [Theory, MemberData(nameof(BackslashTargets))]
    public void In_list_doubles_each_value(string target) =>
        Assert.EndsWith(@" IN ('B6\\', 'x\\'' OR 1=1 --', 'O''Brien')", Render(target, "in", @"B6\", @"x\' OR 1=1 --", "O'Brien"));

    [Theory, MemberData(nameof(PlainTargets))]
    public void Other_dialects_are_unchanged(string target)
    {
        Assert.EndsWith(@" = 'B6\'", Render(target, "=", @"B6\"));
        Assert.EndsWith(@" = 'x\'' OR 1=1 --'", Render(target, "=", @"x\' OR 1=1 --"));
    }

    [Theory, MemberData(nameof(BackslashTargets))]
    public void Ordinary_and_quoted_values_are_unchanged(string target)
    {
        Assert.EndsWith(" = 'B6'", Render(target, "=", "B6"));
        Assert.EndsWith(" = 'O''Brien'", Render(target, "=", "O'Brien"));
    }
}
