using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.Models.API.BI;

namespace GroundTests;

public class DashboardPagesTests
{
    static WidgetCommon W(string name, string? page = null) => new WidgetChart { Name = name, Page = page };
    static Dictionary<string, string> Map(params (string title, string page)[] xs) => xs.ToDictionary(x => x.title, x => x.page, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Multi_area_brief_makes_one_page_per_area()
    {
        var board = new BoardFull { Widgets = new() };
        var ws = new List<WidgetCommon> { W("Total Flights"), W("On-Time Rate by Month"), W("Crew Members"), W("Disruptions by Type") };
        DashboardPages.Assign(board, ws, Map(("Total Flights", "Flight Operations"), ("On-Time Rate by Month", "Flight Operations"),
            ("Crew Members", "Crew & Disruptions"), ("disruptions by type", "Crew & Disruptions")), null);
        Assert.Equal(new[] { "Flight Operations", "Crew & Disruptions" }, board.Pages!.Select(p => p.Name));
        Assert.Equal(new[] { "flight-operations", "flight-operations", "crew-disruptions", "crew-disruptions" }, ws.Select(w => w.Page));
    }

    [Fact]
    public void Single_area_brief_stays_one_page()
    {
        var board = new BoardFull { Widgets = new() };
        var ws = new List<WidgetCommon> { W("A"), W("B") };
        DashboardPages.Assign(board, ws, Map(("A", "Flight Operations"), ("B", "Flight Operations")), null);
        Assert.Empty(board.Pages!);
        Assert.All(ws, w => Assert.Null(w.Page));
    }

    [Fact]
    public void Edit_without_page_goes_on_the_page_the_user_is_looking_at()
    {
        var board = new BoardFull
        {
            Pages = new() { new() { Id = "ops", Name = "Flight Operations" }, new() { Id = "crew", Name = "Crew & Disruptions" } },
            Widgets = new() { W("Old", "ops") },
        };
        var ws = new List<WidgetCommon> { W("New chart") };
        DashboardPages.Assign(board, ws, Map(), "crew");
        Assert.Equal("crew", ws[0].Page);
        Assert.Equal(2, board.Pages.Count);
    }

    [Fact]
    public void Asking_for_a_new_tab_on_a_single_page_board_keeps_the_old_widgets_on_Overview()
    {
        var existing = W("Total Flights");
        var board = new BoardFull { Widgets = new() { existing } };
        var ws = new List<WidgetCommon> { W("Crew Members"), W("Crew by Base") };
        DashboardPages.Assign(board, ws, Map(("Crew Members", "Crew"), ("Crew by Base", "crew")), null);
        Assert.Equal(new[] { "Overview", "Crew" }, board.Pages!.Select(p => p.Name));
        Assert.Null(existing.Page); // no page = first page = Overview
        Assert.Equal("Overview", board.Pages.First(p => p.Id == DashboardPages.PageOf(board, existing)).Name);
        Assert.All(ws, w => Assert.Equal("crew", w.Page));
    }

    [Fact]
    public void Existing_page_names_are_reused_case_insensitively()
    {
        var board = new BoardFull { Pages = new() { new() { Id = "ops", Name = "Flight Operations" } }, Widgets = new() { W("x", "ops") } };
        var ws = new List<WidgetCommon> { W("Delay by Route") };
        DashboardPages.Assign(board, ws, Map(("Delay by Route", "flight operations")), null);
        Assert.Single(board.Pages);
        Assert.Equal("ops", ws[0].Page);
    }
}
