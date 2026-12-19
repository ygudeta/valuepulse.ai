using System.Data;
using System.Data.Common;
using FluentAssertions;
using ValuePulse.Backend.Repository.Helper;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers (A5, security, defence in depth): every platform that verified SQL can reach either enforces read-only
/// in the engine (read-only transaction, rollback-only transaction, BigQuery dry-run statement type), is explicitly
/// guard-only (Databricks), or is refused. The statements issued around the query are checked on a recording connection.
/// </summary>
public class ReadOnlyExecutionPlanTests
{
    // ---- a connection that records what would be sent to the server ----
    private sealed class RecordingConnection : DbConnection
    {
        public List<string> Log { get; } = new();
        public string? FailOn { get; set; }
        [System.Diagnostics.CodeAnalysis.AllowNull] public override string ConnectionString { get; set; } = "";
        public override string Database => "db";
        public override string DataSource => "src";
        public override string ServerVersion => "1";
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) { Log.Add("BEGIN"); return new RecordingTx(this); }
        protected override DbCommand CreateDbCommand() => new RecordingCommand(this);
    }

    private sealed class RecordingTx : DbTransaction
    {
        private readonly RecordingConnection _c;
        public RecordingTx(RecordingConnection c) => _c = c;
        public override IsolationLevel IsolationLevel => IsolationLevel.Unspecified;
        protected override DbConnection DbConnection => _c;
        public override void Commit() => _c.Log.Add("COMMIT");
        public override void Rollback() => _c.Log.Add("ROLLBACK");
    }

    private sealed class RecordingCommand : DbCommand
    {
        private readonly RecordingConnection _c;
        public RecordingCommand(RecordingConnection c) => _c = c;
        [System.Diagnostics.CodeAnalysis.AllowNull] public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get => _c; set { } }
        protected override DbParameterCollection DbParameterCollection => throw new NotSupportedException();
        protected override DbTransaction? DbTransaction { get; set; }
        public override void Cancel() { }
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => throw new NotSupportedException();
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
        public override object? ExecuteScalar() => Run();
        public override int ExecuteNonQuery() { Run(); return 0; }
        private object? Run()
        {
            _c.Log.Add(CommandText + (DbTransaction != null ? " [tx]" : ""));
            if (_c.FailOn != null && CommandText == _c.FailOn) throw new InvalidOperationException("cannot execute in a read-only transaction");
            return null;
        }
    }

    private static async Task<List<string>> RunAsync(string platform, bool readOnly, string query = "QUERY", string? failOn = null)
    {
        var conn = new RecordingConnection { FailOn = failOn };
        var plan = ReadOnlyExecution.PlanFor(platform)!;
        try
        {
            await using var scope = await ReadOnlyExecution.BeginAsync(conn, plan, readOnly, CancellationToken.None);
            await using var cmd = scope.Enlist(conn.CreateCommand());
            cmd.CommandText = query;
            await cmd.ExecuteNonQueryAsync();
        }
        catch (InvalidOperationException) { }
        return conn.Log;
    }

    // ---- engine-level wrappers per platform ----

    [Theory]
    [InlineData("postgres")]
    [InlineData("postgresql")]
    [InlineData("PostgreSQL")]
    public async Task Postgres_runs_in_a_read_only_transaction_that_is_rolled_back(string platform)
    {
        ReadOnlyExecution.PlanFor(platform)!.Mode.Should().Be(ReadOnlyEnforcement.ReadOnlyTransaction);
        (await RunAsync(platform, true)).Should().Equal("BEGIN", "SET TRANSACTION READ ONLY [tx]", "QUERY [tx]", "ROLLBACK");
    }

    [Fact]
    public async Task MySql_starts_a_read_only_transaction_and_rolls_it_back()
    {
        ReadOnlyExecution.PlanFor("mysql")!.Mode.Should().Be(ReadOnlyEnforcement.ReadOnlyTransaction);
        (await RunAsync("mysql", true)).Should().Equal("START TRANSACTION READ ONLY", "QUERY", "ROLLBACK");
    }

    [Theory]
    [InlineData("oracledb")]
    [InlineData("oracle")]
    public async Task Oracle_sets_the_transaction_read_only_first_and_rolls_it_back(string platform)
    {
        ReadOnlyExecution.PlanFor(platform)!.Mode.Should().Be(ReadOnlyEnforcement.ReadOnlyTransaction);
        (await RunAsync(platform, true)).Should().Equal("BEGIN", "SET TRANSACTION READ ONLY [tx]", "QUERY [tx]", "ROLLBACK");
    }

    [Theory]
    [InlineData("mssql")]
    [InlineData("sqlserver")]
    [InlineData("snowflake")]
    public async Task Engines_without_a_read_only_mode_run_in_a_transaction_that_is_always_rolled_back(string platform)
    {
        ReadOnlyExecution.PlanFor(platform)!.Mode.Should().Be(ReadOnlyEnforcement.RollbackOnlyTransaction);
        (await RunAsync(platform, true)).Should().Equal("BEGIN", "QUERY [tx]", "ROLLBACK");
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("oracledb")]
    [InlineData("mssql")]
    [InlineData("snowflake")]
    public async Task A_failing_statement_is_still_rolled_back_and_never_committed(string platform)
    {
        var log = await RunAsync(platform, true, "INSERT INTO t VALUES (1)", failOn: "INSERT INTO t VALUES (1)");
        log.Should().NotContain("COMMIT");
        log.Last().Should().Be("ROLLBACK");
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("oracledb")]
    [InlineData("mssql")]
    [InlineData("snowflake")]
    public async Task Without_the_flag_nothing_is_wrapped(string platform) =>
        (await RunAsync(platform, false)).Should().Equal("QUERY");

    [Fact]
    public async Task A_failing_read_only_setup_rolls_back_and_the_query_never_runs()
    {
        var conn = new RecordingConnection { FailOn = "SET TRANSACTION READ ONLY" };
        var act = () => ReadOnlyExecution.BeginAsync(conn, ReadOnlyExecution.Postgres, true, CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>();
        conn.Log.Should().Equal("BEGIN", "SET TRANSACTION READ ONLY [tx]", "ROLLBACK");
    }

    // ---- BigQuery: engine classification from a dry run ----

    [Fact]
    public void BigQuery_uses_a_dry_run_statement_type_check()
    {
        ReadOnlyExecution.PlanFor("bigquery")!.Mode.Should().Be(ReadOnlyEnforcement.DryRunStatementType);
    }

    [Theory]
    [InlineData("SELECT", true)]
    [InlineData("select", true)]
    [InlineData("INSERT", false)]
    [InlineData("UPDATE", false)]
    [InlineData("DELETE", false)]
    [InlineData("MERGE", false)]
    [InlineData("SCRIPT", false)]
    [InlineData("CREATE_TABLE_AS_SELECT", false)]
    [InlineData("CALL", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void BigQuery_runs_only_what_the_engine_classifies_as_SELECT(string? statementType, bool allowed) =>
        ReadOnlyExecution.BigQueryStatementAllowed(statementType).Should().Be(allowed);

    // ---- guard-only and refused platforms ----

    [Fact]
    public void Databricks_is_explicitly_guard_only_with_a_strict_parse_in_its_own_dialect()
    {
        var plan = ReadOnlyExecution.PlanFor("databricks")!;
        plan.Mode.Should().Be(ReadOnlyEnforcement.GuardOnly);
        plan.Dialect.Should().Be("databricks");
        ReadOnlyExecution.RefusalFor("databricks").Should().BeNull();
    }

    [Fact]
    public async Task No_transaction_can_be_opened_for_a_platform_without_one()
    {
        foreach (var plan in new[] { ReadOnlyExecution.BigQuery, ReadOnlyExecution.Databricks })
        {
            var act = () => ReadOnlyExecution.BeginAsync(new RecordingConnection(), plan, true, CancellationToken.None);
            await act.Should().ThrowAsync<InvalidOperationException>();
        }
    }

    [Theory]
    [InlineData("trino")]
    [InlineData("spark")]
    [InlineData("duckdb")]
    [InlineData("redshift")]
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_platform_is_refused(string? platform)
    {
        ReadOnlyExecution.PlanFor(platform).Should().BeNull();
        ReadOnlyExecution.RefusalFor(platform).Should().Contain("can't run").And.Contain("read-only enforcement");
    }

    [Fact]
    public void Every_supported_platform_has_a_strict_check_dialect_and_an_explicit_mode()
    {
        foreach (var p in new[] { "postgres", "postgresql", "mysql", "oracledb", "mssql", "sqlserver", "snowflake", "bigquery", "databricks" })
        {
            var plan = ReadOnlyExecution.PlanFor(p)!;
            plan.Mode.Should().NotBe(ReadOnlyEnforcement.None, p);
            plan.Dialect.Should().NotBeNullOrWhiteSpace(p);
        }
    }
}
