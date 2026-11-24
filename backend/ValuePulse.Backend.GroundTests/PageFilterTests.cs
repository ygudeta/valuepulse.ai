using System.Text.Json;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.Models.API.BI;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Tools;

namespace GroundTests;

public class PageFilterTests
{
    static BoardFull Board() => new()
    {
        Pages = new() { new() { Id = "ops", Name = "Flight Operations" }, new() { Id = "crew", Name = "Crew & Disruptions" } },
        Widgets = new() { new WidgetChart { Id = "w1", Name = "OTP", Page = "ops" }, new WidgetChart { Id = "w2", Name = "Crew", Page = "crew" }, new WidgetChart { Id = "w3", Name = "No page" } },
        // stored filters come back from the graph as JSON, not anonymous objects
        Filters = new() {
            JsonSerializer.Deserialize<JsonElement>("{\"id\":\"GF_Date\",\"type\":\"range\",\"label\":\"Flight Date\"}"),
            JsonSerializer.Deserialize<JsonElement>("{\"id\":\"GF_Base\",\"type\":\"select\",\"label\":\"Crew Base\",\"page\":\"crew\"}"),
            new { id = "GF_Severity", type = "select", label = "Severity", page = "crew" },
        },
    };

    static Dictionary<string, List<string>> Active() => new()
    {
        ["GF_Date"] = new() { ">=2026-01-01" },
        ["GF_Base"] = new() { "ATL" },
        ["GF_Severity"] = new() { "Severe" },
    };

    [Fact]
    public void Page_filter_only_reaches_its_own_pages_widgets()
    {
        var b = Board();
        var pages = DashboardPages.FilterPages(b);
        Assert.Equal(new[] { "GF_Base", "GF_Severity" }, pages.Keys.OrderBy(k => k));
        Assert.Equal(new[] { "GF_Date" }, DashboardPages.ScopeFilters(b, b.Widgets![0], Active(), pages).Keys);
        Assert.Equal(new[] { "GF_Base", "GF_Date", "GF_Severity" }, DashboardPages.ScopeFilters(b, b.Widgets[1], Active(), pages).Keys.OrderBy(k => k));
        // no page = first page (ops): crew filters don't apply
        Assert.Equal(new[] { "GF_Date" }, DashboardPages.ScopeFilters(b, b.Widgets[2], Active(), pages).Keys);
    }

    [Fact]
    public void Planner_page_names_resolve_to_ids_and_single_page_boards_have_only_global_filters()
    {
        var b = Board();
        Assert.Equal("crew", DashboardPages.ResolveFilterPage(b, "crew & disruptions"));
        Assert.Equal("crew", DashboardPages.ResolveFilterPage(b, "crew"));
        Assert.Null(DashboardPages.ResolveFilterPage(b, "Maintenance"));
        Assert.Null(DashboardPages.ResolveFilterPage(new BoardFull(), "Crew"));
    }

    [Fact]
    public void Widget_sql_carries_global_filters_plus_its_own_pages()
    {
        var filters = new List<GlobalFilterDefinition> { new() { Id = "GF_Date" }, new() { Id = "GF_Base", Page = "Crew & Disruptions" } };
        Assert.Equal(new[] { "GF_Date" }, DashboardSqlGenerationTool.FiltersForSuggestion(filters, new DashboardSuggestion { Page = "Flight Operations" }).Select(f => f.Id));
        Assert.Equal(new[] { "GF_Date", "GF_Base" }, DashboardSqlGenerationTool.FiltersForSuggestion(filters, new DashboardSuggestion { Page = "crew & disruptions" }).Select(f => f.Id));
        Assert.Equal(new[] { "GF_Date" }, DashboardSqlGenerationTool.FiltersForSuggestion(filters, new DashboardSuggestion()).Select(f => f.Id));
    }

    [Fact]
    public void Client_filter_list_replaces_the_sessions_and_definitions_follow()
    {
        var b = Board();
        b.GlobalFilterCandidates = new() { new() { Id = "GF_Date" }, new() { Id = "GF_Base", Page = "crew" }, new() { Id = "GF_Severity", Page = "crew" } };
        // user removed Severity and made Crew Base apply to all pages
        DashboardPages.ApplyClientFilters(b, new() { new { id = "GF_Date" }, new { id = "GF_Base" } });
        Assert.Equal(new[] { "GF_Date", "GF_Base" }, b.GlobalFilterCandidates!.Select(c => c.Id));
        Assert.All(b.GlobalFilterCandidates, c => Assert.Null(c.Page));
    }
}
