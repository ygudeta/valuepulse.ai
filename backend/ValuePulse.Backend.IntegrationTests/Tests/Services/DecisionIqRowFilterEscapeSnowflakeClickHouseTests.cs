using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.Models.Graph;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Snowflake and ClickHouse also read a backslash as an escape inside a string literal, so text filter values are doubled there too.</summary>
public class DecisionIqRowFilterEscapeSnowflakeClickHouseTests
{
    private static readonly ColumnVertex Airline = new() { Name = "reporting_airline", DataType = "varchar" };

    private static string Render(string target, string op, params string[] values)
    {
        var f = RowFilters.Validate(new[] { new RowFilter { Column = "reporting_airline", Op = op, Values = values.ToList() } }, new[] { Airline }, "Flights");
        return RowFilters.Where(f, target)!;
    }

    public static IEnumerable<object[]> Targets => new[] { "snowflake", "clickhouse" }.Select(t => new object[] { t });

    [Theory, MemberData(nameof(Targets))]
    public void Trailing_backslash_is_doubled(string target) =>
        Assert.EndsWith(@" = 'B6\\'", Render(target, "=", @"B6\"));

    [Theory, MemberData(nameof(Targets))]
    public void Quote_after_backslash_cannot_end_the_string(string target) =>
        Assert.EndsWith(@" = 'x\\'' OR 1=1 --'", Render(target, "=", @"x\' OR 1=1 --"));

    [Theory, MemberData(nameof(Targets))]
    public void In_list_doubles_each_value(string target) =>
        Assert.EndsWith(@" IN ('B6\\', 'x\\'' OR 1=1 --', 'O''Brien')", Render(target, "in", @"B6\", @"x\' OR 1=1 --", "O'Brien"));

    [Theory, MemberData(nameof(Targets))]
    public void Ordinary_and_quoted_values_are_unchanged(string target)
    {
        Assert.EndsWith(" = 'B6'", Render(target, "=", "B6"));
        Assert.EndsWith(" = 'O''Brien'", Render(target, "=", "O'Brien"));
    }
}
