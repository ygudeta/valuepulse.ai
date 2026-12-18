using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The Threads page's edit and delete rules, run through the real controller and graph service against a small
/// stand-in for ArangoDB that records every write it is asked to make.
/// </summary>
public sealed class ThreadEditDeleteTests : IDisposable
{
    private const long Me = 1, Other = 2, Company = 10;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; } = Me;
        public long CompanyId { get; init; } = Company;
        public long RoleId { get; init; } = 1;
    }

    private readonly HttpListener _arango = new();
    private readonly Dictionary<string, (long Owner, long Company)> _threads = new()
    {
        ["mine"] = (Me, Company),
        ["mine2"] = (Me, Company),
        ["theirs"] = (Other, Company),
        ["elsewhere"] = (Me, 99),
    };
    private readonly List<string> _writes = new();
    private readonly ThreadsController _controller;

    public ThreadEditDeleteTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        probe.Stop();
        _arango.Prefixes.Add(url);
        _arango.Start();
        _ = Task.Run(ServeAsync);
        var graph = new ArangoGraphService(url, "test", "test", "test", NullLogger<ArangoGraphService>.Instance);
        _controller = new ThreadsController(graph, null!, NullLogger<ThreadsController>.Instance, new Ctx());
    }

    public void Dispose() => _arango.Close();

    private async Task ServeAsync()
    {
        while (_arango.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _arango.GetContextAsync(); }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }

            var body = await new StreamReader(ctx.Request.InputStream).ReadToEndAsync();
            var answer = "{}";
            if (ctx.Request.Url!.AbsolutePath.EndsWith("/_api/cursor") && !body.Contains("REMOVE"))
            {
                var id = JsonDocument.Parse(body).RootElement.GetProperty("bindVars").GetProperty("threadId").GetString()!;
                var found = _threads.TryGetValue(id, out var t)
                    ? JsonSerializer.Serialize(new[] { new { _key = id, ownerId = t.Owner, companyId = t.Company, name = "Old name", note = "Old note" } })
                    : "[]";
                answer = $"{{\"result\":{found},\"hasMore\":false,\"error\":false,\"code\":201}}";
            }
            else
            {
                _writes.Add(body);
                if (ctx.Request.Url.AbsolutePath.EndsWith("/_api/cursor")) answer = "{\"result\":[],\"hasMore\":false,\"error\":false,\"code\":201}";
            }

            var bytes = Encoding.UTF8.GetBytes(answer);
            ctx.Response.ContentType = "application/json";
            ctx.Response.StatusCode = 201;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }
    }

    private Task<IActionResult> Delete(params string[] ids) => _controller.DeleteMany(new ThreadDelete { Threads = ids.ToList() });

    [Fact]
    public async Task Bulk_delete_removes_all_of_my_threads_in_one_query()
    {
        (await Delete("mine", "mine2", "mine")).Should().BeOfType<NoContentResult>();

        _writes.Should().ContainSingle();
        var keys = JsonDocument.Parse(_writes[0]).RootElement.GetProperty("bindVars").GetProperty("keys");
        keys.EnumerateArray().Select(k => k.GetString()).Should().Equal("mine", "mine2");
    }

    [Theory]
    [InlineData("theirs")]
    [InlineData("elsewhere")]
    public async Task Bulk_delete_with_a_thread_that_is_not_mine_deletes_nothing(string foreign)
    {
        (await Delete("mine", foreign)).Should().BeOfType<ForbidResult>();
        _writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Bulk_delete_with_an_unknown_id_deletes_nothing()
    {
        (await Delete("mine", "no-such-thread")).Should().BeOfType<NotFoundResult>();
        _writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Bulk_delete_without_ids_is_refused()
    {
        (await Delete()).Should().BeOfType<BadRequestObjectResult>();
        (await Delete(" ")).Should().BeOfType<BadRequestObjectResult>();
        (await _controller.DeleteMany(new ThreadDelete())).Should().BeOfType<BadRequestObjectResult>();
        _writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Another_users_thread_cannot_be_edited_or_deleted_one_at_a_time()
    {
        (await _controller.Rename("theirs", new ThreadRename { Name = "taken", Note = "taken" })).Should().BeOfType<ForbidResult>();
        (await _controller.Delete("theirs")).Should().BeOfType<ForbidResult>();
        _writes.Should().BeEmpty();
    }

    [Fact]
    public async Task A_blank_name_is_refused_even_with_a_description()
    {
        (await _controller.Rename("mine", new ThreadRename { Name = "   ", Note = "new note" })).Should().BeOfType<BadRequestObjectResult>();
        _writes.Should().BeEmpty();
    }

    [Fact]
    public async Task A_description_over_the_limit_is_refused_not_cut()
    {
        (await _controller.Rename("mine", new ThreadRename { Name = "New", Note = new string('x', 4001) })).Should().BeOfType<BadRequestObjectResult>();
        _writes.Should().BeEmpty();
    }

    [Fact]
    public async Task A_rename_keeps_the_description_and_an_empty_description_clears_it()
    {
        (await _controller.Rename("mine", new ThreadRename { Name = "New name" })).Should().BeOfType<NoContentResult>();
        (await _controller.Rename("mine", new ThreadRename { Note = "" })).Should().BeOfType<NoContentResult>();

        _writes.Should().HaveCount(2);
        _writes[0].Should().Contain("New name").And.Contain("Old note");
        _writes[1].Should().Contain("Old name").And.NotContain("Old note");
    }

    [Theory]
    [InlineData("mine2", null)]
    [InlineData("theirs", "denied")]
    public async Task Bulk_delete_by_an_agent_names_each_thread_without_its_title(string second, string? failure)
    {
        var scope = AgentActionScope.Begin(new AgentActionScope { UserId = Me, CompanyId = Company, Action = "threads.DeleteMany", Kind = "pulseiq" });

        await Delete("mine", second);
        var rows = scope.Close(failure, () => new AccessEventDb());

        rows.Select(r => r.ResourceId).Should().Equal("mine", second);
        rows.Should().OnlyContain(r => r.Allowed == (failure == null) && r.Detail == null);
    }
}
