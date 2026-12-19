using System.Data.Common;

namespace ValuePulse.Backend.Repository.Helper;

/// <summary>How the database itself keeps a read-only run (verified answers' stored SQL) from writing.</summary>
public enum ReadOnlyEnforcement
{
    /// <summary>No engine-level enforcement exists or is implemented: the run is refused (fail closed).</summary>
    None,
    /// <summary>A real READ ONLY transaction (the engine refuses writes), always rolled back.</summary>
    ReadOnlyTransaction,
    /// <summary>No read-only transaction mode in the engine: the run is inside a transaction that is always rolled back.</summary>
    RollbackOnlyTransaction,
    /// <summary>A dry run first; only a statement the engine itself classifies as SELECT is run.</summary>
    DryRunStatementType,
    /// <summary>
    /// No engine-level mechanism at all: allowed only behind the lexical guard plus a strict (fail-closed) sqlglot parse in
    /// the platform's own dialect. Listed explicitly; any platform not listed is <see cref="None"/>.
    /// </summary>
    GuardOnly,
    /// <summary>The engine has no transactions, but refuses writes for a query sent with a read-only setting (ClickHouse readonly=1).</summary>
    QuerySetting,
}

/// <summary>
/// What a read-only run does on one platform: the enforcement, the sqlglot dialect of its strict check, and the statements
/// issued around the query (inside an ADO.NET transaction when <see cref="AdoTransaction"/>, otherwise raw).
/// </summary>
public sealed record ReadOnlyPlan(
    string Platform,
    ReadOnlyEnforcement Mode,
    string Dialect,
    bool AdoTransaction,
    IReadOnlyList<string> BeginStatements,
    IReadOnlyList<string> EndStatements,
    string Note);

/// <summary>
/// Defence in depth for SQL that is run for other people (verified answers): besides the lexical guard and the strict
/// sqlglot check, each engine enforces read-only with its own mechanism where one exists, and a platform without one is
/// either explicitly guard-only or refused. Pure and connection-agnostic so the plans can be tested without a database.
/// </summary>
public static class ReadOnlyExecution
{
    private static readonly string[] NoStatements = Array.Empty<string>();

    public static readonly ReadOnlyPlan Postgres = new("postgres", ReadOnlyEnforcement.ReadOnlyTransaction, "postgres", true,
        new[] { "SET TRANSACTION READ ONLY" }, NoStatements,
        "BEGIN; SET TRANSACTION READ ONLY; query; ROLLBACK. The server refuses any write (25006).");

    public static readonly ReadOnlyPlan MySql = new("mysql", ReadOnlyEnforcement.ReadOnlyTransaction, "mysql", false,
        new[] { "START TRANSACTION READ ONLY" }, new[] { "ROLLBACK" },
        "START TRANSACTION READ ONLY; query; ROLLBACK. The server refuses writes to non-temporary tables (1792).");

    public static readonly ReadOnlyPlan Oracle = new("oracledb", ReadOnlyEnforcement.ReadOnlyTransaction, "oracle", true,
        new[] { "SET TRANSACTION READ ONLY" }, NoStatements,
        "SET TRANSACTION READ ONLY as the first statement of the transaction; query; ROLLBACK. DML is refused (ORA-01456).");

    public static readonly ReadOnlyPlan SqlServer = new("mssql", ReadOnlyEnforcement.RollbackOnlyTransaction, "tsql", true,
        NoStatements, NoStatements,
        "SQL Server has no read-only transaction: BEGIN TRAN; query; ROLLBACK always. DML and most DDL are undone; " +
        "SQL Server has no session option that forbids side effects, so non-transactional ones (NEXT VALUE FOR and other " +
        "sequence calls, identity values, OPENROWSET/OPENQUERY, xp_/sp_ procedures, WAITFOR, DBCC, KILL, BACKUP, Service Broker, " +
        "variables, SELECT INTO) are enforced by the lexical guard (ReadOnlySqlGuard), which refuses them before anything runs.");

    public static readonly ReadOnlyPlan Snowflake = new("snowflake", ReadOnlyEnforcement.RollbackOnlyTransaction, "snowflake", true,
        NoStatements, NoStatements,
        "Snowflake has no read-only transaction: BEGIN; query; ROLLBACK always, through the driver (one statement per call). " +
        "DDL commits implicitly and is not undone, so DDL is left to the guard and the strict parse, which refuse it.");

    public static readonly ReadOnlyPlan BigQuery = new("bigquery", ReadOnlyEnforcement.DryRunStatementType, "bigquery", false,
        NoStatements, NoStatements,
        "A dry run first: the job's statementType must be SELECT (scripts, DML and DDL are refused before anything runs).");

    public static readonly ReadOnlyPlan Databricks = new("databricks", ReadOnlyEnforcement.GuardOnly, "databricks", false,
        NoStatements, NoStatements,
        "The statement execution API has no read-only transaction or dry run: guard-only, i.e. the lexical guard plus a " +
        "strict sqlglot parse in the databricks dialect, with no fallback when the parser is unavailable.");

    /// <summary>MariaDB speaks the MySQL protocol and has START TRANSACTION READ ONLY (10.0+): same plan, own platform name.</summary>
    public static readonly ReadOnlyPlan MariaDb = new("mariadb", ReadOnlyEnforcement.ReadOnlyTransaction, "mysql", false,
        new[] { "START TRANSACTION READ ONLY" }, new[] { "ROLLBACK" },
        "START TRANSACTION READ ONLY; query; ROLLBACK. The server refuses writes to non-temporary tables (1792).");

    /// <summary>
    /// ClickHouse has no transactions to make read-only, but a query sent with the setting readonly=1 is refused by the server
    /// if it would write or change a setting. Every ClickHouse run (not only verified answers) sends it.
    /// </summary>
    public static readonly ReadOnlyPlan ClickHouse = new("clickhouse", ReadOnlyEnforcement.QuerySetting, "clickhouse", false,
        NoStatements, NoStatements,
        "The query is sent with the setting readonly=2: the server refuses INSERT, DDL and any other write (error 164) and the setting can't be lowered. " +
        "Together with the lexical guard (one statement, SELECT/WITH only, no table functions that reach files, URLs or other servers).");

    /// <summary>The plan for a connection platform name, or null when the platform has no read-only run (refuse it).</summary>
    public static ReadOnlyPlan? PlanFor(string? platform) => platform?.Trim().ToLowerInvariant() switch
    {
        "postgres" or "postgresql" => Postgres,
        "mysql" => MySql,
        "mariadb" => MariaDb,
        "clickhouse" => ClickHouse,
        "oracledb" or "oracle" => Oracle,
        "mssql" or "sqlserver" => SqlServer,
        "snowflake" => Snowflake,
        "bigquery" => BigQuery,
        "databricks" => Databricks,
        _ => null,
    };

    /// <summary>Why a read-only run can't happen on this platform; null when it can.</summary>
    public static string? RefusalFor(string? platform) => PlanFor(platform) == null
        ? $"Verified answers can't run on {(string.IsNullOrWhiteSpace(platform) ? "this source" : platform)}: it has no read-only enforcement, so the SQL wasn't run."
        : null;

    /// <summary>BigQuery: only a dry run that the engine classifies as a plain SELECT may run.</summary>
    public static bool BigQueryStatementAllowed(string? statementType) =>
        string.Equals(statementType?.Trim(), "SELECT", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Opens the read-only scope on an open connection. Commands run inside it must be passed to
    /// <see cref="ReadOnlyScope.Enlist"/>; disposing it always rolls back. With <paramref name="readOnly"/> false it is a no-op.
    /// Throws for a plan that has no transaction to open (BigQuery, Databricks, None): those are enforced elsewhere.
    /// </summary>
    public static async Task<ReadOnlyScope> BeginAsync(DbConnection connection, ReadOnlyPlan plan, bool readOnly, CancellationToken cancellationToken)
    {
        if (!readOnly) return ReadOnlyScope.Off;
        if (plan.Mode is not (ReadOnlyEnforcement.ReadOnlyTransaction or ReadOnlyEnforcement.RollbackOnlyTransaction))
            throw new InvalidOperationException($"No read-only transaction for {plan.Platform}.");

        var tx = plan.AdoTransaction ? await connection.BeginTransactionAsync(cancellationToken) : null;
        var scope = new ReadOnlyScope(connection, tx, plan.EndStatements);
        try
        {
            foreach (var sql in plan.BeginStatements)
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                cmd.Transaction = tx;
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch
        {
            await scope.DisposeAsync();
            throw;
        }
        return scope;
    }
}

/// <summary>An open read-only scope: commands are enlisted in its transaction, and disposing it always rolls back.</summary>
public sealed class ReadOnlyScope : IAsyncDisposable
{
    public static readonly ReadOnlyScope Off = new(null, null, Array.Empty<string>());

    private readonly DbConnection? _connection;
    private readonly IReadOnlyList<string> _end;
    private bool _done;

    internal ReadOnlyScope(DbConnection? connection, DbTransaction? transaction, IReadOnlyList<string> end)
    {
        _connection = connection;
        Transaction = transaction;
        _end = end;
    }

    public DbTransaction? Transaction { get; }

    public bool Active => _connection != null;

    public T Enlist<T>(T command) where T : DbCommand
    {
        if (Transaction != null) command.Transaction = Transaction;
        return command;
    }

    public async ValueTask DisposeAsync()
    {
        if (_done || _connection == null) return;
        _done = true;
        if (Transaction != null)
        {
            // never commit: whatever the query did is undone; a failed rollback leaves the transaction to die with the session
            try { await Transaction.RollbackAsync(); } catch { }
            await Transaction.DisposeAsync();
        }
        foreach (var sql in _end)
        {
            try
            {
                await using var cmd = _connection.CreateCommand();
                cmd.CommandText = sql;
                await cmd.ExecuteNonQueryAsync();
            }
            catch { }
        }
    }
}
