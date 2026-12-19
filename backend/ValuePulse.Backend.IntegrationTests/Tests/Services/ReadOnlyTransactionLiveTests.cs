using System.Data.Common;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using MySql.Data.MySqlClient;
using Npgsql;
using Oracle.ManagedDataAccess.Client;
using ValuePulse.Backend.Repository.Helper;
using Xunit.Abstractions;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers (A5, security): on the local sample databases, a write inside a read-only run is refused by the engine
/// itself (Postgres, MySQL, Oracle) or undone (SQL Server). Each runs only when its password is in the environment
/// (LDB_PG, LDB_MY, LDB_OR, LDB_MS, as the local setup tests use; user appuser unless LDB_*_USER says otherwise) and
/// passes without doing anything otherwise. Writes are zero-row INSERT … SELECT … WHERE 1=0 (Oracle: a row lock on dual)
/// inside the read-only scope, which is always rolled back: nothing in the sample databases changes.
/// </summary>
public class ReadOnlyTransactionLiveTests
{
    private readonly ITestOutputHelper _out;
    public ReadOnlyTransactionLiveTests(ITestOutputHelper output) => _out = output;

    private (string User, string Password)? Creds(string key)
    {
        var pass = Environment.GetEnvironmentVariable(key);
        if (string.IsNullOrEmpty(pass)) { _out.WriteLine($"{key} not set: live check skipped"); return null; }
        return (Environment.GetEnvironmentVariable(key + "_USER") ?? "appuser", pass);
    }

    private static async Task<object?> ScalarAsync(DbConnection c, string sql, ReadOnlyScope? scope = null)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        scope?.Enlist(cmd);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task<Exception?> WriteInsideAsync(DbConnection c, ReadOnlyPlan plan, string write)
    {
        await using var scope = await ReadOnlyExecution.BeginAsync(c, plan, true, CancellationToken.None);
        try
        {
            await using var cmd = scope.Enlist(c.CreateCommand());
            cmd.CommandText = write;
            await cmd.ExecuteNonQueryAsync();
            return null;
        }
        catch (DbException ex) { return ex; }
    }

    [Fact]
    public async Task MySql_refuses_an_insert_inside_a_verified_run()
    {
        if (Creds("LDB_MY") is not { } c) return;
        await using var conn = new MySqlConnection($"Server=127.0.0.1;Port=3307;Database={Environment.GetEnvironmentVariable("LDB_MY_DB") ?? "superhero"};Uid={c.User};Pwd={c.Password};SslMode=Disabled;AllowPublicKeyRetrieval=True;");
        await conn.OpenAsync();
        var table = (string?)await ScalarAsync(conn, "SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE' LIMIT 1");
        table.Should().NotBeNull();

        var error = await WriteInsideAsync(conn, ReadOnlyExecution.MySql, $"INSERT INTO `{table}` SELECT * FROM `{table}` WHERE 1 = 0");
        _out.WriteLine(error?.Message ?? "no error");
        error.Should().NotBeNull();
        error!.Message.Should().ContainEquivalentOf("READ ONLY");

        // the session is out of the transaction again (pooled connections must not stay read-only)
        (await ScalarAsync(conn, "SELECT 1")).Should().NotBeNull();
    }

    [Fact]
    public async Task Postgres_refuses_an_insert_inside_a_verified_run()
    {
        if (Creds("LDB_PG") is not { } c) return;
        await using var conn = new NpgsqlConnection($"Host=127.0.0.1;Port=5434;Database={Environment.GetEnvironmentVariable("LDB_PG_DB") ?? "superhero"};Username={c.User};Password={c.Password}");
        await conn.OpenAsync();
        var table = (string?)await ScalarAsync(conn, "SELECT format('%I.%I', schemaname, tablename) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') LIMIT 1");
        table.Should().NotBeNull();

        var error = await WriteInsideAsync(conn, ReadOnlyExecution.Postgres, $"INSERT INTO {table} SELECT * FROM {table} WHERE 1 = 0");
        _out.WriteLine(error?.Message ?? "no error");
        error.Should().BeOfType<PostgresException>().Which.SqlState.Should().Be("25006");
    }

    [Fact]
    public async Task Oracle_refuses_a_row_lock_inside_a_verified_run()
    {
        if (Creds("LDB_OR") is not { } c) return;
        await using var conn = new OracleConnection($"User Id={c.User};Password={c.Password};Data Source=127.0.0.1:1521/{Environment.GetEnvironmentVariable("LDB_OR_DB") ?? "FREEPDB1"}");
        await conn.OpenAsync();
        // appuser owns no tables: a row lock is refused in a READ ONLY transaction with the same error as DML
        var error = await WriteInsideAsync(conn, ReadOnlyExecution.Oracle, "SELECT 1 FROM dual FOR UPDATE");
        _out.WriteLine(error?.Message ?? "no error");
        error.Should().NotBeNull();
        error!.Message.Should().Contain("ORA-01456");
    }

    [Fact]
    public async Task SqlServer_runs_inside_a_transaction_that_is_rolled_back()
    {
        if (Creds("LDB_MS") is not { } c) return;
        await using var conn = new SqlConnection($"Server=127.0.0.1,1433;Database={Environment.GetEnvironmentVariable("LDB_MS_DB") ?? "appdb"};User Id={c.User};Password={c.Password};Encrypt=False");
        await conn.OpenAsync();
        await using (var scope = await ReadOnlyExecution.BeginAsync(conn, ReadOnlyExecution.SqlServer, true, CancellationToken.None))
        {
            Convert.ToInt32(await ScalarAsync(conn, "SELECT @@TRANCOUNT", scope)).Should().Be(1);
        }
        Convert.ToInt32(await ScalarAsync(conn, "SELECT @@TRANCOUNT")).Should().Be(0);
    }
}
