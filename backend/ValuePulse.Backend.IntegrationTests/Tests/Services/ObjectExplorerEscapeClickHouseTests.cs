using System.Reflection;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>ClickHouse reads a backslash as an escape inside a string literal, so Object Explorer filter values double it there too.</summary>
public class ObjectExplorerEscapeClickHouseTests
{
    private static string Escape(string v, string dialect) =>
        (string)typeof(OntologyGraphExplorerService)
            .GetMethod("EscapeSql", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { v, dialect })!;

    [Fact]
    public void Backslash_is_doubled_on_clickhouse()
    {
        Assert.Equal("a\\\\''; DROP", Escape("a\\'; DROP", "clickhouse"));
        Assert.Equal("x\\\\", Escape("x\\", "clickhouse"));
        Assert.Equal("O''Brien", Escape("O'Brien", "clickhouse"));
    }
}
