using System.Reflection;
using Npgsql;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// S12221 (A3, A4): the LIKE text built for the object explorer, run against a real local Postgres
/// (temp table, nothing persisted). Connection: FACTORY_TEST_PG_* env vars, default 127.0.0.1:5433 postgres/postgres.
/// </summary>
public class ObjectExplorerLikeEscapeDbTests
{
    private const BindingFlags NonPublicStatic = BindingFlags.NonPublic | BindingFlags.Static;

    private static string ConnString =>
        $"Host={Environment.GetEnvironmentVariable("FACTORY_TEST_PG_HOST") ?? "127.0.0.1"};" +
        $"Port={Environment.GetEnvironmentVariable("FACTORY_TEST_PG_PORT") ?? "5433"};" +
        $"Username={Environment.GetEnvironmentVariable("FACTORY_TEST_PG_USER") ?? "postgres"};" +
        $"Password={Environment.GetEnvironmentVariable("FACTORY_TEST_PG_PASSWORD") ?? "postgres"};Database=postgres;Timeout=5";

    private static string Like(string v) =>
        (string)typeof(OntologyGraphExplorerService).GetMethod("LikeText", NonPublicStatic)!.Invoke(null, new object?[] { v, "postgres" })!;

    private static string Clause() =>
        (string)typeof(OntologyGraphExplorerService).GetMethod("LikeEscapeClause", NonPublicStatic)!.Invoke(null, new object?[] { "postgres" })!;

    private static readonly string[] Names =
        { "factory-test a_b", "factory-test aXb", "factory-test 50% off", "factory-test 500 off", "_leading", "%pct", "plain", "x_" };

    private static async Task<NpgsqlConnection> OpenAsync()
    {
        var c = new NpgsqlConnection(ConnString);
        await c.OpenAsync();
        await using (var cmd = new NpgsqlCommand("CREATE TEMP TABLE t (name text)", c)) await cmd.ExecuteNonQueryAsync();
        foreach (var n in Names)
        {
            await using var ins = new NpgsqlCommand("INSERT INTO t VALUES (@n)", c);
            ins.Parameters.AddWithValue("n", n);
            await ins.ExecuteNonQueryAsync();
        }
        return c;
    }

    private static async Task<List<string>> RunAsync(NpgsqlConnection c, string where)
    {
        var rows = new List<string>();
        await using var cmd = new NpgsqlCommand($"SELECT name FROM t WHERE {where} ORDER BY name", c);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) rows.Add(r.GetString(0));
        return rows;
    }

    // The same text shapes the explorer builds for search and the 'contains' / 'starts' filters.
    private static string Contains(string term) => $"LOWER(name) LIKE '%{Like(term)}%'{Clause()}";
    private static string Starts(string term) => $"LOWER(name) LIKE '{Like(term)}%'{Clause()}";

    [Fact]
    public async Task Search_underscore_matches_only_values_with_a_literal_underscore()
    {
        await using var c = await OpenAsync();
        Assert.Equal(new[] { "_leading", "factory-test a_b", "x_" }, await RunAsync(c, Contains("_")));
    }

    [Fact]
    public async Task Search_percent_matches_only_the_literal_text()
    {
        await using var c = await OpenAsync();
        Assert.Equal(new[] { "factory-test 50% off" }, await RunAsync(c, Contains("50%")));
        Assert.Equal(new[] { "%pct", "factory-test 50% off" }, await RunAsync(c, Contains("%")));
    }

    [Fact]
    public async Task Filter_contains_a_b_does_not_match_aXb()
    {
        await using var c = await OpenAsync();
        Assert.Equal(new[] { "factory-test a_b" }, await RunAsync(c, Contains("a_b")));
    }

    [Fact]
    public async Task Filter_starts_with_wildcard_characters_matches_only_that_literal_start()
    {
        await using var c = await OpenAsync();
        Assert.Equal(new[] { "_leading" }, await RunAsync(c, Starts("_")));
        Assert.Equal(new[] { "%pct" }, await RunAsync(c, Starts("%")));
    }

    [Fact]
    public async Task Plain_terms_and_apostrophes_still_work()
    {
        await using var c = await OpenAsync();
        Assert.Equal(new[] { "plain" }, await RunAsync(c, Contains("plai")));
        Assert.Empty(await RunAsync(c, Contains("o'brien")));
    }
}
