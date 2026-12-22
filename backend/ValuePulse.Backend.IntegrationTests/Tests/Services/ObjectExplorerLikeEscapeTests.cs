using System.Reflection;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>S12221: % and _ typed in the object explorer are matched literally, in every dialect.</summary>
public class ObjectExplorerLikeEscapeTests
{
    private const BindingFlags NonPublicStatic = BindingFlags.NonPublic | BindingFlags.Static;

    private static string Like(string v, string dialect) =>
        (string)typeof(OntologyGraphExplorerService).GetMethod("LikeText", NonPublicStatic)!.Invoke(null, new object?[] { v, dialect })!;

    private static string Clause(string dialect) =>
        (string)typeof(OntologyGraphExplorerService).GetMethod("LikeEscapeClause", NonPublicStatic)!.Invoke(null, new object?[] { dialect })!;

    private static string Typed(string op, string value, string dialect) =>
        (string)typeof(OntologyGraphExplorerService).GetMethod("Typed", NonPublicStatic)!
            .Invoke(null, new object?[] { "r", "Name", "text", "", "t.\"name\"", op, value, dialect })!;

    [Theory]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    [InlineData("oracle")]
    [InlineData("snowflake")]
    [InlineData("databricks")]
    public void Escape_clause_dialects_escape_wildcards_with_bang(string dialect)
    {
        Assert.Equal("50!%!_", Like("50%_", dialect));
        Assert.Equal(" ESCAPE '!'", Clause(dialect));
        Assert.Equal("a!!b", Like("a!b", dialect));
    }

    [Theory]
    [InlineData("bigquery")]
    [InlineData("clickhouse")]
    public void Dialects_without_escape_clause_use_backslash_in_the_pattern(string dialect)
    {
        // pattern \% \_ , written in a string literal where a backslash is itself escaped
        Assert.Equal("50\\\\%\\\\_", Like("50%_", dialect));
        Assert.Equal("", Clause(dialect));
    }

    [Theory]
    [InlineData("postgres", "o''brien")]
    [InlineData("bigquery", "o''brien")]
    [InlineData("mysql", "o''brien")]
    public void Quotes_are_still_doubled(string dialect, string expected)
    {
        Assert.Equal(expected, Like("O'Brien", dialect));
    }

    [Theory]
    [InlineData("mysql", "a\\\\b")]
    [InlineData("databricks", "a\\\\b")]
    [InlineData("snowflake", "a\\\\b")]
    [InlineData("postgres", "a\\b")]
    [InlineData("sqlserver", "a\\b")]
    public void Backslash_literal_escaping_is_kept(string dialect, string expected)
    {
        Assert.Equal(expected, Like("a\\b", dialect));
    }

    [Fact]
    public void Plain_words_are_unchanged_apart_from_lowercasing()
    {
        foreach (var d in new[] { "postgres", "mysql", "sqlserver", "oracle", "snowflake", "databricks", "bigquery", "clickhouse" })
            Assert.Equal("hamilton", Like("  Hamilton ", d));
    }

    [Theory]
    [InlineData("contains", "postgres", "LOWER(t.\"name\") LIKE '%a!_b%' ESCAPE '!'")]
    [InlineData("starts", "sqlserver", "LOWER(t.\"name\") LIKE '!%x%' ESCAPE '!'")]
    [InlineData("contains", "bigquery", "LOWER(t.\"name\") LIKE '%a\\\\_b%'")]
    public void Computed_rule_filters_treat_wildcards_literally(string op, string dialect, string expected)
    {
        var value = expected.Contains("!%x") ? "%x" : "a_b";
        Assert.Equal(expected, Typed(op, value, dialect));
    }
}
