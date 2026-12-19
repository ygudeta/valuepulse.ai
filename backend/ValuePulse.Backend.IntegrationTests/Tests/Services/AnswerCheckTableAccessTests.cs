using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A14 ("PulseIQ checks its own numbers"): a table restricted at table level to other people is left out of the
/// answer check for everyone else, so the check, its readings (the choice card), the chips and the reruns never run
/// over it and never show its values. The real access evaluator and table guard decide, over an in-memory database,
/// whatever form the table key or the grant's resource id takes, and afresh on every call (a grant changed while the
/// person's tab stays open counts at once).
/// </summary>
public class AnswerCheckTableAccessTests
{
    private const long Co = 4, Owner = 1, Bea = 13, Tom = 16, Analyst = 50;
    private const string SuperheroKey = "factory-test-superhero-key", PublisherKey = "factory-test-publisher-key";

    /// <summary>The answer whose leaders come from the publisher table (as the A14 journey asks).</summary>
    private const string Ranking = "SELECT p.publisher_name, SUM(s.weight_kg) AS total FROM superhero s JOIN publisher p ON s.publisher_id = p.id WHERE s.height_cm > 150 GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5";

    /// <summary>The product's two tables as the graph describes them.</summary>
    private static readonly ChatAnswerContextService.TableColumns[] Tables =
    {
        new(SuperheroKey, "superhero", 8, new List<string>()),
        new(PublisherKey, "publisher", 2, new List<string>()),
    };

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId => Co;
        public long RoleId => Analyst;
    }

    /// <summary>A role that may query tables, so only the table's own grants can keep someone out.</summary>
    private static ClaimsPrincipal Technical(long user) => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, user.ToString()), new Claim("company_id", Co.ToString()),
        new Claim("scope", "repositories:repositoryQuery"),
    }, "test"));

    /// <summary>
    /// The graph store, as far as a table grant needs it: every catalog vertex is on the company's connection 3
    /// (<see cref="TenantScope.CatalogBelongsAsync"/>). Served on the loopback interface.
    /// </summary>
    private static readonly Lazy<string> Graph = new(() =>
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var url = $"http://127.0.0.1:{port}";
        var listener = new HttpListener();
        listener.Prefixes.Add(url + "/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch (Exception) { return; }
                var body = await new StreamReader(ctx.Request.InputStream).ReadToEndAsync();
                var result = body.Contains("connectionId") ? "[\"3\"]" : "[]";
                var bytes = Encoding.UTF8.GetBytes($"{{\"result\":{result},\"hasMore\":false,\"error\":false,\"code\":201}}");
                ctx.Response.StatusCode = 201;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });
        return url;
    });

    private static ServiceProvider Services(long user, string dbName)
    {
        var s = new ServiceCollection();
        s.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        s.AddMemoryCache();
        s.AddSingleton(new ArangoGraphService(Graph.Value, "factory-test", "factory-test", "factory-test", NullLogger<ArangoGraphService>.Instance));
        s.AddScoped<TenantScope>();
        s.AddSingleton<ICurrentUserContext>(new Me { UserId = user });
        s.AddScoped<IResourceAccessEvaluator>(sp => new ResourceAccessEvaluator(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<ICurrentUserContext>(), services: sp));
        s.AddScoped<ITableAccessGuard, TableAccessGuard>();
        return s.BuildServiceProvider();
    }

    private static string NewDb()
    {
        var name = Guid.NewGuid().ToString();
        using var sp = Services(Owner, name);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (id, n) in new[] { (Owner, "Owner"), (Bea, "Bea"), (Tom, "Tom") })
            db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = n, Email = $"factory-test-{n.ToLower()}@example.test", Status = "active", RoleId = Analyst });
        db.Connections.Add(new ConnectionDB { Id = 3, CompanyId = Co, Name = "factory-test superhero", Type = "database", Status = "active", Note = "-", PlatformName = "postgres", Resource = new(), Auth = new() });
        db.SaveChanges();
        return name;
    }

    private static Guid Restrict(string dbName, string resourceId, params long[] people)
    {
        using var sp = Services(Owner, dbName);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var g = new ResourceGrantDb
        {
            Id = Guid.NewGuid(), CompanyId = Co, ResourceKind = ResourceGrantKinds.Repository, ResourceId = resourceId,
            Name = "factory-test publisher restricted", Status = "active", OwnerUserId = Owner,
        };
        g.Permissions.Add(new ResourceGrantPermissionDb { GrantId = g.Id, PermissionKey = "repositoryQuery" });
        foreach (var p in people) g.Principals.Add(new ResourceGrantPrincipalDb { GrantId = g.Id, PrincipalKind = "user", PrincipalId = p });
        db.ResourceGrants.Add(g);
        db.SaveChanges();
        return g.Id;
    }

    private static void Unrestrict(string dbName, Guid grant)
    {
        using var sp = Services(Owner, dbName);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ResourceGrants.Remove(db.ResourceGrants.Single(g => g.Id == grant));
        db.SaveChanges();
    }

    private static async Task<IReadOnlyDictionary<string, IReadOnlyCollection<string>>> ReadableFor(ServiceProvider sp, long user, params string[] keys)
    {
        var denied = await AnswerCheckTableAccess.DeniedTableKeysAsync(sp.GetRequiredService<IServiceScopeFactory>(), Co, keys, Technical(user));
        return AnswerCheckTableAccess.Readable(Tables, denied);
    }

    /// <summary>
    /// What the hub does with an answer id (SearchHub.AnswerCheck): the answer's SQL must pass the readable test before
    /// the check or the readings run, a chip edit and a reading's rerun are tested again before they run. The warehouse
    /// here answers with the publisher's names and totals, so anything that slips through shows up in the output.
    /// </summary>
    private static async Task<(List<string> Shown, List<string> Ran)> CheckAs(IReadOnlyDictionary<string, IReadOnlyCollection<string>> readable)
    {
        var shown = new List<string>();
        var ran = new List<string>();
        if (!AnswerProvenanceBuilder.MayShowQuery(Ranking, readable)) return (shown, ran);
        var budget = TimeSpan.FromSeconds(5);
        var check = await AnswerCheck.RunAsync(Ranking, (q, _) => { lock (ran) ran.Add(q); return Task.FromResult<double?[]?>(new double?[] { 387, 387 }); }, budget);
        shown.Add($"{check.Status} {check.Answer} {check.Second}");
        var readings = await AnswerAssumptions.ReadingsAsync(Ranking, (q, _) =>
        {
            lock (ran) ran.Add(q);
            return Task.FromResult<string?[]?>(q.Contains("COUNT(*)") ? new[] { "Marvel Comics", "387" } : new[] { "DC Comics", "99000083" });
        }, budget);
        foreach (var r in readings?.Readings ?? new()) shown.Add($"{r.Label}: {r.Leader} {r.Value}");
        shown.AddRange(AnswerAssumptions.Chips(Ranking).Select(c => $"{c.Label} {c.Value}"));
        var edited = AnswerAssumptions.EditChip(Ranking, "c0", ">", "190").Sql;
        if (edited != null && AnswerProvenanceBuilder.MayShowQuery(edited, readable)) { ran.Add(edited); shown.Add("rerun: Marvel Comics 120"); }
        var reading = AnswerAssumptions.SqlForReading(Ranking, readings?.Readings.LastOrDefault()?.Key).Sql;
        if (reading != null && AnswerProvenanceBuilder.MayShowQuery(reading, readable)) { ran.Add(reading); shown.Add("rerun: Marvel Comics 387"); }
        return (shown, ran);
    }

    [Theory]
    [InlineData(PublisherKey, PublisherKey)]
    [InlineData("Table/" + PublisherKey, PublisherKey)]
    [InlineData(PublisherKey, "Table/" + PublisherKey)]
    [InlineData("Table/" + PublisherKey, "Table/" + PublisherKey)]
    [InlineData(" Table/" + PublisherKey + " ", PublisherKey)]
    public async Task A_table_restricted_to_others_is_left_out_of_the_check_readings_chips_and_reruns(string productKey, string grantResourceId)
    {
        var dbName = NewDb();
        Restrict(dbName, grantResourceId, Tom);

        using var bea = Services(Bea, dbName);
        var beaReadable = await ReadableFor(bea, Bea, SuperheroKey, productKey);
        beaReadable.Should().ContainKey("superhero").And.NotContainKey("publisher");
        var (beaShown, beaRan) = await CheckAs(beaReadable);
        beaRan.Should().BeEmpty("no query over the denied table runs for Bea");
        beaShown.Should().BeEmpty("no check, choice card, chip or rerun is shown over the denied table");
        string.Join(" | ", beaShown).Should().NotContain("Marvel").And.NotContain("DC Comics").And.NotContain("387");
        // a table she may read still checks
        AnswerProvenanceBuilder.MayShowQuery("SELECT COUNT(*) FROM superhero", beaReadable).Should().BeTrue();

        // the person the table is granted to gets the whole check, so the warehouse above would have shown the leaders
        using var tom = Services(Tom, dbName);
        var tomReadable = await ReadableFor(tom, Tom, SuperheroKey, productKey);
        tomReadable.Should().ContainKey("publisher");
        var (tomShown, tomRan) = await CheckAs(tomReadable);
        string.Join(" | ", tomShown).Should().Contain("Marvel Comics");
        // and none of the queries the check, readings and reruns run for him would pass Bea's test
        tomRan.Should().NotBeEmpty().And.OnlyContain(q => !AnswerProvenanceBuilder.MayShowQuery(q, beaReadable));
    }

    [Fact]
    public async Task A_grant_changed_while_the_tab_stays_open_counts_at_the_next_check()
    {
        var dbName = NewDb();
        var both = Restrict(dbName, PublisherKey, Tom, Bea);
        using var bea = Services(Bea, dbName);
        var factory = bea.GetRequiredService<IServiceScopeFactory>();

        // one long-lived scope, as the SignalR connection's request scope is: its evaluator keeps what it answered
        using var connectionScope = bea.CreateScope();
        var connectionEvaluator = connectionScope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>();
        (await connectionEvaluator.HasRepositoryPermissionAsync(PublisherKey, "repositoryQuery", Technical(Bea))).Should().BeTrue();
        (await ReadableFor(bea, Bea, SuperheroKey, PublisherKey)).Should().ContainKey("publisher");

        // the owner now restricts the table to Tom only
        Unrestrict(dbName, both);
        Restrict(dbName, PublisherKey, Tom);

        // the connection's evaluator still says yes (why the check must not use it) ...
        (await connectionEvaluator.HasRepositoryPermissionAsync(PublisherKey, "repositoryQuery", Technical(Bea))).Should().BeTrue();
        // ... while the check decides afresh and leaves the table out
        var after = await AnswerCheckTableAccess.DeniedTableKeysAsync(factory, Co, new[] { SuperheroKey, PublisherKey }, Technical(Bea));
        after.Should().BeEquivalentTo(new[] { PublisherKey });
        var (shown, ran) = await CheckAs(AnswerCheckTableAccess.Readable(Tables, after));
        shown.Should().BeEmpty();
        ran.Should().BeEmpty();
    }

    [Fact]
    public async Task A_table_with_no_table_level_grant_is_left_to_the_products_own_access()
    {
        var dbName = NewDb();
        using var bea = Services(Bea, dbName);
        // a business role (no table permission) on a product with no table grants: the check runs as before
        var denied = await AnswerCheckTableAccess.DeniedTableKeysAsync(bea.GetRequiredService<IServiceScopeFactory>(), Co,
            new[] { SuperheroKey, "Table/" + PublisherKey }, new ClaimsPrincipal(new ClaimsIdentity(Array.Empty<Claim>(), "test")));
        denied.Should().BeEmpty();
        AnswerCheckTableAccess.Readable(Tables, denied).Keys.Should().BeEquivalentTo(new[] { "superhero", "publisher" });
    }

    [Fact]
    public async Task A_business_role_is_kept_out_of_a_restricted_table_too()
    {
        var dbName = NewDb();
        Restrict(dbName, PublisherKey, Tom);
        using var bea = Services(Bea, dbName);
        var denied = await AnswerCheckTableAccess.DeniedTableKeysAsync(bea.GetRequiredService<IServiceScopeFactory>(), Co,
            new[] { SuperheroKey, PublisherKey }, new ClaimsPrincipal(new ClaimsIdentity(Array.Empty<Claim>(), "test")));
        denied.Should().BeEquivalentTo(new[] { PublisherKey });
    }

    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("Table/abc", "abc")]
    [InlineData("table/abc", "abc")]
    [InlineData("  Table/abc  ", "abc")]
    [InlineData(null, "")]
    public void Table_keys_are_normalised_as_the_table_guard_does(string? key, string expected) =>
        TableAccessGuard.NormalizeKey(key).Should().Be(expected);
}
