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
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// P12231: DatabricksRepository.ExecuteQueryWithoutPaging used to swallow every failure (warehouse error and the
/// "Unsafe SQL query" guard) without telling the caller. These tests drive it with a fake SQL-safety service and
/// an unreachable warehouse, so no Databricks login or network is needed.
/// </summary>
[Collection("QueryAuditSink")]
public class DatabricksWithoutPagingErrorTests
{
    // answers /query-safe with the given verdict; /transpile fails (the client then falls back to the original SQL)
    private sealed class FakeSqlGlot : HttpMessageHandler
    {
        private readonly bool _readOnly;
        public FakeSqlGlot(bool readOnly) => _readOnly = readOnly;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.Contains("query-safe"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{{\"is_read_only\":{(_readOnly ? "true" : "false")}}}", Encoding.UTF8, "application/json")
                });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    private sealed class CapturingLogger : ILogger<DatabricksRepository>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    private static DatabricksRepository Repo(bool readOnly, CapturingLogger logger) =>
        new(null!, null!, null!, logger,
            new SqlGlotClient(new HttpClient(new FakeSqlGlot(readOnly)) { BaseAddress = new Uri("http://sqlglot.test") },
                Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlGlotClient>.Instance));

    private static ConnectionDB Connection() => new()
    {
        Id = 7,
        CompanyId = 3,
        // nothing listens here: the warehouse call fails with a connection error
        Resource = new ResourceDetailPost { Host = "http://127.0.0.1:1", Cluster = "factory-test-warehouse" },
        Auth = new ConnectionFullAuth { Credentials = new Credentials { Password = "factory-test-token" } }
    };

    private static QueryRequestModel Request() => new() { Input = "SELECT 1 AS n", UserId = "factory-test-user" };

    [Fact]
    public async Task Blocked_query_reports_failure_and_reason()
    {
        var logger = new CapturingLogger();
        var model = await Repo(readOnly: false, logger).ExecuteQueryWithoutPaging(Connection(), Request(), CancellationToken.None);

        model.Success.Should().BeFalse();
        model.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        model.ErrorMessage!.ToLowerInvariant().Should().Contain("blocked");
        model.Output.Should().BeNull();
    }

    [Fact]
    public async Task Warehouse_failure_reports_failure_reason_and_timings()
    {
        var logger = new CapturingLogger();
        var model = await Repo(readOnly: true, logger).ExecuteQueryWithoutPaging(Connection(), Request(), CancellationToken.None);

        model.Success.Should().BeFalse();
        model.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        model.EndTimeUtc.Should().BeAfter(model.StartTimeUtc.AddTicks(-1));
        model.ExecutionTimeMs.Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task Failure_is_logged_through_the_logger_without_sql_text_or_user_data()
    {
        var logger = new CapturingLogger();
        await Repo(readOnly: true, logger).ExecuteQueryWithoutPaging(Connection(), Request(), CancellationToken.None);

        var failure = logger.Entries.Where(e => e.Level >= LogLevel.Warning && e.Message.Contains("SQL execution failed")).ToList();
        failure.Should().ContainSingle();
        failure[0].Message.Should().NotContain("SELECT 1").And.NotContain("factory-test-user").And.NotContain("factory-test-token");
    }

    [Fact]
    public async Task Failure_still_reaches_the_audit_log_with_the_error()
    {
        var seen = new TaskCompletionSource<(bool Success, string? Sql)>();
        var previous = QueryAudit.Sink;
        QueryAudit.Sink = (_, _, success, sql) => { seen.TrySetResult((success, sql)); return Task.CompletedTask; };
        try
        {
            await Repo(readOnly: false, new CapturingLogger()).ExecuteQueryWithoutPaging(Connection(), Request(), CancellationToken.None);
            var done = await Task.WhenAny(seen.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            done.Should().Be(seen.Task);
            seen.Task.Result.Success.Should().BeFalse();
        }
        finally { QueryAudit.Sink = previous; }
    }
}

[CollectionDefinition("QueryAuditSink", DisableParallelization = true)]
public class QueryAuditSinkCollection { }
