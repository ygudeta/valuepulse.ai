using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>P12181: the SQL service may return "ast" as an object or as a list.</summary>
public class SqlGlotAstShapeTests
{
    private sealed class FakeHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }

    private sealed class WarningCounter : ILogger<SqlGlotClient>
    {
        public int Warnings;
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Warnings++;
        }
        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }

    private static (SqlGlotClient client, WarningCounter log) Make(string body)
    {
        var http = new HttpClient(new FakeHandler(body)) { BaseAddress = new Uri("http://sqlglot.test") };
        var log = new WarningCounter();
        return (new SqlGlotClient(http, log), log);
    }

    [Theory]
    [InlineData("{\"ast\": [{\"class\": \"Select\"}], \"normalized_sql\": \"SELECT 1\"}")]
    [InlineData("{\"ast\": {\"class\": \"Select\"}, \"normalized_sql\": \"SELECT 1\"}")]
    public async Task Select_class_is_read_from_list_or_object_without_fallback(string body)
    {
        var (client, log) = Make(body);
        // SQL text that the fallback would classify differently proves the parser result is used
        var type = await client.DetermineQueryTypeAsync("DELETE FROM t", "postgres");
        type.Should().Be(QueryLogType.Select);
        log.Warnings.Should().Be(0);
    }

    [Theory]
    [InlineData("Insert", QueryLogType.Insert)]
    [InlineData("Update", QueryLogType.Update)]
    [InlineData("Delete", QueryLogType.Delete)]
    [InlineData("Create", QueryLogType.DDL)]
    public async Task Other_classes_map_from_list_and_object(string cls, QueryLogType expected)
    {
        foreach (var ast in new[] { $"[{{\"class\": \"{cls}\"}}]", $"{{\"class\": \"{cls}\"}}" })
        {
            var (client, log) = Make($"{{\"ast\": {ast}}}");
            (await client.DetermineQueryTypeAsync("SELECT 1", "postgres")).Should().Be(expected);
            log.Warnings.Should().Be(0);
        }
    }

    [Fact]
    public async Task Compact_dump_with_dotted_c_key_is_read()
    {
        // what the live SQL service returns today
        var (client, log) = Make("{\"ast\":[{\"c\":\"sqlglot.expressions.query.Select\"},{\"i\":1,\"k\":\"this\",\"v\":\"1\"}],\"normalized_sql\":\"SELECT 1\"}");
        (await client.DetermineQueryTypeAsync("DELETE FROM t", "postgres")).Should().Be(QueryLogType.Select);
        log.Warnings.Should().Be(0);
    }

    [Theory]
    [InlineData("{\"ast\": null}")]
    [InlineData("{}")]
    [InlineData("{\"ast\": []}")]
    [InlineData("{\"ast\": {\"args\": {}}}")]
    [InlineData("{\"ast\": [1, 2]}")]
    [InlineData("{\"ast\": \"text\"}")]
    public async Task Missing_or_classless_ast_uses_text_fallback_quietly(string body)
    {
        var (client, log) = Make(body);
        (await client.DetermineQueryTypeAsync("SELECT 1", "postgres")).Should().Be(QueryLogType.Select);
        log.Warnings.Should().Be(0);
    }

    [Theory]
    [InlineData("[{\"class\": \"Select\"}]")]
    [InlineData("{\"class\": \"Select\"}")]
    public async Task ParseAndValidate_and_ScoreQuery_deserialize_both_shapes(string ast)
    {
        var (client, _) = Make($"{{\"valid\": true, \"score\": 1.0, \"errors\": [], \"reasons\": [], \"ast\": {ast}, \"normalized_sql\": \"SELECT 1\"}}");
        var req = new ValidateRequest { Sql = "SELECT 1", Dialect = "postgres" };
        var pv = await client.ParseAndValidateAsync(req);
        pv.Valid.Should().BeTrue();
        pv.Ast.Should().NotBeNull();
        var sq = await client.ScoreQueryAsync("SELECT 1", "postgres", new Dictionary<string, List<string>>());
        sq.Ast.Should().NotBeNull();
    }
}
