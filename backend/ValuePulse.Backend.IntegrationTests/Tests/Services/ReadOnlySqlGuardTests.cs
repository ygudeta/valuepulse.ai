using FluentAssertions;
using ValuePulse.Backend.API.Hubs;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers (A5, security): stored SQL is run verbatim for every asker, so the read-only check must see through
/// comments, quotes and statement separators. Pure, so these run without a database.
/// </summary>
public class ReadOnlySqlGuardTests
{
    [Theory]
    // comment-obfuscated writes and statement separators
    [InlineData("SELECT 1; /**/DELETE/**/ FROM x")]
    [InlineData("SELECT 1 -- \n; drop table t")]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1--1 INTO OUTFILE '/tmp/x'")]
    [InlineData("SELECT 1--1 INTO DUMPFILE '/tmp/x'")]
    [InlineData("SELECT 1;;DELETE FROM t;")]
    [InlineData("select pg_/**/sleep(5)")]
    [InlineData("select sleep/**/(5)")]
    [InlineData("SELECT 1 /* /* */ ; DELETE FROM t */")]
    [InlineData("SELECT 1 /*! ; DELETE FROM t */")]
    // quotes that would hide a call from a naive comment/string stripper
    [InlineData("SELECT '--', pg_sleep(5)")]
    [InlineData("SELECT '/*', pg_sleep(5), '*/'")]
    [InlineData("SELECT E'\\'', pg_sleep(5) --'")]
    [InlineData("SELECT \"pg_sleep\"(5)")]
    [InlineData("SELECT \"pg_catalog\".\"pg_sleep\"(5)")]
    [InlineData("SELECT $$ x $$, pg_sleep(5)")]
    [InlineData("SELECT [a'], xp_cmdshell('dir'), [']")]
    [InlineData("SELECT U&\"\\0070g_sleep\"(5)")]
    // writes, locks and side-effect functions inside an otherwise plain read
    [InlineData("WITH d AS (DELETE FROM t RETURNING *) SELECT * FROM d")]
    [InlineData("WITH s AS (SELECT 1) INSERT INTO t SELECT * FROM s")]
    [InlineData("SELECT * INTO copy_t FROM t")]
    [InlineData("SELECT * FROM t FOR SHARE")]
    [InlineData("SELECT * FROM t FOR NO KEY UPDATE")]
    [InlineData("SELECT query_to_xml('delete from t', true, true, '')")]
    [InlineData("SELECT * FROM dblink('host=x', 'select 1') AS r(a int)")]
    [InlineData("SELECT lo_import('/etc/passwd')")]
    [InlineData("SELECT pg_read_file('/etc/passwd')")]
    [InlineData("SELECT pg_terminate_backend(123)")]
    [InlineData("SELECT set_config('role', 'admin', false)")]
    [InlineData("SELECT nextval('s'), setval('s', 1)")]
    [InlineData("SELECT pg_advisory_lock(1)")]
    [InlineData("SELECT system$cancel_all_queries(1)")]
    // not a SELECT at all
    [InlineData("DELETE FROM t")]
    [InlineData("COPY t TO PROGRAM 'rm -rf /'")]
    [InlineData("CALL do_things()")]
    [InlineData("DO $$ BEGIN PERFORM 1; END $$")]
    [InlineData("SET role admin")]
    [InlineData("EXPLAIN ANALYZE DELETE FROM t")]
    [InlineData("CREATE TABLE x AS SELECT 1")]
    // unreadable under every quoting rule
    [InlineData("SELECT 'never closed")]
    [InlineData("SELECT 1 /* never closed")]
    public void Unsafe_sql_is_refused(string sql)
    {
        var why = ReadOnlySqlGuard.Check(sql);
        why.Should().NotBeNull();
        why.Should().StartWith("Only read-only SELECT queries can be verified");
        VerifiedAnswerService.WritesOrLocks(sql).Should().BeTrue();
    }

    [Theory]
    [InlineData("SELECT superhero_name, strength FROM superhero ORDER BY strength DESC LIMIT 10")]
    [InlineData("select 1;")]
    [InlineData("  SELECT 1 ; ;  ")]
    [InlineData("WITH t AS (SELECT * FROM superhero) SELECT count(*) FROM t")]
    [InlineData("(SELECT 1) UNION ALL (SELECT 2)")]
    [InlineData("SELECT 'a;b' AS t, 'delete from x; drop table y' AS note")]
    [InlineData("SELECT 1 -- ; delete from t\n")]
    [InlineData("SELECT /* insert; update */ 1")]
    [InlineData("SELECT \"update_count\", updated_at, offset_days FROM t WHERE name = 'O''Brien'")]
    [InlineData("SELECT x FROM t WHERE created_at > now() - interval '7 days' AND tags[1] = $1")]
    [InlineData("SELECT * FROM t FOR SYSTEM_TIME AS OF '2026-01-01'")]
    [InlineData("SELECT replace(name, 'a', 'b'), lower(\"Name\") FROM `proj.ds.t`")]
    public void Plain_reads_are_accepted(string sql)
    {
        ReadOnlySqlGuard.Check(sql).Should().BeNull();
        VerifiedAnswerService.WritesOrLocks(sql).Should().BeFalse();
    }

    [Fact]
    public void Multiple_statements_get_a_clear_reason() =>
        ReadOnlySqlGuard.Check("SELECT 1; SELECT 2").Should().Contain("one statement");

    [Fact]
    public void The_refused_name_is_named() =>
        ReadOnlySqlGuard.Check("select pg_sleep(1)").Should().Contain("pg_sleep");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(";")]
    [InlineData("-- only a comment")]
    public void Empty_sql_asks_for_sql(string? sql) => ReadOnlySqlGuard.Check(sql).Should().Be("Write the SQL first.");
}
