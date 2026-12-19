using ValuePulse.Backend.API.Services.Mcp;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class McpRankingWidgetsTests
{
    private const string Ranking = "SELECT airport_name, daily_flights, COUNT(*) AS rank_value FROM flights GROUP BY airport_name, daily_flights ORDER BY rank_value DESC";

    [Fact]
    public void Chart_and_table_show_the_same_label_and_a_measure_named_after_the_ranking()
    {
        var widgets = McpBuildInputs.RankingWidgets(Ranking, "airport_name", "Delayed flights");

        Assert.Equal(new[] { "bar", "table" }, widgets.Select(w => w.ChartType));
        Assert.Equal(widgets[0].Sql, widgets[1].Sql);
        Assert.StartsWith("SELECT \"airport_name\", rank_value AS \"delayed_flights\" FROM (", widgets[0].Sql);
        Assert.Equal("airport_name", widgets[0].X);
        Assert.Equal(new[] { "delayed_flights" }, widgets[0].Y);
        Assert.Equal("Delayed flights (table)", widgets[1].Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2024 delays")]
    [InlineData("Airport name")]
    public void A_title_that_cannot_name_a_column_keeps_rank_value(string title)
    {
        var widgets = McpBuildInputs.RankingWidgets(Ranking, "airport_name", title);

        Assert.Equal(new[] { "rank_value" }, widgets[0].Y);
    }

    [Fact]
    public void A_title_cannot_break_out_of_the_quoted_column_name()
    {
        var widgets = McpBuildInputs.RankingWidgets(Ranking, "airport_name", "Delays\" FROM secrets --");

        Assert.Equal(new[] { "delays_from_secrets" }, widgets[0].Y);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("name; DROP TABLE flights")]
    public void Without_a_safe_label_column_the_ranking_query_is_shown_as_a_table(string? labelColumn)
    {
        var widget = Assert.Single(McpBuildInputs.RankingWidgets(Ranking, labelColumn, "Delayed flights"));

        Assert.Equal("table", widget.ChartType);
        Assert.Equal(Ranking, widget.Sql);
    }
}
