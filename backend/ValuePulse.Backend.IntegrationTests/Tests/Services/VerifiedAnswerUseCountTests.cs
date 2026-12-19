using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A12: each served verified answer adds exactly one to its use count, also when many people ask at once. The increment is done
/// by the database in one query (read and write together under an exclusive lock), never as "the count I read earlier + 1".
/// </summary>
public class VerifiedAnswerUseCountTests
{
    /// <summary>Stands in for Arango: applies the counting query to an in-memory store the way the server does (one statement at a time).</summary>
    private sealed class FakeGraph : ArangoGraphService
    {
        public FakeGraph() : base("http://127.0.0.1:1", "none", "none", "none", NullLogger<ArangoGraphService>.Instance) { }
        public readonly Dictionary<string, long> UseCounts = new();
        public readonly List<(string Aql, Dictionary<string, object> Vars)> Queries = new();
        private readonly object _lock = new();

        public override async Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars)
        {
            await Task.Yield();
            lock (_lock)
            {
                Queries.Add((aql, bindVars));
                if (aql == VerifiedAnswerService.CountUseAql)
                {
                    var key = (string)bindVars["key"];
                    if (!UseCounts.ContainsKey(key)) return new List<T>();
                    UseCounts[key] += 1;
                    return new List<T> { (T)(object)UseCounts[key] };
                }
            }
            return new List<T>();
        }

        public override Task<string> UpsertVertexAsync<T>(string collectionName, string key, T document) =>
            throw new InvalidOperationException("The use count must not be written from a snapshot.");
    }

    private static VerifiedAnswerService Service(FakeGraph g) =>
        new(g, null!, null!, null!, null!, NullLogger<VerifiedAnswerService>.Instance);

    [Fact]
    public async Task Concurrent_serves_each_add_exactly_one()
    {
        var g = new FakeGraph();
        g.UseCounts["k1"] = 5;
        var svc = Service(g);

        // every asker matched the same snapshot (UseCount = 5) before any of them was counted
        var serves = Enumerable.Range(0, 50).Select(_ => svc.CountUseAsync(new VerifiedAnswerDoc { Key = "k1", UseCount = 5 }));
        await Task.WhenAll(serves);

        g.UseCounts["k1"].Should().Be(55);
    }

    [Fact]
    public async Task The_count_is_incremented_by_the_database_not_sent_from_the_snapshot()
    {
        var g = new FakeGraph();
        g.UseCounts["k1"] = 0;
        await Service(g).CountUseAsync(new VerifiedAnswerDoc { Key = "k1", UseCount = 41 });

        var (aql, vars) = g.Queries.Single();
        aql.Should().Contain("(v.useCount || 0) + 1").And.Contain("exclusive: true");
        vars.Keys.Should().BeEquivalentTo(new[] { "@c", "key" }, "no client-computed count may be sent");
        vars["@c"].Should().Be(VerifiedAnswerService.Collection);
        g.UseCounts["k1"].Should().Be(1, "the stale snapshot value (41) is ignored");
    }

    [Fact]
    public async Task An_entry_without_a_key_is_not_counted()
    {
        var g = new FakeGraph();
        await Service(g).CountUseAsync(new VerifiedAnswerDoc { Key = null });
        g.Queries.Should().BeEmpty();
    }
}
