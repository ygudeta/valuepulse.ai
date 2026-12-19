using FluentAssertions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Repository.Helper;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers (A5, security): on SQL Server (and Snowflake) the run is a transaction that is always rolled back, which
/// does not undo sequences, identity values, remote sources, waits, locks or session state. The lexical guard is the
/// enforcement for those, across dialects, through comment and quoting obfuscation. Pure, so these run without a database.
/// </summary>
public class ReadOnlySqlGuardSideEffectTests
{
    [Theory]
    // sequences: SQL Server / ANSI NEXT VALUE FOR, Oracle and Snowflake seq.NEXTVAL, Postgres nextval/setval
    [InlineData("SELECT NEXT VALUE FOR dbo.order_seq")]
    [InlineData("select next value for order_seq as id from t")]
    [InlineData("SELECT NEXT/**/VALUE/**/FOR [dbo].[order_seq]")]
    [InlineData("SELECT NEXT -- c\n VALUE\n\tFOR s")]
    [InlineData("SELECT NEXT /* a /* nested */ b */ VALUE FOR s")]
    [InlineData("SELECT a, NEXT VALUE FOR s OVER (ORDER BY a) FROM t")]
    [InlineData("SELECT order_seq.NEXTVAL FROM dual")]
    [InlineData("SELECT \"ORDER_SEQ\".\"NEXTVAL\" FROM dual")]
    [InlineData("select my_db.public.seq1.nextval")]
    [InlineData("SELECT nextval('s')")]
    [InlineData("SELECT \"setval\"('s', 1)")]
    // MySQL: LAST_INSERT_ID(expr) sets the session value; locks
    [InlineData("SELECT LAST_INSERT_ID(42)")]
    [InlineData("SELECT last_insert_id /**/ (id + 1) FROM t")]
    [InlineData("SELECT `last_insert_id`(5)")]
    [InlineData("SELECT GET_LOCK('x', 10)")]
    [InlineData("SELECT RELEASE_ALL_LOCKS()")]
    [InlineData("SELECT pg_try_advisory_xact_lock(1)")]
    // SQL Server remote / ad-hoc sources and procedures
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=x;', 'EXEC sp_who')")]
    [InlineData("SELECT * FROM OPENROWSET(BULK 'c:\\x.txt', SINGLE_CLOB) AS f")]
    [InlineData("SELECT * FROM OPENQUERY(remote, 'select 1')")]
    [InlineData("SELECT * FROM [OPENQUERY](remote, 'select 1')")]
    [InlineData("SELECT * FROM OPENDATASOURCE('SQLNCLI', 'Data Source=x').db.dbo.t")]
    [InlineData("SELECT 1 EXEC xp_cmdshell 'dir'")]
    [InlineData("SELECT 1 EXECUTE('delete from t')")]
    [InlineData("SELECT master.dbo.xp_dirtree('c:\\')")]
    [InlineData("SELECT sys.sp_getapplock('r', 'Exclusive')")]
    [InlineData("SELECT * FROM t WHERE x = [sp_x](1)")]
    // T-SQL needs no ';' between statements: a second statement after the SELECT
    [InlineData("SELECT 1 WAITFOR DELAY '00:00:05'")]
    [InlineData("SELECT 1 /**/WAITFOR/**/ TIME '23:00'")]
    [InlineData("SELECT 1 DBCC FREEPROCCACHE")]
    [InlineData("SELECT 1 dbcc/* x */dropcleanbuffers")]
    [InlineData("SELECT 1 KILL 53")]
    [InlineData("SELECT 1 SHUTDOWN WITH NOWAIT")]
    [InlineData("SELECT 1 BACKUP DATABASE db TO DISK = 'c:\\x.bak'")]
    [InlineData("SELECT 1 RESTORE DATABASE db FROM DISK = 'c:\\x.bak'")]
    [InlineData("SELECT 1 DECLARE @x int")]
    [InlineData("SELECT 1 RECONFIGURE")]
    [InlineData("SELECT 1 USE otherdb")]
    [InlineData("SELECT 1 RECEIVE TOP (1) * FROM q")]
    [InlineData("SELECT 1 WHILE 1 = 1 SELECT 2")]
    [InlineData("SELECT 1 OPEN SYMMETRIC KEY k DECRYPTION BY CERTIFICATE c")]
    [InlineData("SELECT 1 OPEN MASTER KEY DECRYPTION BY PASSWORD = 'x'")]
    // variable assignment (T-SQL @x =, MySQL @x :=), stages
    [InlineData("SELECT @x = max(id) FROM t")]
    [InlineData("SELECT TOP 1 @x = id FROM t")]
    [InlineData("SELECT @`x` := 1")]
    [InlineData("SELECT @'x' := 1")]
    [InlineData("SELECT id, @\"rn\" := 1 FROM t")]
    [InlineData("SELECT a := 1")]
    [InlineData("SELECT $1 FROM @my_stage")]
    // SELECT ... INTO and identity tricks
    [InlineData("SELECT * INTO #tmp FROM t")]
    [InlineData("SELECT a /**/INTO/**/ new_t FROM t")]
    [InlineData("SELECT IDENTITY(int, 1, 1) AS id, a INTO copy_t FROM t")]
    [InlineData("SELECT 1 SET IDENTITY_INSERT t ON")]
    [InlineData("SELECT * FROM t WHERE \"identity_insert\" = 1")]
    [InlineData("SELECT 1 BULK INSERT t FROM 'c:\\x.csv'")]
    // Oracle packages with effects outside the transaction
    [InlineData("SELECT dbms_lock.sleep(5) FROM dual")]
    [InlineData("SELECT DBMS_PIPE.RECEIVE_MESSAGE('x', 10) FROM dual")]
    [InlineData("SELECT UTL_HTTP.REQUEST('http://x') FROM dual")]
    [InlineData("SELECT dbms_xmlgen.getxml('delete from t') FROM dual")]
    // Oracle alternative quoting: its own delimiters, so refused rather than tokenized with the plain quote rules
    [InlineData("SELECT q'[ x ]' FROM dual")]
    [InlineData("SELECT Q'{a'b} INTO t' FROM dual")]
    [InlineData("SELECT nq'<x>' FROM dual")]
    [InlineData("SELECT q'!x'; DROP TABLE t; --!' FROM dual")]
    public void Non_transactional_side_effects_are_refused(string sql)
    {
        var why = ReadOnlySqlGuard.Check(sql);
        why.Should().NotBeNull();
        why.Should().StartWith("Only read-only SELECT queries can be verified");
        VerifiedAnswerService.WritesOrLocks(sql).Should().BeTrue();
    }

    [Theory]
    [InlineData("SELECT next_value, value_for, nextvalue FROM t")]
    [InlineData("SELECT 'NEXT VALUE FOR s' AS note FROM t")]
    [InlineData("SELECT \"next value for\" FROM t")]
    [InlineData("SELECT a FROM t -- NEXT VALUE FOR s\n")]
    [InlineData("SELECT a /* NEXT VALUE FOR s; waitfor delay */ FROM t")]
    [InlineData("SELECT next, value FROM t")]
    [InlineData("SELECT a FROM t ORDER BY a OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY")]
    [InlineData("SELECT order_seq.CURRVAL FROM dual")]
    [InlineData("SELECT LAST_INSERT_ID()")]
    [InlineData("SELECT last_insert_id ( ) AS id")]
    [InlineData("SELECT @@VERSION, @@SPID")]
    [InlineData("SELECT to_tsvector(body) @@ to_tsquery('cat') FROM docs")]
    [InlineData("SELECT * FROM t WHERE tags @> ARRAY['a'] AND x::int = 1")]
    [InlineData("SELECT * FROM t USE INDEX (ix_a) WHERE a = 1")]
    [InlineData("SELECT open, close, \"use\", \"kill\" FROM prices ORDER BY open DESC")]
    [InlineData("SELECT waitfor_ms, dbcc_count, openrowset_note FROM t")]
    [InlineData("SELECT 'OPENQUERY(x, ''y'')', 'EXEC xp_cmdshell' FROM t")]
    [InlineData("SELECT a, b INTO_count FROM t")]
    [InlineData("SELECT sp_name, xp_level FROM t")]
    [InlineData("SELECT q.a, q 'x' FROM t q WHERE q.b = 'it''s'")]
    public void Look_alikes_are_accepted(string sql)
    {
        ReadOnlySqlGuard.Check(sql).Should().BeNull();
        VerifiedAnswerService.WritesOrLocks(sql).Should().BeFalse();
    }

    [Fact]
    public void Next_value_for_is_named_in_the_reason() =>
        ReadOnlySqlGuard.Check("SELECT NEXT VALUE FOR s").Should().Contain("next value for");

    [Fact]
    public void Sql_server_plan_says_the_guard_enforces_what_rollback_does_not_undo()
    {
        ReadOnlyExecution.SqlServer.Mode.Should().Be(ReadOnlyEnforcement.RollbackOnlyTransaction);
        ReadOnlyExecution.SqlServer.Note.Should().Contain("NEXT VALUE FOR").And.Contain("ReadOnlySqlGuard");
    }
}
