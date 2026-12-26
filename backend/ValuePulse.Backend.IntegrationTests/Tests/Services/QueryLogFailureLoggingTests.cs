using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// P12261: when the QueryLog entry cannot be written after a query (SQL parse failure, graph store down), MySQL and
/// Databricks wrote "[LOGGING ERROR]" to Console.Error. It must reach the app logger as one warning with the exception.
/// The graph service is null here, so the QueryLog write throws; the SQL parse service answers 500.
/// </summary>
[Collection("QueryAuditSink")]
public class QueryLogFailureLoggingTests
{
    private sealed class FailingSqlGlot : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.Contains("query-safe"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"is_read_only\":true}", Encoding.UTF8, "application/json")
                });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private static SqlGlotClient SqlGlot() =>
        new(new HttpClient(new FailingSqlGlot()) { BaseAddress = new Uri("http://sqlglot.test") },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlGlotClient>.Instance);

    private static ConnectionDB Connection(string platform) => new()
    {
        Id = 7,
        CompanyId = 3,
        PlatformName = platform,
        // nothing listens here: the query itself fails fast, the QueryLog write then fails too
        Resource = new ResourceDetailPost { Host = "127.0.0.1", Port = 1, Database = "factory-test", Cluster = "factory-test-warehouse" },
        Auth = new ConnectionFullAuth { Credentials = new Credentials { Username = "factory-test-user", Password = "factory-test-token" } }
    };

    private static QueryRequestModel Request() => new() { Input = "SELECT 1 AS n", UserId = "factory-test-user" };

    private static async Task<(string Captured, string Error)> CaptureConsoleError(Func<Task> act)
    {
        var original = Console.Error;
        var writer = new StringWriter();
        Console.SetError(writer);
        try { await act(); }
        finally { Console.SetError(original); }
        return (writer.ToString(), writer.ToString());
    }

    [Fact]
    public async Task MySql_query_log_failure_goes_to_the_logger_as_one_warning_with_the_exception()
    {
        var logger = new CapturingLogger<MySQLRepository>();
        var repo = new MySQLRepository(null!, null!, null!, logger, SqlGlot(), null!);
        QueryModel? model = null;

        var (console, _) = await CaptureConsoleError(async () =>
            model = await repo.ExecuteMySqlQueryAsync(Connection("mysql"), Request(), CancellationToken.None));

        model.Should().NotBeNull();
        var entries = logger.Entries.Where(e => e.Message.Contains("Failed to write QueryLog entry")).ToList();
        entries.Should().ContainSingle();
        entries[0].Level.Should().Be(LogLevel.Warning);
        entries[0].Exception.Should().NotBeNull();
        entries[0].Message.Should().Contain("mysql").And.NotContain("SELECT 1").And.NotContain("factory-test-token");
        console.Should().NotContain("[LOGGING ERROR]");
    }

    [Fact]
    public async Task Databricks_query_log_failure_goes_to_the_logger_as_one_warning_with_the_exception()
    {
        var logger = new CapturingLogger<DatabricksRepository>();
        var repo = new DatabricksRepository(null!, null!, null!, logger, SqlGlot());
        var connection = Connection("databricks");
        connection.Resource.Host = "http://127.0.0.1:1";
        QueryModel? model = null;

        var (console, _) = await CaptureConsoleError(async () =>
            model = await repo.ExecuteQueryWithoutPaging(connection, Request(), CancellationToken.None));

        model.Should().NotBeNull();
        var entries = logger.Entries.Where(e => e.Message.Contains("Failed to write QueryLog entry")).ToList();
        entries.Should().ContainSingle();
        entries[0].Level.Should().Be(LogLevel.Warning);
        entries[0].Exception.Should().NotBeNull();
        entries[0].Message.Should().Contain("databricks").And.NotContain("SELECT 1").And.NotContain("factory-test-token");
        console.Should().NotContain("[LOGGING ERROR]");
    }
}
