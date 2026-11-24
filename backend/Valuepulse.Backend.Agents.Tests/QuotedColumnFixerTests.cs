using ValuePulse.Backend.DialectRules;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>Column names the AI wrote as single-quoted text (real cases from the BIRD 360 products).</summary>
public class QuotedColumnFixerTests
{
    private static readonly string[] Schools = { "Enrollment (K-12)", "FRPM Count (K-12)", "Free Meal Count (K-12)", "Percent (%) Eligible FRPM (K-12)", "County Name" };
    private static readonly string[] Exams = { "id", "date", "c3", "c4", "Examination Date", "approved", "year", "status" };

    [Theory]
    [InlineData("SUM('Enrollment (K-12)')", "postgresql", "SUM(\"Enrollment (K-12)\")")]
    [InlineData("SUM('FRPM Count (K-12)') / NULLIF(SUM('Enrollment (K-12)'), 0)", "mssql", "SUM([FRPM Count (K-12)]) / NULLIF(SUM([Enrollment (K-12)]), 0)")]
    [InlineData("CASE WHEN 'Percent (%) Eligible FRPM (K-12)' >= 75 THEN 'High Need' ELSE 'Low Need' END", "mysql",
                "CASE WHEN `Percent (%) Eligible FRPM (K-12)` >= 75 THEN 'High Need' ELSE 'Low Need' END")]
    public void Fixes_names_with_spaces_or_symbols(string expr, string dialect, string expected) =>
        Assert.Equal(expected, QuotedColumnFixer.Fix(expr, Schools, dialect));

    [Theory]
    [InlineData("COUNT('id')", "COUNT(\"id\")")]
    [InlineData("COUNT(DISTINCT 'date')", "COUNT(DISTINCT \"date\")")]
    [InlineData("AVG('c4')", "AVG(\"c4\")")]
    [InlineData("SUBSTRING('Examination Date', 1, 4)", "SUBSTRING(\"Examination Date\", 1, 4)")]
    public void Fixes_aggregate_and_function_arguments(string expr, string expected) =>
        Assert.Equal(expected, QuotedColumnFixer.Fix(expr, Exams, "postgresql"));

    [Theory]
    [InlineData("AVG(DATE_DIFF('year', CAST(dob AS DATE), CURRENT_DATE))")]          // date unit, not the year column
    [InlineData("SUM(CASE WHEN LOWER(approved) IN ('yes','true','approved') THEN cost ELSE 0 END)")] // a value
    [InlineData("CASE WHEN status = 'status' THEN 1 END")]                           // comparison value
    [InlineData("COUNT(CASE WHEN x = 'id' THEN 1 END)")]
    [InlineData("SUM(points)")]
    public void Leaves_real_values_alone(string expr) =>
        Assert.Equal(expr, QuotedColumnFixer.Fix(expr, Exams, "postgresql"));

    [Fact]
    public void Unknown_columns_and_dialects()
    {
        Assert.Equal("SUM('Not A Column')", QuotedColumnFixer.Fix("SUM('Not A Column')", Schools, "postgresql"));
        Assert.Equal("SUM(\"County Name\")", QuotedColumnFixer.Fix("SUM('County Name')", Schools, null));
        Assert.Equal("SUM(\"County Name\")", QuotedColumnFixer.Fix("SUM('county name')", Schools, "oracledb")); // canonical case
    }

    [Theory]
    [InlineData("SUM(Enrollment (K-12))", "postgresql", "SUM(\"Enrollment (K-12)\")")]
    [InlineData("SUM(FRPM Count (K-12)) / NULLIF(SUM(Enrollment (K-12)), 0)", "mssql", "SUM([FRPM Count (K-12)]) / NULLIF(SUM([Enrollment (K-12)]), 0)")]
    [InlineData("SUM(\"Enrollment (K-12)\")", "postgresql", "SUM(\"Enrollment (K-12)\")")]            // already quoted: unchanged
    [InlineData("CASE WHEN x = 'County Name' THEN 1 END", "postgresql", "CASE WHEN x = \"County Name\" THEN 1 END")] // special name in quotes is a column
    public void Fixes_unquoted_multi_word_columns(string expr, string dialect, string expected) =>
        Assert.Equal(expected, QuotedColumnFixer.Fix(expr, Schools, dialect));
}
