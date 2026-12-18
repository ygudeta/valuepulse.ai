using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Thread = ValuePulse.Backend.Models.API.Threads.Thread;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Feedback given in a reopened chat must name its thread (so Insights can link it), and glossary gaps must show the
/// word people typed, not the stem used to match it.
/// </summary>
public sealed class ReopenedThreadInsightsTests
{
    private const long Me = 1, Company = 10;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => Me;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    [Fact]
    public async Task A_reopened_chat_returns_the_thread_id_on_its_saved_answers()
    {
        var key = Guid.NewGuid().ToString();
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        probe.Stop();
        using var arango = new HttpListener();
        arango.Prefixes.Add(url);
        arango.Start();
        // the saved document as SearchHub writes it: the answer carries no "thread"
        var saved = JsonSerializer.Serialize(new[]
        {
            new
            {
                _key = key, ownerId = Me, companyId = Company, name = "factory-test chat", note = "",
                conversations = new object[]
                {
                    new { type = "prompt", html = "factory-test question" },
                    new { type = "response" },
                },
            },
        });
        var serve = Task.Run(async () =>
        {
            var ctx = await arango.GetContextAsync();
            var bytes = Encoding.UTF8.GetBytes($"{{\"result\":{saved},\"hasMore\":false,\"error\":false,\"code\":201}}");
            ctx.Response.ContentType = "application/json";
            ctx.Response.StatusCode = 201;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });
        var graph = new ArangoGraphService(url, "test", "test", "test", NullLogger<ArangoGraphService>.Instance);
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var controller = new ThreadsController(graph, db, NullLogger<ThreadsController>.Instance, new Ctx());

        var result = await controller.Get(key);
        await serve;

        var thread = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<DocumentApiResponse<Thread>>().Which.Data;
        thread.Conversations.Single(c => c.Type == "response").ThreadId.Should().Be(key);
        thread.Conversations.Single(c => c.Type == "prompt").ThreadId.Should().BeNull();
    }

    private static List<GlossaryGap> Gaps(string? glossary, params string[] questions) =>
        AnswerInsightsBuilder.GlossaryGaps(questions.Select(q => new InsightRow { Question = q }).ToList(), glossary, null);

    [Fact]
    public void Glossary_gaps_show_the_word_as_typed()
    {
        var terms = Gaps(null, "Which movies earned awards?", "What is the status of movies?").Select(g => g.Term).ToList();

        terms.Should().Contain(new[] { "movies", "status" });
        terms.Should().NotContain(new[] { "movy", "statu" });
    }

    [Fact]
    public void A_word_and_its_plural_are_one_gap_shown_as_most_often_typed()
    {
        var gap = Gaps(null, "Which movies?", "Which movie?", "List movies").Single();

        gap.Term.Should().Be("movies");
        gap.Count.Should().Be(3);
    }

    [Theory]
    [InlineData("A movie is a film.", "Which movies?")]
    [InlineData("Movies are films.", "Which movie?")]
    [InlineData("Status: where an order is.", "What is the status?")]
    public void A_defined_term_is_not_a_gap_in_either_number(string glossary, string question) =>
        Gaps(glossary, question).Should().NotContain(g => g.Term.StartsWith("movie") || g.Term == "status");
}
