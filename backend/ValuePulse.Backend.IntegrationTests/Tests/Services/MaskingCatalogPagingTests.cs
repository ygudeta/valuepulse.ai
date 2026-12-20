using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A47: the masking guard reads every restricted column of a connection. The graph server hands results back in batches
/// (1000 by default); a guard that read only the first batch would let a column past it be read unmasked.
/// </summary>
public sealed class MaskingCatalogPagingTests : IDisposable
{
    private readonly HttpListener _server = new();
    private readonly ArangoGraphService _graph;
    private int _continued;

    public MaskingCatalogPagingTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        probe.Stop();
        _server.Prefixes.Add(url);
        _server.Start();
        _ = Task.Run(ServeAsync);
        _graph = new ArangoGraphService(url, "test", "test", "test", NullLogger<ArangoGraphService>.Instance);
    }

    public void Dispose() => _server.Close();

    private static string Rows(int from, int count) =>
        string.Join(",", Enumerable.Range(from, count).Select(i => $"{{\"table\":\"t{i}\",\"schema\":\"s\",\"column\":\"c{i}\",\"label\":null}}"));

    // first call: 1000 rows and hasMore; continuing the cursor: the last 500 rows
    private async Task ServeAsync()
    {
        while (_server.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _server.GetContextAsync(); } catch { return; }
            var continuing = ctx.Request.HttpMethod is "PUT" || (ctx.Request.HttpMethod == "POST" && ctx.Request.Url!.AbsolutePath.Contains("/_api/cursor/"));
            if (continuing) Interlocked.Increment(ref _continued);
            var body = continuing
                ? $"{{\"result\":[{Rows(1000, 500)}],\"hasMore\":false,\"id\":\"42\",\"error\":false,\"code\":200}}"
                : $"{{\"result\":[{Rows(0, 1000)}],\"hasMore\":true,\"id\":\"42\",\"error\":false,\"code\":201}}";
            var bytes = Encoding.UTF8.GetBytes(body);
            ctx.Response.StatusCode = continuing ? 200 : 201;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }
    }

    [Fact]
    public async Task Every_restricted_column_is_read_past_the_first_batch()
    {
        var restricted = await MaskingPolicyGuard.RestrictedColumnsAsync(_graph, 7);
        restricted.Should().HaveCount(1500);
        _continued.Should().Be(1);
        // a column only in the second batch is still refused
        MaskingPolicyGuard.Check("mariadb", "SELECT c1499 FROM t1499", restricted).Should().NotBeNull();
    }
}
