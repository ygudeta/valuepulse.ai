using ValuePulse.Backend.Services;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI;

namespace GroundTests;

public class FilterRangeTests
{
    const string Template =
        "SELECT * FROM `industry`.`airlines`.`flights` f WHERE ({{FLIGHT_DATE_ACTIVE}} = 0 OR f.`flight_date` IN ({{FLIGHT_DATE_VALUES}})) " +
        "AND ({{STATUS_ACTIVE}} = 0 OR f.`status` IN ({{STATUS_VALUES}}))";

    static Dictionary<string, List<string>> F(params (string k, string[] v)[] xs) => xs.ToDictionary(x => x.k, x => x.v.ToList());

    [Fact]
    public void Date_range_becomes_between_covering_the_whole_last_day()
    {
        var sql = TokenReplacementHelper.HydrateTokens(Template, F(("FLIGHT_DATE", new[] { ">=2026-01-01", "<=2026-03-31" })));
        Assert.Contains("(1 = 0 OR f.`flight_date` BETWEEN '2026-01-01' AND '2026-03-31 23:59:59')", sql);
        Assert.Contains("(0 = 0 OR f.`status` IN (NULL /*inactive*/))", sql);
        Assert.DoesNotContain("{{", sql);
    }

    [Fact]
    public void Open_ended_range_uses_far_bound()
    {
        var sql = TokenReplacementHelper.HydrateTokens(Template, F(("FLIGHT_DATE", new[] { ">=2026-02-01" })));
        Assert.Contains("BETWEEN '2026-02-01' AND '9999-12-31 23:59:59'", sql);
    }

    [Fact]
    public void Range_combines_with_list_filter()
    {
        var sql = TokenReplacementHelper.HydrateTokens(Template, F(("FLIGHT_DATE", new[] { "<=2025-12-31" }), ("STATUS", new[] { "Delayed", "Cancelled" })));
        Assert.Contains("BETWEEN '0001-01-01' AND '2025-12-31 23:59:59'", sql);
        Assert.Contains("(1 = 0 OR f.`status` IN ('Delayed', 'Cancelled'))", sql);
    }

    [Theory]
    [InlineData(">=2026-01-01' OR 1=1 --")]
    [InlineData(">=yesterday")]
    public void Injection_or_junk_bounds_are_not_a_range(string bad)
    {
        Assert.False(TokenReplacementHelper.TryReadRange(new() { bad }, out _, out _));
        // falls back to the quoted list path, which escapes quotes
        var sql = TokenReplacementHelper.HydrateTokens(Template, F(("FLIGHT_DATE", new[] { bad })));
        Assert.Contains("IN ('" + bad.Replace("'", "''") + "')", sql);
    }

    [Fact]
    public void Template_without_in_list_ignores_the_range_safely()
    {
        var sql = TokenReplacementHelper.HydrateTokens("SELECT 1 WHERE ({{D_ACTIVE}} = 0 OR d >= {{D_VALUES}})", F(("D", new[] { ">=2026-01-01" })));
        Assert.Equal("SELECT 1 WHERE (0 = 0 OR d >= NULL /*inactive*/)", sql);
    }

    [Fact]
    public void Number_range()
    {
        var sql = TokenReplacementHelper.HydrateTokens("WHERE ({{D_ACTIVE}} = 0 OR delay IN ({{D_VALUES}}))", F(("D", new[] { ">=15", "<=60" })));
        Assert.Equal("WHERE (1 = 0 OR delay BETWEEN 15 AND 60)", sql);
    }

    [Theory]
    [InlineData(new[] { "2024-01-01", "2024-01-02" }, "", true)]
    [InlineData(new[] { "2024-01-01 00:00:00", "2024-01-02T00:00:00" }, "", true)]
    [InlineData(new[] { "2024-01", "2024-02" }, "", false)]
    [InlineData(new[] { "ATL", "JFK" }, "", false)]
    [InlineData(new string[0], "timestamp", true)]
    [InlineData(new string[0], "string", false)]
    public void Date_filter_detection(string[] values, string type, bool expected)
    {
        var f = new GlobalFilterDefinition { Id = "x", SemanticTarget = new SemanticTarget { DataType = type } };
        Assert.Equal(expected, FilterHydrationService.IsDateFilter(f, values.ToList()));
    }
}
