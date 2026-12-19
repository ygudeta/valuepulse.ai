using FluentAssertions;
using ValuePulse.Backend.API.Hubs;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers (A5, security): dialect-specific side effects. Snowflake client commands (!), SYSTEM$ functions,
/// procedures (CALL / EXECUTE IMMEDIATE), calls into system/admin namespaces and notebook %-magics are refused on every
/// platform. Databricks has no engine-level read-only run, so it is deny-by-default: only a single SELECT / WITH ... SELECT
/// without qualified (catalog.schema.fn) calls, cache/refresh/repair statements or calling-out functions. Pure, no database.
/// </summary>
public class ReadOnlySqlGuardDialectTests
{
    [Theory]
    // Snowflake
    [InlineData("SELECT SYSTEM$WAIT(10)")]
    [InlineData("select system$cancel_all_queries(1)")]
    [InlineData("SELECT \"SYSTEM$SEND_EMAIL\"('n', 'a@b.c', 's', 'b')")]
    [InlineData("SELECT 1 FROM t WHERE SYSTEM$ABORT_SESSION(1) = 1")]
    [InlineData("!system rm -rf /")]
    [InlineData("SELECT 1\n!set variable_substitution=true")]
    [InlineData("SELECT 1 !source evil.sql")]
    [InlineData("SELECT 1 FROM t WHERE !x")]
    [InlineData("CALL my_proc()")]
    [InlineData("SELECT 1 CALL my_proc()")]
    [InlineData("EXECUTE IMMEDIATE 'DROP TABLE t'")]
    [InlineData("SELECT 1 EXECUTE IMMEDIATE $$ begin drop table t; end $$")]
    [InlineData("SELECT SNOWFLAKE.CORTEX.COMPLETE('m', 'x')")]
    [InlineData("SELECT snowflake.notification.text_plain('x')")]
    [InlineData("SELECT \"SNOWFLAKE\".\"CORTEX\".\"COMPLETE\"('m', 'x')")]
    // system / admin namespaces anywhere
    [InlineData("SELECT system.ai.python_exec('import os')")]
    [InlineData("SELECT sys.fn_my_permissions(NULL, 'SERVER')")]
    [InlineData("SELECT master.dbo.fn_x(1)")]
    // notebook magics
    [InlineData("%sh rm -rf /")]
    [InlineData("SELECT 1\n%python print(1)")]
    [InlineData("SELECT 1\n   %run ./other")]
    // multi-statement
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1; DROP TABLE t")]
    public void Dialect_side_effects_are_refused_on_every_platform(string sql)
    {
        ReadOnlySqlGuard.Check(sql).Should().NotBeNull();
        foreach (var platform in new[] { "snowflake", "databricks", "postgres", "mssql", "bigquery", "mysql", "oracledb" })
            ReadOnlySqlGuard.Check(sql, platform).Should().NotBeNull(platform);
    }

    [Theory]
    [InlineData("SELECT main.default.my_udf(x) FROM t")]
    [InlineData("SELECT `main`.`default`.`my_udf`(x) FROM t")]
    [InlineData("SELECT * FROM t WHERE cat.sch.leak(x) > 0")]
    [InlineData("SELECT http_request(conn => 'c', method => 'GET', path => '/')")]
    [InlineData("SELECT secret('scope', 'key')")]
    [InlineData("SELECT try_secret('scope', 'key')")]
    [InlineData("SELECT ai_query('endpoint', 'hello')")]
    [InlineData("SELECT ai_generate_text('x', 'm')")]
    [InlineData("SELECT `ai_summarize`(body) FROM t")]
    [InlineData("SELECT * FROM vector_search(index => 'i', query => 'q')")]
    [InlineData("SELECT * FROM t CACHE")]
    [InlineData("SELECT 1 FROM t UNCACHE TABLE t")]
    [InlineData("SELECT 1 FROM t MSCK REPAIR TABLE t")]
    [InlineData("SELECT 1 FROM t REFRESH TABLE t")]
    [InlineData("SELECT 1 FROM t OPTIMIZE t ZORDER BY (a)")]
    [InlineData("SELECT 1 FROM t ANALYZE TABLE t COMPUTE STATISTICS")]
    [InlineData("SELECT 1 FROM t ADD JAR '/x.jar'")]
    [InlineData("WITH x AS (SELECT 1) INSERT OVERWRITE t SELECT * FROM x")]
    public void Databricks_is_deny_by_default(string sql) =>
        ReadOnlySqlGuard.Check(sql, "databricks").Should().NotBeNull();

    [Theory]
    [InlineData("SELECT superhero_name, strength FROM superhero ORDER BY strength DESC LIMIT 10")]
    [InlineData("WITH t AS (SELECT * FROM main.default.superhero) SELECT count(*) FROM t")]
    [InlineData("SELECT upper(name), coalesce(a, 0), date_trunc('month', d) FROM main.default.superhero")]
    [InlineData("SELECT `cache`, `add` FROM t")]
    [InlineData("SELECT ai_score FROM t")]
    [InlineData("SELECT a FROM t WHERE a != 1 AND b % 2 = 0")]
    public void Databricks_plain_reads_still_pass(string sql) =>
        ReadOnlySqlGuard.Check(sql, "databricks").Should().BeNull();

    [Theory]
    [InlineData("SELECT public.my_fn(x) FROM t")]
    [InlineData("SELECT a FROM t WHERE a != 1")]
    [InlineData("SELECT a % 2 FROM t")]
    [InlineData("SELECT a\n% 2 FROM t")]
    public void Other_platforms_keep_qualified_calls_and_operators(string sql)
    {
        ReadOnlySqlGuard.Check(sql, "postgres").Should().BeNull();
        ReadOnlySqlGuard.Check(sql).Should().BeNull();
    }
}
