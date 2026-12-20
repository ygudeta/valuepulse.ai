using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.Helper;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A47 / A14: the quality report's profile (row count, null %, distinct, min/max) on MariaDB and ClickHouse.
/// Root causes: on MariaDB sqlglot's MySQL dialect rewrote the format check's REGEXP into MySQL 8's REGEXP_LIKE(), which
/// MariaDB doesn't have; on ClickHouse the string-length columns were UInt64 against Int64 NULLs in the UNION ALL
/// (NO_COMMON_TYPE). Both made the whole profile query fail, reported only as "returned no data".
/// The live tests run only when VP_TEST_MARIADB / VP_TEST_CLICKHOUSE ("host:port:database:user:password") and the sqlglot
/// sidecar (VP_TEST_SQLGLOT, default http://127.0.0.1:8000) are available; otherwise they return without checking.
/// </summary>
public class MariaDbClickHouseProfilingTests
{
    // ---- MariaDB: REGEXP_LIKE() back to the REGEXP operator ----

    [Theory]
    [InlineData("SELECT REGEXP_LIKE(`email`, '^a') FROM t", "SELECT (`email` REGEXP '^a') FROM t")]
    [InlineData("SELECT NOT (REGEXP_LIKE(`email`, '^[^@\\\\s]+@')) FROM t", "SELECT NOT ((`email` REGEXP '^[^@\\\\s]+@')) FROM t")]
    [InlineData("SELECT regexp_like ( lower(`a`), concat('x', ',') ) FROM t", "SELECT (lower(`a`) REGEXP concat('x', ',')) FROM t")]
    [InlineData("SELECT REGEXP_LIKE(REGEXP_LIKE(a, 'x'), 'y') FROM t", "SELECT ((a REGEXP 'x') REGEXP 'y') FROM t")]
    public void Mariadb_regexp_like_becomes_the_regexp_operator(string sql, string expected) =>
        MariaDbSql.FromSqlGlot(sql).Should().Be(expected);

    [Theory]
    [InlineData("SELECT 'REGEXP_LIKE(a, b)' AS s FROM t")]                 // inside a string
    [InlineData("SELECT `REGEXP_LIKE(a, b)` FROM t")]                      // a quoted name
    [InlineData("SELECT 1 /* REGEXP_LIKE(a, b) */ FROM t")]               // a comment
    [InlineData("SELECT my_REGEXP_LIKE(a, b) FROM t")]                     // another function's name
    [InlineData("SELECT REGEXP_LIKE(a, 'b', 'i') FROM t")]                 // match flags: no operator form
    [InlineData("SELECT `email` REGEXP '^a' FROM t")]                     // already the operator
    [InlineData("")]
    public void Mariadb_rewrite_leaves_everything_else_alone(string sql) =>
        MariaDbSql.FromSqlGlot(sql).Should().Be(sql);

    // ---- MySQL / MariaDB regex literal ----

    [Fact]
    public void Mysql_regex_literal_keeps_the_patterns_backslashes()
    {
        // '\s' in a MySQL/MariaDB string is a plain "s": the pattern's backslash must be doubled to reach the regex engine
        var expr = new MySqlProfileProvider().GetRegexFailureCountExpression("email", @"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$");
        expr.Should().Contain(@"REGEXP '^[^@\\s]+@[^@\\s]+\\.[A-Za-z]{2,}$'");
        new MySqlProfileProvider().GetRegexFailureCountExpression("c", "it's").Should().Contain(@"REGEXP 'it\'s'");
    }

    // ---- ClickHouse: every profile column has one type across the UNION ALL ----

    [Fact]
    public void Clickhouse_lengths_are_int64_like_the_null_placeholders()
    {
        var p = new ClickHouseProfileProvider();
        p.GetCastedMinLengthExpression("email", "Nullable(String)").Should().Be("toInt64(min(lengthUTF8(`email`)))");
        p.GetCastedMaxLengthExpression("email", "Nullable(String)").Should().Be("toInt64(max(lengthUTF8(`email`)))");
        p.GetCastedMinLengthExpression("lap_id", "UInt32").Should().Be("CAST(NULL AS Nullable(Int64))");
    }

    // ---- the failed report says why ----

    [Fact]
    public void An_empty_profile_result_carries_the_sources_error()
    {
        QualityJobService.NoDataMessage("Profiling query returned no data.", new QueryModel { ErrorMessage = "FUNCTION bird.REGEXP_LIKE does not exist" })
            .Should().Be("Profiling query returned no data: FUNCTION bird.REGEXP_LIKE does not exist");
        QualityJobService.NoDataMessage("Profiling query returned no data.", new QueryModel()).Should().Be("Profiling query returned no data.");
        QualityJobService.NoDataMessage("The data could not be read.", null).Should().Be("The data could not be read.");
    }

    // ---- the quality report's own profile query, run on the real engines (A14) ----

    private static List<DQRuleVertex> ReportRules() => new()
    {
        new() { Key = "r1", RuleDefinitionId = "plausibility", TargetName = "lap time", IsEnabled = true, ConfiguredConditionsJson = "{\"minValue\":0}" },
        new() { Key = "r2", RuleDefinitionId = "plausibility", TargetName = "prize", IsEnabled = true, ConfiguredConditionsJson = "{\"minValue\":0}" },
        new() { Key = "r3", RuleDefinitionId = "conformity", TargetName = "email", IsEnabled = true, ConfiguredConditionsJson = "{\"format\":\"^[^@\\\\s]+@[^@\\\\s]+\\\\.[A-Za-z]{2,}$\"}" },
    };

    private static (ConnectionDB Conn, SqlGlotClient Glot)? Live(string platform, string envVar)
    {
        var spec = Environment.GetEnvironmentVariable(envVar);
        if (string.IsNullOrWhiteSpace(spec)) return null;
        var p = spec.Split(':', 5);
        if (p.Length < 5) return null;
        var glotUrl = Environment.GetEnvironmentVariable("VP_TEST_SQLGLOT") ?? "http://127.0.0.1:8000";
        var conn = new ConnectionDB
        {
            Id = 1, PlatformName = platform,
            Resource = new ResourceDetailPost { Host = p[0], Port = int.Parse(p[1]), Database = p[2] },
            Auth = new ConnectionFullAuth { Credentials = new Credentials { Username = p[3], Password = p[4] } },
        };
        return (conn, new SqlGlotClient(new HttpClient { BaseAddress = new Uri(glotUrl) }, NullLogger<SqlGlotClient>.Instance));
    }

    private static UnifiedTable Laps(string platform, string database) => new()
    {
        Database = database, Schema = database, Name = "factory_test_laps",
        Columns = platform == "mariadb"
            ? new()
            {
                new() { Name = "lap_id", DataType = "int" }, new() { Name = "driver", DataType = "varchar" },
                new() { Name = "lap time", DataType = "decimal" }, new() { Name = "prize", DataType = "decimal" },
                new() { Name = "race_date", DataType = "date" }, new() { Name = "recorded_at", DataType = "datetime" },
                new() { Name = "email", DataType = "varchar" },
            }
            : new()
            {
                new() { Name = "lap_id", DataType = "UInt32" }, new() { Name = "driver", DataType = "String" },
                new() { Name = "lap time", DataType = "Decimal(12, 3)" }, new() { Name = "prize", DataType = "Nullable(Decimal(12, 2))" },
                new() { Name = "race_date", DataType = "Date" }, new() { Name = "recorded_at", DataType = "Nullable(DateTime64(3, 'UTC'))" },
                new() { Name = "email", DataType = "Nullable(String)" }, new() { Name = "tyres", DataType = "Array(String)" },
            },
    };

    [Theory]
    [InlineData("mariadb", "VP_TEST_MARIADB")]
    [InlineData("clickhouse", "VP_TEST_CLICKHOUSE")]
    public async Task Quality_report_profile_runs_on_the_real_engine(string platform, string envVar)
    {
        if (Live(platform, envVar) is not { } live) return;
        var saved = ReadOnlyQueryCheck.Guard;
        ReadOnlyQueryCheck.Guard = (sql, p) => ReadOnlySqlGuard.Check(sql, p);
        try
        {
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(platform)!;
            var sql = new ProfilingQueryGeneratorAgent(new DialectProviderFactory())
                .GenerateProfilingQuery(Laps(platform, live.Conn.Resource.Database!), dialect, ReportRules());
            var request = new QueryRequestModel { SystemRun = true, Input = sql, UserId = "test", SessionId = "test", DatabaseId = "1", Dialect = dialect };
            var result = platform == "mariadb"
                ? await new MySQLRepository(null!, null!, null!, NullLogger<MySQLRepository>.Instance, live.Glot, null!).ExecuteMySqlQueryAsync(live.Conn, request)
                : await new ClickHouseRepository(null!, null!, null!, NullLogger<ClickHouseRepository>.Instance, live.Glot).ExecuteClickHouseQueryAsync(live.Conn, request);

            result.ErrorMessage.Should().BeNullOrEmpty();
            result.Success.Should().BeTrue();
            var rows = result.Output.Rows.Data.ToDictionary(r => r[0]!.ToString()!);
            rows.Should().HaveCount(platform == "mariadb" ? 7 : 8);
            // the seed: 5 laps, 5 drivers, prize null on 2 rows (40%), 3 distinct prizes, 2 emails missing
            rows["lap time"][1].ToString().Should().Be("5");
            rows["driver"][3].ToString().Should().Be("5");
            rows["prize"][2].ToString().Should().Be("2");
            rows["prize"][3].ToString().Should().Be("3");
            rows["email"][2].ToString().Should().Be("2");
            rows["driver"][4].ToString().Should().Be("Alonso");
            rows["driver"][12].ToString().Should().Be("10");
            // every seeded email matches the format rule: the regex reached the engine intact
            rows["email"][14].ToString()!.Replace(" ", "").Should().Be("{\"r3\":0}");
        }
        finally { ReadOnlyQueryCheck.Guard = saved; }
    }
}
