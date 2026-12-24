using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.Models.Graph;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A plain day on a date-and-time column means the whole day for every operator, not just midnight.</summary>
public class DecisionIqRowFilterDayBoundsTests
{
    private static string Render(string dataType, string target, string op, params string[] values)
    {
        var col = new ColumnVertex { Name = "d", DataType = dataType };
        var f = RowFilters.Validate(new[] { new RowFilter { Column = "d", Op = op, Values = values.ToList() } }, new[] { col }, "Flights");
        return RowFilters.Where(f, target)!;
    }

    public static IEnumerable<object[]> TimeKinds => new[] { "timestamp", "timestamp without time zone", "datetime" }.Select(t => new object[] { t });

    private const string D1 = "TIMESTAMP '2026-09-25 00:00:00'", N1 = "TIMESTAMP '2026-09-26 00:00:00'";
    private const string D2 = "TIMESTAMP '2026-10-01 00:00:00'", N2 = "TIMESTAMP '2026-10-02 00:00:00'";

    [Theory, MemberData(nameof(TimeKinds))]
    public void Not_equal_leaves_out_the_whole_day(string type) =>
        Assert.Equal($"(\"d\" < {D1} OR \"d\" >= {N1})", Render(type, "postgres", "!=", "2026-09-25"));

    [Theory, MemberData(nameof(TimeKinds))]
    public void Greater_than_starts_at_the_next_day(string type) =>
        Assert.Equal($"\"d\" >= {N1}", Render(type, "postgres", ">", "2026-09-25"));

    [Theory, MemberData(nameof(TimeKinds))]
    public void In_is_an_or_of_day_ranges(string type) =>
        Assert.Equal($"((\"d\" >= {D1} AND \"d\" < {N1}) OR (\"d\" >= {D2} AND \"d\" < {N2}))", Render(type, "postgres", "in", "2026-09-25", "2026-10-01"));

    [Theory, MemberData(nameof(TimeKinds))]
    public void Not_in_is_an_and_of_outside_the_day(string type) =>
        Assert.Equal($"((\"d\" < {D1} OR \"d\" >= {N1}) AND (\"d\" < {D2} OR \"d\" >= {N2}))", Render(type, "postgres", "not_in", "2026-09-25", "2026-10-01"));

    [Fact]
    public void In_with_a_time_stays_exact_next_to_a_day()
    {
        Assert.Equal($"((\"d\" >= {D1} AND \"d\" < {N1}) OR \"d\" = TIMESTAMP '2026-10-01 13:30:00')", Render("timestamp", "postgres", "in", "2026-09-25", "2026-10-01 13:30:00"));
        Assert.Equal($"((\"d\" < {D1} OR \"d\" >= {N1}) AND \"d\" <> TIMESTAMP '2026-10-01 13:30:00')", Render("timestamp", "postgres", "not_in", "2026-09-25", "2026-10-01 13:30:00"));
    }

    [Fact]
    public void In_with_only_times_is_unchanged() =>
        Assert.Equal("\"d\" IN (TIMESTAMP '2026-09-25 08:00:00', TIMESTAMP '2026-09-25 09:00:00')", Render("timestamp", "postgres", "in", "2026-09-25 08:00:00", "2026-09-25 09:00:00"));

    [Fact]
    public void Time_value_on_not_equal_and_greater_is_exact()
    {
        Assert.Equal("\"d\" <> TIMESTAMP '2026-09-25 13:30:00'", Render("timestamp", "postgres", "!=", "2026-09-25 13:30:00"));
        Assert.Equal("\"d\" > TIMESTAMP '2026-09-25 13:30:00'", Render("timestamp", "postgres", ">", "2026-09-25 13:30:00"));
    }

    [Fact]
    public void Operators_that_already_worked_are_unchanged()
    {
        Assert.Equal($"\"d\" >= {D1}", Render("timestamp", "postgres", ">=", "2026-09-25"));
        Assert.Equal($"\"d\" < {D1}", Render("timestamp", "postgres", "<", "2026-09-25"));
        Assert.Equal($"\"d\" >= {D1} AND \"d\" < {N1}", Render("timestamp", "postgres", "=", "2026-09-25"));
        Assert.Equal($"\"d\" < {N1}", Render("timestamp", "postgres", "<=", "2026-09-25"));
        Assert.Equal($"\"d\" >= {D1} AND \"d\" < {N2}", Render("timestamp", "postgres", "between", "2026-09-25", "2026-10-01"));
    }

    [Fact]
    public void Date_columns_are_unchanged_for_every_operator()
    {
        const string D = "DATE '2026-09-25'";
        Assert.Equal($"\"d\" = {D}", Render("date", "postgres", "=", "2026-09-25"));
        Assert.Equal($"\"d\" <> {D}", Render("date", "postgres", "!=", "2026-09-25"));
        Assert.Equal($"\"d\" > {D}", Render("date", "postgres", ">", "2026-09-25"));
        Assert.Equal($"\"d\" >= {D}", Render("date", "postgres", ">=", "2026-09-25"));
        Assert.Equal($"\"d\" < {D}", Render("date", "postgres", "<", "2026-09-25"));
        Assert.Equal($"\"d\" <= {D}", Render("date", "postgres", "<=", "2026-09-25"));
        Assert.Equal($"\"d\" IN ({D}, DATE '2026-10-01')", Render("date", "postgres", "in", "2026-09-25", "2026-10-01"));
        Assert.Equal($"\"d\" NOT IN ({D}, DATE '2026-10-01')", Render("date", "postgres", "not_in", "2026-09-25", "2026-10-01"));
        Assert.Equal($"\"d\" BETWEEN {D} AND DATE '2026-10-01'", Render("date", "postgres", "between", "2026-09-25", "2026-10-01"));
    }

    [Fact]
    public void Text_and_number_columns_are_unchanged()
    {
        Assert.Equal("\"d\" <> '2026-09-25'", Render("varchar", "postgres", "!=", "2026-09-25"));
        Assert.Equal("\"d\" > 5", Render("int", "postgres", ">", "5"));
        Assert.Equal("\"d\" NOT IN (1, 2)", Render("int", "postgres", "not_in", "1", "2"));
    }

    [Fact]
    public void Sql_server_and_bigquery_use_their_own_literals()
    {
        Assert.Equal("([d] < CAST('2026-09-25 00:00:00' AS DATETIME2) OR [d] >= CAST('2026-09-26 00:00:00' AS DATETIME2))", Render("datetime", "sqlserver", "!=", "2026-09-25"));
        Assert.Equal("[d] >= CAST('2026-09-26 00:00:00' AS DATETIME2)", Render("datetime", "sqlserver", ">", "2026-09-25"));
        Assert.Equal("(`d` < DATETIME '2026-09-25 00:00:00' OR `d` >= DATETIME '2026-09-26 00:00:00')", Render("datetime", "bigquery", "!=", "2026-09-25"));
        Assert.Equal("`d` >= TIMESTAMP '2026-09-26 00:00:00'", Render("timestamp", "bigquery", ">", "2026-09-25"));
    }
}
