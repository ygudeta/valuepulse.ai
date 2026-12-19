using System.Reflection;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class ObjectExplorerEscapeTests
{
    private static string Escape(string v, string dialect) =>
        (string)typeof(OntologyGraphExplorerService)
            .GetMethod("EscapeSql", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { v, dialect })!;

    [Theory]
    [InlineData("mysql")]
    [InlineData("bigquery")]
    [InlineData("databricks")]
    [InlineData("snowflake")]
    public void Backslash_is_doubled_where_it_escapes(string dialect)
    {
        Assert.Equal("a\\\\''; DROP", Escape("a\\'; DROP", dialect));
        Assert.Equal("x\\\\", Escape("x\\", dialect));
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("sqlserver")]
    [InlineData("oracle")]
    public void Backslash_is_left_alone_elsewhere(string dialect)
    {
        Assert.Equal("a\\''b", Escape("a\\'b", dialect));
    }
}
