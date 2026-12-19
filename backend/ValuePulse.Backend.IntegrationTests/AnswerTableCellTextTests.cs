using System.Reflection;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Threads;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests;

/// <summary>
/// Answer tables carry warehouse values as plain text: the server neither encodes nor strips them (the browser draws
/// them as text nodes), so markup arrives exactly as stored and nothing is encoded twice.
/// </summary>
public class AnswerTableCellTextTests
{
    private const string Img = "<img src=x onerror=window.__xss=1>";
    private const string Bold = "<b>bold</b>";

    private static string FormatCell(object? cell)
    {
        var m = typeof(AgentResponseMapper).GetMethod("FormatCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (string)m.Invoke(new AgentResponseMapper(), new[] { cell })!;
    }

    [Theory]
    [InlineData(Img)]
    [InlineData(Bold)]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("a & b < c")]
    public void FormatCell_returns_markup_text_unchanged(string value) => Assert.Equal(value, FormatCell(value));

    [Fact]
    public void FormatCell_still_formats_numbers_and_dates()
    {
        Assert.Equal("1,234.50", FormatCell("1234.5"));
        Assert.Equal("249", FormatCell("249.00"));
        Assert.Equal("2025-01-31", FormatCell(new DateTime(2025, 1, 31)));
        Assert.Equal("", FormatCell(null));
    }

    [Fact]
    public void ReadableTable_keeps_markup_cells_and_column_names_as_text()
    {
        var runType = typeof(ChatResearchService).GetNestedType("StepRun", BindingFlags.NonPublic)!;
        var run = Activator.CreateInstance(runType)!;
        runType.GetProperty("Sql")!.SetValue(run, "select 1");
        runType.GetProperty("Result")!.SetValue(run, new QueryModel
        {
            Success = true,
            Output = new OutputModel
            {
                Columns = new ColumnDataModel { Data = new() { new ColumnInfo { Name = "region" }, new ColumnInfo { Name = Bold } } },
                Rows = new RowDataModel { Data = new() { new List<object> { Img, 12.5 } } },
            },
        });
        var table = (FormatTableDto)typeof(ChatResearchService)
            .GetMethod("ReadableTable", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new[] { run })!;

        Assert.Equal(new[] { "region", Bold }, table.Data.Columns);
        Assert.Equal(Img, table.Data.Rows[0][0]);
        Assert.DoesNotContain("&lt;", table.Data.Rows[0][0]);
        Assert.DoesNotContain("&amp;", table.Data.Columns[1]);
    }
}
