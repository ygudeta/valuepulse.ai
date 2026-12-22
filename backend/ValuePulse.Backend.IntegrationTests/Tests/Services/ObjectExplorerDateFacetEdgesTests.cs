using System.Reflection;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The object explorer's date facet ranges (S12222): a list whose objects all share one day gets one range "D to D",
/// not a second, backwards "D+1 to D" range. Longer spans keep their ranges.
/// </summary>
public class ObjectExplorerDateFacetEdgesTests
{
    private static List<(string Label, string From, string To, string FromLit, string ToLit)> Edges(string lo, string hi) =>
        (List<(string Label, string From, string To, string FromLit, string ToLit)>)typeof(OntologyGraphExplorerService)
            .GetMethod("DateFacetEdges", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { DateTime.Parse(lo), DateTime.Parse(hi), "date", "PostgreSQL" })!;

    [Fact]
    public void One_day_gives_exactly_one_range_that_is_not_backwards()
    {
        var e = Assert.Single(Edges("2024-05-17", "2024-05-17"));
        Assert.Equal("2024-05-17", e.From);
        Assert.Equal(e.From, e.To);
        Assert.Equal("2024-05-17 to 2024-05-17", e.Label);
    }

    [Fact]
    public void Two_days_give_two_single_day_ranges()
    {
        var e = Edges("2024-05-17", "2024-05-18");
        Assert.Equal(new[] { "2024-05-17 to 2024-05-17", "2024-05-18 to 2024-05-18" }, e.Select(x => x.Label));
    }

    [Fact]
    public void Eight_days_give_eight_single_day_ranges()
    {
        var e = Edges("2024-05-01", "2024-05-08");
        Assert.Equal(8, e.Count);
        Assert.All(e, x => Assert.Equal(x.From, x.To));
        Assert.Equal("2024-05-01", e[0].From);
        Assert.Equal("2024-05-08", e[7].To);
    }

    [Fact]
    public void Thirty_days_give_eight_ranges_that_cover_the_span_without_gaps_or_overlaps()
    {
        var e = Edges("2024-05-01", "2024-05-30");
        Assert.Equal(8, e.Count);
        Assert.Equal("2024-05-01", e[0].From);
        Assert.Equal("2024-05-30", e[^1].To);
        for (var i = 0; i < e.Count; i++)
        {
            Assert.True(string.CompareOrdinal(e[i].From, e[i].To) <= 0, $"range {i} is backwards: {e[i].Label}");
            if (i > 0) Assert.Equal(DateTime.Parse(e[i - 1].To).AddDays(1), DateTime.Parse(e[i].From));
        }
    }

    [Fact]
    public void The_upper_literal_is_the_day_after_the_last_day()
    {
        var e = Assert.Single(Edges("2024-05-17", "2024-05-17"));
        Assert.Contains("2024-05-18", e.ToLit);
        Assert.Contains("2024-05-17", e.FromLit);
    }
}
