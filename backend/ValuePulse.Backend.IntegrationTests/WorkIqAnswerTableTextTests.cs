using System.Reflection;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests;

/// <summary>
/// The tables WorkIQ lifts out of an answer into a document keep cell values and column names as the literal text
/// the warehouse returned: no tag stripping, no entity decoding.
/// </summary>
public class WorkIqAnswerTableTextTests
{
    private const string Img = "<img src=x onerror=window.__xss=1>";
    private const string Bold = "<b>bold</b>";

    [Fact]
    public void TablesOf_keeps_markup_cells_and_column_names_literal()
    {
        var table = new FormatTableDto
        {
            Data = new FormatTableDto.ViewTableDto
            {
                Columns = new() { "region", Bold },
                Rows = new() { new() { Img, "a &amp; b" } },
            },
        };
        var tables = (System.Collections.IList)typeof(SearchHub)
            .GetMethod("TablesOf", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { new List<FormatCompoundBaseDto> { table } })!;

        Assert.Single(tables);
        var t = tables[0]!;
        var columns = (List<string>)t.GetType().GetProperty("Columns")!.GetValue(t)!;
        var rows = (List<List<string>>)t.GetType().GetProperty("Rows")!.GetValue(t)!;
        Assert.Equal(new[] { "region", Bold }, columns);
        Assert.Equal(Img, rows[0][0]);
        Assert.Equal("a &amp; b", rows[0][1]);
    }
}
