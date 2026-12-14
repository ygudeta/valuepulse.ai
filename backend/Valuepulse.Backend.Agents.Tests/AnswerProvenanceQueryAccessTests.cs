using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>Row counts only for a plain count, and saved queries shown only to readers who may see what they read.</summary>
public class AnswerProvenanceQueryAccessTests
{
    private static long? Rows(string sql) =>
        AnswerProvenanceBuilder.Build(sql, null, new[] { "flights" }, System.Array.Empty<ProvenanceMetricDto>(), 1, 42).RowCount;

    [Theory]
    [InlineData("SELECT COUNT(*) AS n FROM flights WHERE year = 2025")]
    [InlineData("SELECT COUNT(*) FROM flights")]
    public void A_plain_count_is_the_rows_it_counted(string sql) => Assert.Equal(42, Rows(sql));

    [Theory]
    [InlineData("SELECT COUNT(*) + 1 FROM flights")]
    [InlineData("SELECT ROUND(COUNT(*) / 7) FROM flights")]
    [InlineData("SELECT COUNT(*) FROM flights GROUP BY carrier HAVING COUNT(*) > 40")]
    [InlineData("SELECT COUNT(*) FROM flights UNION SELECT COUNT(*) FROM trips")]
    [InlineData("SELECT COUNT(*) FROM (SELECT carrier FROM flights GROUP BY carrier) g")]
    [InlineData("WITH g AS (SELECT DISTINCT carrier FROM flights) SELECT COUNT(*) FROM g")]
    public void A_computed_or_grouped_count_claims_no_row_count(string sql) => Assert.Null(Rows(sql));

    private static readonly Dictionary<string, IReadOnlyCollection<string>> Readable = new()
    {
        ["flights"] = new[] { "passenger_email" },
        ["airports"] = System.Array.Empty<string>(),
    };

    [Theory]
    [InlineData("SELECT COUNT(*) FROM flights WHERE cancelled = 1")]
    [InlineData("SELECT a.city, COUNT(*) FROM `us`.`flights` f JOIN airports a ON a.code = f.origin GROUP BY a.city")]
    [InlineData("SELECT COUNT(*) FROM flights WHERE EXTRACT(year FROM flight_date) = 2025")]
    [InlineData("WITH c AS (SELECT origin FROM flights) SELECT origin, COUNT(*) FROM c GROUP BY origin")]
    public void A_query_over_readable_columns_may_be_shown(string sql) => Assert.True(AnswerProvenanceBuilder.MayShowQuery(sql, Readable));

    [Theory]
    [InlineData("SELECT passenger_email FROM flights")]
    [InlineData("SELECT * FROM flights")]
    [InlineData("WITH c AS (SELECT passenger_email AS e FROM flights) SELECT e FROM c")]
    [InlineData("SELECT COUNT(*) FROM salaries")]
    [InlineData("SELECT COUNT(*) FROM flights JOIN salaries s ON s.id = flights.id")]
    [InlineData("SELECT COUNT(*) FROM airports, salaries")]
    [InlineData("")]
    [InlineData("WITH salaries AS (SELECT id FROM salaries) SELECT COUNT(*) FROM flights JOIN salaries s ON s.id = flights.id")]
    [InlineData("SELECT COUNT(*) FROM salaries JOIN (WITH salaries AS (SELECT id FROM flights) SELECT id FROM salaries) x ON 1 = 1")]
    [InlineData("SELECT COUNT(*) FROM (SELECT origin FROM flights) a, salaries s")]
    [InlineData("SELECT COUNT(*) FROM flights AS \"f\", salaries")]
    [InlineData("SELECT COUNT(*) FROM airports JOIN (salaries) s ON 1 = 1")]
    public void A_query_that_could_reveal_something_hidden_is_withheld(string sql) =>
        Assert.False(AnswerProvenanceBuilder.MayShowQuery(sql, Readable));

    [Theory]
    [InlineData("SELECT origin AS \"o'brien\" FROM flights JOIN salaries ON 1 = 1 WHERE origin = 'x'")]
    [InlineData("SELECT origin AS `o'brien` FROM flights JOIN salaries ON 1 = 1 WHERE origin = 'x'")]
    [InlineData("SELECT origin AS [o'brien] FROM flights JOIN salaries ON 1 = 1 WHERE origin = 'x'")]
    [InlineData("SELECT SUBSTRING((SELECT name FROM salaries), 1, 3) FROM flights")]
    [InlineData("SELECT TRIM((SELECT MAX(name) FROM salaries)) FROM flights")]
    public void A_table_behind_a_quoted_apostrophe_or_inside_a_function_is_not_missed(string sql) =>
        Assert.False(AnswerProvenanceBuilder.MayShowQuery(sql, Readable));

    [Theory]
    [InlineData("SELECT \"passenger_email\" FROM flights")]
    [InlineData("SELECT `Passenger_Email` FROM flights")]
    [InlineData("SELECT f.[passenger_email] FROM flights f")]
    public void A_quoted_protected_column_is_still_protected(string sql) => Assert.False(AnswerProvenanceBuilder.MayShowQuery(sql, Readable));

    // where a backslash does not escape, 'a\' is a whole value and what follows it is SQL; the other reading hides it
    [Theory]
    [InlineData(@"SELECT origin FROM flights WHERE origin = 'a\' AND origin IN (SELECT name FROM salaries) AND origin <> 'b'")]
    [InlineData(@"SELECT COUNT(*) FROM flights WHERE origin = 'C:\' UNION SELECT name FROM salaries WHERE name <> ''")]
    public void A_value_ending_in_a_backslash_cannot_hide_a_table(string sql) => Assert.False(AnswerProvenanceBuilder.MayShowQuery(sql, Readable));

    // forms that dialects read differently: where a value, a name or a comment ends can't be told, so nothing is shown
    [Theory]
    [InlineData(@"SELECT origin FROM flights WHERE origin = ""a\"" AND 1 = 0 UNION SELECT name FROM salaries --""")]
    [InlineData(@"SELECT U&""passenger\005Femail"" FROM flights")]
    [InlineData("SELECT U&\"passenger!005Femail\" UESCAPE '!' FROM flights")]
    [InlineData("SELECT origin FROM flights WHERE origin = $$'$$ UNION SELECT name FROM salaries --'")]
    [InlineData("SELECT origin FROM flights # it's\nUNION SELECT name FROM salaries WHERE name <> '' -- '")]
    [InlineData("SELECT origin FROM flights /* /* */ FROM */ UNION SELECT name FROM salaries")]
    [InlineData("SELECT origin /*! , passenger_email */ FROM flights")]
    [InlineData("SELECT origin FROM flights WHERE 1 = 1--1 UNION SELECT name FROM salaries")]
    [InlineData("SELECT origin FROM flights WHERE origin = q'{'}' UNION SELECT name FROM salaries --'")]
    [InlineData("SELECT origin FROM flights WHERE origin = \"\"\"a\"b\"\"\"")]
    [InlineData("SELECT origin FROM flights WHERE origin = 'unterminated")]
    [InlineData("SELECT origin FROM flights /* unterminated")]
    public void A_query_that_dialects_read_differently_is_withheld(string sql)
    {
        Assert.Null(AnswerProvenanceBuilder.TablesRead(sql));
        Assert.False(AnswerProvenanceBuilder.MayShowQuery(sql, Readable));
        var p = AnswerProvenanceBuilder.Build(sql, null, new[] { "flights" }, System.Array.Empty<ProvenanceMetricDto>(), 1, 42, new[] { "passenger_email" });
        Assert.Null(p.Sql);
        Assert.Empty(p.Filters);
        Assert.False(p.FiltersKnown);
    }

    [Theory]
    [InlineData("-- flights in 2025\nSELECT COUNT(*) FROM flights /* all carriers */")]
    [InlineData("SELECT COUNT(*) FROM flights WHERE origin = 'gate #4 -- $5 /* a */' AND origin <> 'it''s'")]
    [InlineData("SELECT COUNT(*) FROM flights WHERE origin = ''")]
    public void Plain_comments_and_values_stay_readable(string sql) => Assert.True(AnswerProvenanceBuilder.MayShowQuery(sql, Readable));

    [Theory]
    [InlineData(null, true)]
    [InlineData("SELECT COUNT(*) FROM flights WHERE ({{f1_ACTIVE}} = 0 OR origin IN ({{f1_VALUES}}))", true)]
    [InlineData("SELECT COUNT(*) FROM flights WHERE ({{f1_ACTIVE}} = 0 OR passenger_email IN ({{f1_VALUES}}))", false)]
    [InlineData("SELECT COUNT(*) FROM flights WHERE ({{f1_ACTIVE}} = 0 OR origin IN (SELECT code FROM salaries))", false)]
    public void A_widgets_filter_template_must_pass_the_same_check(string? template, bool shown) =>
        Assert.Equal(shown, AnswerProvenanceBuilder.MayShowWidgetQuery("SELECT COUNT(*) FROM flights", template, Readable));
}
