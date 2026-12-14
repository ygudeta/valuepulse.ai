using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The thread-access rule behind every Insights link, run as real AQL against the Threads collection: the owner,
/// someone it was shared with, an active link, an expired link, a private thread of someone else, another company.
/// Threads are written under a company id no real company uses and removed afterwards.
/// </summary>
public class PulseIqInsightsAqlTests
{
    private const long TestCompany = 9_100_001, OtherTestCompany = 9_100_002, Product = 4242, Viewer = 11, Owner = 12, Stranger = 13;
    private const string EnvUrl = "VP_TEST_ARANGO_URL", EnvDb = "VP_TEST_ARANGO_DB", EnvUser = "VP_TEST_ARANGO_USER", EnvPassword = "VP_TEST_ARANGO_PASSWORD";

    /// <summary>Runs only when a throwaway ArangoDB is named in VP_TEST_ARANGO_URL / _DB / _USER / _PASSWORD; otherwise it is reported as skipped, not passed.</summary>
    public sealed class LiveArangoFactAttribute : FactAttribute
    {
        public LiveArangoFactAttribute()
        {
            if (new[] { EnvUrl, EnvDb, EnvUser, EnvPassword }.Any(v => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v))))
                Skip = $"Set {EnvUrl}, {EnvDb}, {EnvUser} and {EnvPassword} to run the thread-access AQL against a real ArangoDB.";
        }
    }

    private static ArangoGraphService Connect() => new(
        Environment.GetEnvironmentVariable(EnvUrl)!, Environment.GetEnvironmentVariable(EnvDb)!,
        Environment.GetEnvironmentVariable(EnvUser)!, Environment.GetEnvironmentVariable(EnvPassword)!,
        NullLogger<ArangoGraphService>.Instance);

    /// <summary>A fresh ArangoDB has no Threads collection; "already exists" (409) is fine.</summary>
    private static async Task EnsureThreadsCollection()
    {
        var url = Environment.GetEnvironmentVariable(EnvUrl)!.TrimEnd('/');
        var login = $"{Environment.GetEnvironmentVariable(EnvUser)}:{Environment.GetEnvironmentVariable(EnvPassword)}";
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(login)));
        var response = await http.PostAsync($"{url}/_db/{Environment.GetEnvironmentVariable(EnvDb)}/_api/collection",
            new StringContent("{\"name\":\"Threads\"}", System.Text.Encoding.UTF8, "application/json"));
        if (response.StatusCode != System.Net.HttpStatusCode.Conflict) response.EnsureSuccessStatusCode();
    }

    private static Dictionary<string, object?> Thread(long company, long owner, string question, string answerText, long[]? sharedWith = null, bool? linkShared = null, string? linkExpires = null)
    {
        var created = DateTime.UtcNow.AddDays(-1).ToString("o");
        return new Dictionary<string, object?>
        {
            ["companyId"] = company,
            ["ownerId"] = owner,
            ["sharedWith"] = sharedWith ?? Array.Empty<long>(),
            ["linkShared"] = linkShared,
            ["linkExpires"] = linkExpires,
            ["created"] = created,
            ["conversations"] = new object[]
            {
                new Dictionary<string, object?> { ["type"] = "prompt", ["html"] = question },
                new Dictionary<string, object?> { ["type"] = "response", ["id"] = "ans-1", ["productId"] = Product, ["created"] = created, ["quality"] = "no_data", ["qualityReason"] = "empty_result", ["chunks"] = new[] { new { data = answerText } } },
            },
        };
    }

    private static async Task<string> Insert(ArangoGraphService g, Dictionary<string, object?> doc) =>
        (await g.QueryAsync<string>("INSERT @doc INTO Threads RETURN NEW._key", new Dictionary<string, object> { { "doc", doc } })).Single();

    private static Task Cleanup(ArangoGraphService g) =>
        g.QueryAsync<int>("FOR t IN Threads FILTER t.companyId IN [@a, @b] REMOVE t IN Threads RETURN 1",
            new Dictionary<string, object> { { "a", TestCompany }, { "b", OtherTestCompany } });

    [Fact]
    public void The_open_rule_names_owner_shared_with_and_an_unexpired_link_and_nothing_wider()
    {
        var r = PulseIqInsightsService.CanOpenAql;
        r.Should().Contain("t.ownerId == @me").And.Contain("@me IN (t.sharedWith || [])")
            .And.Contain("t.linkShared == true").And.Contain("t.linkExpires == null OR DATE_TIMESTAMP(t.linkExpires) > DATE_NOW()");
        // alternatives are joined by OR only inside the group; the link branch needs linkShared AND not expired
        r.Split(" OR ").Length.Should().Be(4); // owner, sharedWith, link-without-expiry, link-before-expiry
        r.Should().StartWith("(").And.EndWith(")");
    }

    [LiveArangoFact]
    public async Task Only_threads_the_reader_may_open_get_a_link_and_the_rest_are_counted_without_one()
    {
        var graph = Connect();
        var svc = new PulseIqInsightsService(graph, null!);
        await EnsureThreadsCollection();
        await Cleanup(graph);
        try
        {
            var mine = await Insert(graph, Thread(TestCompany, Viewer, "factory-test my own question", "PRIVATE-ANSWER-MINE"));
            var shared = await Insert(graph, Thread(TestCompany, Owner, "factory-test shared question", "PRIVATE-ANSWER-SHARED", sharedWith: new[] { Viewer }));
            var sharedWithOther = await Insert(graph, Thread(TestCompany, Owner, "factory-test shared with someone else", "PRIVATE-ANSWER-OTHER", sharedWith: new[] { Stranger }));
            var activeLink = await Insert(graph, Thread(TestCompany, Owner, "factory-test active link question", "PRIVATE-ANSWER-LINK", linkShared: true, linkExpires: DateTime.UtcNow.AddDays(3).ToString("o")));
            var neverExpires = await Insert(graph, Thread(TestCompany, Owner, "factory-test link without expiry", "PRIVATE-ANSWER-NOEXP", linkShared: true));
            var expired = await Insert(graph, Thread(TestCompany, Owner, "factory-test expired link question", "PRIVATE-ANSWER-EXPIRED", linkShared: true, linkExpires: DateTime.UtcNow.AddDays(-1).ToString("o")));
            var linkOff = await Insert(graph, Thread(TestCompany, Owner, "factory-test link switched off", "PRIVATE-ANSWER-OFF", linkShared: false));
            var privateOfOther = await Insert(graph, Thread(TestCompany, Owner, "factory-test private question of someone else", "PRIVATE-ANSWER-THEIRS"));
            var otherCompany = await Insert(graph, Thread(OtherTestCompany, Viewer, "factory-test other company question", "PRIVATE-ANSWER-OTHERCO", linkShared: true));

            var rows = await svc.RowsAsync(TestCompany, Product, Viewer, DateTime.UtcNow.AddDays(-10));

            // another company's threads never come back, whoever may open them
            rows.Select(r => r.Thread).Should().NotContain(otherCompany);
            rows.Should().HaveCount(8);
            var open = rows.Where(r => r.CanOpen).Select(r => r.Thread).ToHashSet();
            open.Should().BeEquivalentTo(new[] { mine, shared, activeLink, neverExpires });
            open.Should().NotContain(new[] { sharedWithOther, expired, linkOff, privateOfOther });

            // the same rule for the thumbs-down feedback links
            var all = new[] { mine, shared, sharedWithOther, activeLink, neverExpires, expired, linkOff, privateOfOther, otherCompany };
            (await svc.OpenableAsync(all, TestCompany, Viewer)).Should().BeEquivalentTo(new[] { mine, shared, activeLink, neverExpires });
            (await svc.OpenableAsync(all, TestCompany, Stranger)).Should().BeEquivalentTo(new[] { sharedWithOther, activeLink, neverExpires });
            (await svc.OpenableAsync(new[] { otherCompany }, TestCompany, Viewer)).Should().BeEmpty();
            (await svc.OpenableAsync(Array.Empty<string>(), TestCompany, Viewer)).Should().BeEmpty();

            // A8: what leaves the server holds no answer text, owner or thread content, and an unopenable thread has no link
            var result = AnswerInsightsBuilder.Build(rows, new List<AnswerFeedbackDoc>(), new HashSet<string>(), "", "Superhero", 30, DateTime.UtcNow);
            var json = JsonSerializer.Serialize(result);
            json.Should().NotContain("PRIVATE-ANSWER");
            json.Should().NotContain("ownerId").And.NotContain("sharedWith").And.NotContain("conversations");
            result.NeedsAttention.Single(a => a.Question.Contains("private question of someone else")).Link.Should().BeNull();
            result.NeedsAttention.Single(a => a.Question.Contains("my own question")).Link!.ThreadId.Should().Be(mine);
            result.Totals.Questions.Should().Be(8);
        }
        finally
        {
            await Cleanup(graph);
        }
    }
}
