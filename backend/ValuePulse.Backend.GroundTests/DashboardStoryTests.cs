using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.Models.API.BI;

namespace GroundTests;

public class DashboardStoryTests
{
    static WidgetChart Chart(string name, int y, string? page = null, params (string label, string desc, string expr)[] ms) => new()
    {
        Name = name, Type = "line", Page = page, Grid = new GridPosition { X = 0, Y = y, W = 12, H = 4 },
        View = new ChartView { Type = ChartType.line, Dataset = new ChartDataset
        {
            Dimensions = new() { new ChartDimension { Name = "m", Type = "time" }, new ChartDimension { Name = "v" } },
            Source = new() { new() { "2024-01-01", 1.0 }, new() { "2026-07-01", 2.0 } },
        } },
        Measures = ms.Select(m => new Measure { Label = m.label, Description = m.desc, Expression = m.expr }).ToList(),
    };

    static DashboardStory.Inputs In() => new()
    {
        Title = "Booking Revenue", Goal = "See where booking revenue comes from.", Audience = "Revenue manager",
        Headline = "Website leads revenue.", Insights = new(StringComparer.OrdinalIgnoreCase) { ["Revenue by Month"] = "Revenue stepped up in March 2026." },
        Sources = new() { "Monthly Booking Revenue by Channel" },
        Prompt = "build it, logo https://example.com/logo.png please",
    };

    [Fact]
    public void Single_page_gets_header_on_top_and_footer_at_bottom()
    {
        var board = new BoardFull { Name = "B", Widgets = new() { Chart("Revenue by Month", 0, null, ("Ticket Revenue", "Calculated Measure", "ticket_revenue"), ("Share", "", "SUM(a) / NULLIF(SUM(b), 0)")) } };
        DashboardStory.Apply(board, In());
        var header = board.Widgets.Single(w => w.LayoutRole == DashboardStory.HeaderRole) as WidgetHtml;
        var footer = board.Widgets.Single(w => w.LayoutRole == DashboardStory.FooterRole) as WidgetHtml;
        Assert.Equal(0, header!.Grid.Y);
        Assert.Equal(header.Grid.H, board.Widgets[0].Grid.Y);           // chart moved below the header
        Assert.Equal(board.Widgets[0].Grid.Y + 4, footer!.Grid.Y);       // footer under the chart
        var h = header.Option.Value;
        Assert.Contains("<h2>Booking Revenue</h2>", h);
        Assert.Contains("See where booking revenue comes from.", h);
        Assert.Contains("Revenue manager", h);
        Assert.Contains("Jan 2024 – Jul 2026", h);
        Assert.Contains("Website leads revenue.", h);
        Assert.Contains("Revenue stepped up in March 2026.", h);
        Assert.Contains("<img src=\"https://example.com/logo.png\"", h);
        var f = footer.Option.Value;
        Assert.Contains("From the <code>ticket_revenue</code> column", f);   // placeholder description skipped
        Assert.Contains("Calculated as <code>SUM(a) / NULLIF(SUM(b), 0)</code>", f);
    }

    [Fact]
    public void Text_from_data_is_escaped()
    {
        var input = In(); input.Insights["Revenue by Month"] = "<script>alert(1)</script> <img src=x onerror=alert(1)>";
        var board = new BoardFull { Widgets = new() { Chart("Revenue by Month", 0) } };
        DashboardStory.Apply(board, input);
        var h = ((WidgetHtml)board.Widgets.Single(w => w.LayoutRole == DashboardStory.HeaderRole)).Option.Value;
        Assert.DoesNotContain("<script>", h);
        Assert.DoesNotContain("<img src=x", h);
        Assert.Contains("&lt;script&gt;", h);
    }

    [Fact]
    public void Only_image_links_are_used_and_never_javascript()
    {
        Assert.Empty(DashboardStory.ImageLinks("see https://example.com/page and javascript:alert(1).png"));
        Assert.Single(DashboardStory.ImageLinks("logo https://cdn.example.com/a/logo.svg."));
    }

    [Fact]
    public void Each_page_gets_its_own_header_and_an_edited_one_is_kept()
    {
        var board = new BoardFull
        {
            Pages = new() { new BoardPage { Id = "ops", Name = "Operations" }, new BoardPage { Id = "rev", Name = "Revenue" } },
            Widgets = new() { Chart("Revenue by Month", 0, "rev"), Chart("Flights", 0, "ops"),
                new WidgetHtml { Name = "Mine", LayoutRole = DashboardStory.HeaderRole, Page = "ops", Grid = new GridPosition { H = 2 }, Option = new() { Value = "<h2>My words</h2>" } } },
        };
        DashboardStory.Apply(board, In());
        var headers = board.Widgets.Where(w => w.LayoutRole == DashboardStory.HeaderRole).ToList();
        Assert.Equal(2, headers.Count);
        Assert.Equal("<h2>My words</h2>", ((WidgetHtml)headers.Single(w => w.Page == "ops")).Option.Value);
        Assert.Contains("<h2>Revenue</h2>", ((WidgetHtml)headers.Single(w => w.Page == "rev")).Option.Value);
    }
}
