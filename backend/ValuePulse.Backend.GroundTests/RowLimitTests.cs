using ValuePulse.Backend.Connectors.SqLGlot;
using Valuepulse.Backend.Agents.Agents.Sql;

namespace GroundTests;

/// <summary>A query's own row limit is detected (top level only) and never replaced by the page size.</summary>
public class RowLimitTests
{
    [Theory]
    [InlineData("SELECT name FROM drivers ORDER BY points DESC LIMIT 1", true, 1L, 0L)]
    [InlineData("SELECT name FROM drivers ORDER BY points DESC LIMIT 1 OFFSET 2", true, 1L, 2L)]
    [InlineData("SELECT name FROM t ORDER BY x LIMIT 2, 5", true, 5L, 2L)]                     // MySQL offset, count
    [InlineData("SELECT TOP 5 name FROM drivers ORDER BY points DESC", true, 5L, 0L)]
    [InlineData("SELECT TOP (3) name FROM drivers", true, 3L, 0L)]
    [InlineData("SELECT name FROM drivers ORDER BY points DESC FETCH FIRST 1 ROWS ONLY", true, 1L, 0L)]
    [InlineData("SELECT name FROM d ORDER BY p DESC OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY", true, 10L, 0L)]
    [InlineData("SELECT * FROM (SELECT name FROM d ORDER BY p DESC LIMIT 1) x", false, null, 0L)]  // inner only
    [InlineData("WITH top1 AS (SELECT id FROM d ORDER BY p DESC LIMIT 1) SELECT * FROM top1 JOIN e ON e.id = top1.id", false, null, 0L)]
    [InlineData("SELECT name FROM d WHERE note = 'no LIMIT 1 here'", false, null, 0L)]               // inside a string
    [InlineData("SELECT COUNT(*) FROM races WHERE year = 2010", false, null, 0L)]
    [InlineData("SELECT * FROM d WHERE ROWNUM <= 5", true, 5L, 0L)]
    public void OuterRowLimit_reads_top_level_only(string sql, bool has, long? limit, long offset)
    {
        var r = SqlGlotClient.OuterRowLimit(sql);
        Assert.Equal(has, r.HasLimit);
        Assert.Equal(limit, r.Limit);
        Assert.Equal(offset, r.Offset);
    }

    [Fact]
    public async Task Own_limit_is_not_paginated()
    {
        // no HTTP call happens: the guard answers first (an unreachable address proves it)
        var client = new SqlGlotClient(new HttpClient { BaseAddress = new Uri("http://127.0.0.1:9") }, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlGlotClient>.Instance);
        foreach (var (sql, d) in new[] { ("SELECT name FROM drivers ORDER BY points DESC LIMIT 1", "postgres"), ("SELECT TOP 1 name FROM drivers ORDER BY points DESC", "tsql"),
                     ("SELECT name FROM drivers ORDER BY points DESC FETCH FIRST 1 ROWS ONLY", "oracle"), ("SELECT name FROM d ORDER BY p DESC LIMIT 1 OFFSET 2", "mysql") })
        {
            var r = await client.AddPaginationSafeAsync(new PaginationRequest { Sql = sql, Dialect = d, Limit = 1000 });
            Assert.Equal(sql, r.PaginatedSql);
        }
    }

    [Theory]
    [InlineData("postgres", "SELECT a FROM t", "SELECT a FROM t LIMIT 1000 OFFSET 0")]
    [InlineData("tsql", "SELECT a FROM t", "SELECT a FROM t ORDER BY (SELECT NULL) OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY")]
    [InlineData("tsql", "SELECT a FROM t ORDER BY a", "SELECT a FROM t ORDER BY a OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY")]
    [InlineData("oracle", "SELECT a FROM t", "SELECT a FROM t OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY")]
    public async Task Fallback_speaks_the_dialect(string dialect, string sql, string expected)
    {
        // the pagination service is unreachable: the manual fallback is used
        var client = new SqlGlotClient(new HttpClient { BaseAddress = new Uri("http://127.0.0.1:9"), Timeout = TimeSpan.FromSeconds(2) }, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlGlotClient>.Instance);
        var r = await client.AddPaginationSafeAsync(new PaginationRequest { Sql = sql, Dialect = dialect, Limit = 1000 });
        Assert.Equal(expected, r.PaginatedSql);
    }

    [Theory]
    [InlineData("SELECT name, points FROM d ORDER BY points DESC LIMIT 1", "SELECT name, points FROM d ORDER BY points DESC LIMIT 1")]   // own limit kept
    [InlineData("SELECT name, points FROM d ORDER BY points DESC LIMIT 1000 OFFSET 0", "SELECT name, points FROM d")]                  // page cap removed
    [InlineData("SELECT a FROM t ORDER BY a OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY", "SELECT a FROM t")]
    [InlineData("SELECT a FROM t ORDER BY a", "SELECT a FROM t")]
    public void Unlimited_removes_only_the_page_cap(string sql, string expected) => Assert.Equal(expected, SqlAgent.Unlimited(sql));
}
