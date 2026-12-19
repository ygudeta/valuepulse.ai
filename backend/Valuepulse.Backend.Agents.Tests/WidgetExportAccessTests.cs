using Valuepulse.Backend.Agents.Tools.Helpers;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>
/// A widget export (Export data) is judged like drill-down and See records: the same gate, WidgetDrillSql.MayReadWidgetData, runs
/// in front of all of them. ExportWidget passes the widget's saved query, its filter template and the SQL it will run and write to
/// the file; data refused in the panel is refused in the download, and a permitted widget still exports.
/// </summary>
public class WidgetExportAccessTests
{
    // flights is readable with one protected column; airports is readable with none; crew is not readable at all
    private static readonly Dictionary<string, IReadOnlyCollection<string>> Readable = new()
    {
        ["flights"] = new[] { "passenger_email" },
        ["airports"] = System.Array.Empty<string>(),
    };

    private const string Permitted = "SELECT origin AS Origin, COUNT(*) AS Flights FROM flights GROUP BY origin";
    private const string PermittedFiltered = "SELECT origin AS Origin, COUNT(*) AS Flights FROM flights WHERE origin IN ('JFK') GROUP BY origin";

    /// <summary>What ExportWidget asks before running anything.</summary>
    private static bool MayExport(string saved, string? template, string run) => WidgetDrillSql.MayReadWidgetData(saved, template, Readable, run);

    /// <summary>What drill levels, a drill, the records and a records export ask before building their queries.</summary>
    private static bool MayDrill(string saved, string? template) => WidgetDrillSql.MayReadWidgetData(saved, template, Readable);

    [Fact]
    public void A_permitted_widget_still_exports()
    {
        Assert.True(MayExport(Permitted, null, Permitted));
        Assert.True(MayExport(Permitted, "SELECT origin AS Origin, COUNT(*) AS Flights FROM flights WHERE ({{f1_ACTIVE}} = 0 OR origin IN ({{f1_VALUES}})) GROUP BY origin", PermittedFiltered));
        Assert.True(MayExport("SELECT a.city, COUNT(*) FROM flights f JOIN airports a ON a.code = f.origin GROUP BY a.city", null,
            "SELECT a.city, COUNT(*) FROM flights f JOIN airports a ON a.code = f.origin GROUP BY a.city"));
    }

    [Theory]
    // names a protected column
    [InlineData("SELECT passenger_email, COUNT(*) AS n FROM flights GROUP BY passenger_email")]
    // reads a protected table's columns through a wildcard
    [InlineData("SELECT * FROM flights")]
    // reads a table the person can't read
    [InlineData("SELECT base, COUNT(*) AS n FROM crew GROUP BY base")]
    [InlineData("SELECT c.base, COUNT(*) FROM flights f JOIN crew c ON c.flight_id = f.id GROUP BY c.base")]
    public void A_widget_refused_for_drill_and_records_is_refused_for_export(string saved)
    {
        Assert.False(MayDrill(saved, null));
        Assert.False(MayExport(saved, null, saved));
    }

    [Fact]
    public void Export_and_drill_give_the_same_answer_for_the_widget_query()
    {
        foreach (var saved in new[] { Permitted, "SELECT passenger_email FROM flights", "SELECT * FROM flights", "SELECT base FROM crew" })
            Assert.Equal(MayDrill(saved, null), MayExport(saved, null, saved));
    }

    [Fact]
    public void A_filter_template_over_a_protected_column_refuses_the_export()
    {
        var template = "SELECT origin AS Origin, COUNT(*) AS Flights FROM flights WHERE ({{f1_ACTIVE}} = 0 OR passenger_email IN ({{f1_VALUES}})) GROUP BY origin";
        Assert.False(MayDrill(Permitted, template));
        Assert.False(MayExport(Permitted, template, PermittedFiltered));
    }

    [Fact]
    public void The_sql_the_export_runs_is_judged_too()
    {
        // a permitted saved query whose filtered run reads a protected column or an unreadable table is refused whole
        Assert.False(MayExport(Permitted, null, "SELECT origin AS Origin, COUNT(*) AS Flights FROM flights WHERE passenger_email = 'a@b.c' GROUP BY origin"));
        Assert.False(MayExport(Permitted, null, "SELECT origin AS Origin, COUNT(*) AS Flights FROM flights JOIN crew ON crew.flight_id = flights.id GROUP BY origin"));
    }

    [Fact]
    public void Nothing_readable_means_nothing_exported()
    {
        Assert.False(WidgetDrillSql.MayReadWidgetData(Permitted, null, new Dictionary<string, IReadOnlyCollection<string>>(), Permitted));
        Assert.False(WidgetDrillSql.MayReadWidgetData(null, null, Readable, Permitted));
    }
}
