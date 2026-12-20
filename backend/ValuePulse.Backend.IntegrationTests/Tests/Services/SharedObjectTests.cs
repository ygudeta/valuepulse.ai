using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.SharedObjects;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Shared business objects: preview numbers against hand counts, save only after a preview, owner-only management, refusal
/// when a product can't be used, one-to-many without double counting, only each product's own table is queried, and the
/// truncation notice. Two fake products stand in for a Postgres and a MySQL one (rows in memory, the generated SQL read back).
/// </summary>
public class SharedObjectTests
{
    private const long Co = 1, Owner = 10, Bea = 13, Ana = 15, Sales = 71, Care = 72, Other = 73, Extra = 74;
    private sealed class Who(long id) : ICurrentUserContext { public long UserId => id; public long CompanyId => Co; public long RoleId => 1; }
    private static ClaimsPrincipal Person(long id) => new(new ClaimsIdentity(new[] { new Claim("uid", id.ToString()) }, "t"));

    private sealed class Table(string name, params Dictionary<string, object?>[] rows) { public string Name = name; public Dictionary<string, object?>[] Rows = rows; }

    /// <summary>Per user: the products they may use (all rights) and those they may only use but not change.</summary>
    private sealed class Access : IResourceAccessEvaluator
    {
        public Dictionary<long, HashSet<long>> Use = new(), Change = new();
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
        {
            var id = long.Parse(user.FindFirst("uid")!.Value);
            var map = permissionKey == "productUpdate" ? Change : Use;
            return Task.FromResult(map.TryGetValue(id, out var set) && set.Contains(productId));
        }
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds, IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Catalog : ISharedObjectCatalog
    {
        public Dictionary<long, List<SoEntity>> Products = new();
        public Task<List<SoEntity>> EntitiesAsync(long productId, CancellationToken ct) => Task.FromResult(Products.TryGetValue(productId, out var l) ? l : new());
    }

    /// <summary>Runs the SQL this feature generates against in-memory tables, remembers every statement and who asked.</summary>
    private sealed class Runner : ISharedObjectRunner
    {
        public Dictionary<long, Table> Tables = new();
        public List<(long Product, string Sql, long User)> Calls = new();
        public HashSet<(long User, long Product)> Refused = new();

        public Task<SoRun> RunAsync(long productId, string sql, int maxRows, ClaimsPrincipal user, CancellationToken ct)
        {
            var uid = long.Parse(user.FindFirst("uid")!.Value);
            Calls.Add((productId, sql, uid));
            if (Refused.Contains((uid, productId))) throw new SharedObjectException(403, "The query uses a column only the product's owners may see. Nothing was run.");
            var t = Tables[productId];
            Assert.Contains($" FROM {t.Name}", sql); // only this product's own table is ever named
            var rows = t.Rows.AsEnumerable();
            var m = Regex.Match(sql, @" AND (\w+) IN \((.*?)\) GROUP");
            if (m.Success)
            {
                var allowed = m.Groups[2].Value.Split(',').Select(x => x.Trim().Trim('\'')).ToHashSet();
                rows = rows.Where(r => allowed.Contains(r[m.Groups[1].Value]?.ToString() ?? ""));
            }
            List<string> cols; List<List<object?>> result;
            if (sql.StartsWith("SELECT COUNT(*) AS n FROM"))
            { cols = new() { "n" }; result = new() { new() { (long)t.Rows.Length } }; }
            else
            {
                var sel = Regex.Match(sql, @"^SELECT (.*?) FROM").Groups[1].Value.Split(", ");
                var keyCol = Regex.Match(sql, @"GROUP BY (\w+)").Groups[1].Value;
                rows = rows.Where(r => r[keyCol] != null);
                cols = sel.Select(s => s.Split(" AS ")[1]).ToList();
                result = rows.GroupBy(r => r[keyCol]).OrderBy(g => g.Key!.ToString(), StringComparer.Ordinal).Select(g =>
                    sel.Select(s =>
                    {
                        var e = s.Split(" AS ")[0];
                        if (e == keyCol) return g.Key;
                        if (e == "COUNT(*)") return (object?)(long)g.Count();
                        var col = Regex.Match(e, @"\((\w+)\)").Groups[1].Value;
                        return e.StartsWith("SUM") ? g.Sum(r => Convert.ToDecimal(r[col])) : g.Average(r => Convert.ToDecimal(r[col]));
                    }).ToList()).ToList();
                if (!sql.Contains("SUM(") && !sql.Contains("AVG(") && !sql.Contains("COUNT(*)")) { /* plain value list */ }
            }
            var truncated = result.Count > maxRows;
            return Task.FromResult(new SoRun(cols, result.Take(maxRows).ToList(), truncated));
        }
    }

    private sealed class Rig
    {
        public IDataProtectionProvider Protection = new EphemeralDataProtectionProvider(); public AppDbContext Db = null!; public Access Access = new(); public Catalog Catalog = new(); public Runner Runner = new(); public SharedObjectLimits Limits = new();
        public SharedObjectService Service(long user) => new(Db, new Who(user), Access, Catalog, Runner, Protection, Limits);
        public SharedObjectAnswer Answer(long user) => new(Db, new Who(user), Access, Catalog, Runner, Limits);
    }

    private static Dictionary<string, object?> Row(params (string, object?)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2);

    // Sales (Postgres): orders per customer. Care (MySQL): complaints, several per customer.
    // Hand numbers: customers with open complaints: C1 (orders 100+50), C2 (200), C4 (400). C3 has only a closed one. C9 has none. C7 is unknown to Care.
    private static Rig Make()
    {
        var r = new Rig { Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options) };
        r.Db.Users.Add(new UserDB { Id = Owner, Name = "Owner", Email = "o@x", CompanyId = Co, RoleId = 1, Status = "active" });
        foreach (var (id, n) in new[] { (Sales, "factory-test Sales"), (Care, "factory-test Care"), (Other, "factory-test Other"), (Extra, "factory-test Extra") })
            r.Db.Products.Add(new ProductDB { Id = id, CompanyId = Co, Name = n, Kit = "360", Status = "active" });
        r.Db.SaveChanges();
        var cols = (string[] c) => c.Select(x => new SoColumn(x, x is "revenue" ? "numeric" : x is "customer_key" or "status" ? "varchar" : "integer", x == "revenue")).ToList();
        r.Catalog.Products[Sales] = new() { new SoEntity("orders", "Orders", false, new() { new SoTable("public.factory_test_orders", cols(new[] { "order_id", "customer_key", "revenue" })) }) };
        r.Catalog.Products[Care] = new() { new SoEntity("complaints", "Complaints", false, new() { new SoTable("care.factory_test_complaints", cols(new[] { "complaint_id", "customer_key", "status" })) }) };
        r.Runner.Tables[Sales] = new Table("public.factory_test_orders",
            Row(("order_id", 1), ("customer_key", "C1"), ("revenue", 100m)), Row(("order_id", 2), ("customer_key", "C1"), ("revenue", 50m)),
            Row(("order_id", 3), ("customer_key", "C2"), ("revenue", 200m)), Row(("order_id", 4), ("customer_key", "C3"), ("revenue", 300m)),
            Row(("order_id", 5), ("customer_key", "C4"), ("revenue", 400m)), Row(("order_id", 6), ("customer_key", "C7"), ("revenue", 700m)));
        r.Runner.Tables[Care] = new Table("care.factory_test_complaints",
            Row(("complaint_id", 1), ("customer_key", "C1"), ("status", "open")), Row(("complaint_id", 2), ("customer_key", "C1"), ("status", "open")),
            Row(("complaint_id", 3), ("customer_key", "C1"), ("status", "open")), Row(("complaint_id", 4), ("customer_key", "C2"), ("status", "open")),
            Row(("complaint_id", 5), ("customer_key", "C3"), ("status", "closed")), Row(("complaint_id", 6), ("customer_key", "C4"), ("status", "open")),
            Row(("complaint_id", 7), ("customer_key", "C9"), ("status", "open")));
        r.Access.Change[Owner] = new() { Sales, Care, Other, Extra };
        r.Access.Use[Owner] = new() { Sales, Care, Other, Extra };
        r.Access.Use[Ana] = new() { Sales, Care };
        r.Access.Use[Bea] = new() { Sales }; // lacks the Care product
        return r;
    }

    private static List<SoSideInput> Pair(string salesKey = "customer_key", string careKey = "customer_key") => new()
    {
        new SoSideInput(Sales, "orders", null, salesKey), new SoSideInput(Care, "complaints", null, careKey),
    };

    private static T Get<T>(object o, string name) => (T)o.GetType().GetProperty(name)!.GetValue(o)!;

    private static async Task<(object Preview, string Token)> Previewed(Rig r)
    {
        var p = await r.Service(Owner).PreviewAsync(Pair(), Person(Owner), default);
        return (p, Get<string>(p, "previewToken"));
    }

    private static async Task SaveLink(Rig r, string name = "factory-test Customer")
    {
        var (_, token) = await Previewed(r);
        await r.Service(Owner).SaveAsync(name, Pair(), token, Person(Owner), default);
    }

    private static decimal NumberAfter(string md, string label) =>
        decimal.Parse(Regex.Match(md, Regex.Escape(label) + @"[^|]*\| \*\*([\d,\.]+)\*\* \|").Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture);

    [Fact]
    public async Task Preview_numbers_match_the_hand_counts_and_warn_about_one_to_many()
    {
        var r = Make();
        var p = await r.Service(Owner).PreviewAsync(Pair(), Person(Owner), default);
        var sides = ((IEnumerable<object>)Get<object>(p, "sides")).ToList();
        // hand count: Sales keys C1 C2 C3 C4 C7; Care keys C1 C2 C3 C4 C9; common 4
        Assert.Equal(4, Get<int>(p, "matchedKeys"));
        Assert.Equal(6L, Get<long>(sides[0], "rows"));
        Assert.Equal(5, Get<int>(sides[0], "distinctKeys"));
        Assert.Equal(7L, Get<long>(sides[1], "rows"));
        Assert.Equal(new List<string> { "C7" }, Get<List<string>>(sides[0], "unmatchedExamples"));
        Assert.Equal(new List<string> { "C9" }, Get<List<string>>(sides[1], "unmatchedExamples"));
        Assert.Equal(0.8, Get<double>(p, "matchRate"));
        Assert.Equal(1, Get<int>(sides[1], "duplicateKeys")); // only C1 repeats on Care
        Assert.Contains(Get<List<string>>(p, "warnings"), w => w.StartsWith("factory-test Care") && w.Contains("one-to-many"));
        Assert.Empty(r.Db.SharedObjectLinks); // a preview stores nothing
    }

    [Fact]
    public async Task Save_needs_a_preview_of_this_exact_key_pair()
    {
        var r = Make();
        var none = await Assert.ThrowsAsync<SharedObjectException>(() => r.Service(Owner).SaveAsync("factory-test Customer", Pair(), null, Person(Owner), default));
        Assert.Equal(400, none.Status);
        var (_, token) = await Previewed(r);
        var other = await Assert.ThrowsAsync<SharedObjectException>(() => r.Service(Owner).SaveAsync("x", Pair(careKey: "complaint_id"), token, Person(Owner), default));
        Assert.Contains("Preview match", other.Message);
        await r.Service(Owner).SaveAsync("factory-test Customer", Pair(), token, Person(Owner), default);
        var saved = await r.Db.SharedObjectLinks.SingleAsync();
        Assert.Equal(0.8, saved.LastMatchRate);
        var list = await r.Service(Owner).ListForProductAsync(Care, Person(Owner), default);
        Assert.Single(list);
    }

    [Fact]
    public async Task Someone_who_does_not_own_both_products_gets_403_and_nothing_is_created()
    {
        var r = Make();
        r.Access.Change[Bea] = new() { Sales };
        foreach (var act in new Func<Task>[]
        {
            () => r.Service(Bea).PreviewAsync(Pair(), Person(Bea), default),
            () => r.Service(Bea).SaveAsync("x", Pair(), "token", Person(Bea), default),
        })
            Assert.Equal(403, (await Assert.ThrowsAsync<SharedObjectException>(act)).Status);
        Assert.Empty(r.Db.SharedObjectLinks);
        Assert.Empty(r.Runner.Calls); // refused before any product was read
        Assert.Single(await r.Service(Bea).CandidatesAsync(Person(Bea), default)); // only Sales is offered
    }

    [Fact]
    public async Task A_fourth_product_a_missing_key_and_a_made_up_column_are_refused_with_a_reason()
    {
        var r = Make();
        var four = Pair().Concat(new[] { new SoSideInput(Other, "x", null, "k"), new SoSideInput(Extra, "x", null, "k") }).ToList();
        Assert.Contains("more than three", (await Assert.ThrowsAsync<SharedObjectException>(() => r.Service(Owner).PreviewAsync(four, Person(Owner), default))).Message);
        Assert.Contains("key column", (await Assert.ThrowsAsync<SharedObjectException>(() => r.Service(Owner).PreviewAsync(Pair(careKey: ""), Person(Owner), default))).Message);
        Assert.Contains("does not exist", (await Assert.ThrowsAsync<SharedObjectException>(() => r.Service(Owner).PreviewAsync(Pair(careKey: "nope"), Person(Owner), default))).Message);
    }

    [Fact]
    public async Task A_combined_answer_does_not_multiply_totals_and_labels_every_column_and_count()
    {
        var r = Make();
        await SaveLink(r);
        r.Runner.Calls.Clear();
        var md = (await r.Answer(Owner).AnswerAsync(Person(Owner), "What is the revenue for customers with open complaints?", default))!;
        // hand total: C1 150 + C2 200 + C4 400 = 750 (a join on rows would give 100*3+50*3+200+400 = 1050)
        Assert.Equal(750m, NumberAfter(md, "**Total, 3 matched**"));
        Assert.Contains("revenue (total) — from factory-test Sales", md);
        Assert.Contains("complaints (count) — from factory-test Care", md);
        Assert.Contains("| C1 | 150 | 3 |", md);
        Assert.Contains("**3 keys matched**, 2 unmatched in factory-test Sales, 1 unmatched in factory-test Care.", md); // Sales C3 C7; Care C9
        Assert.Contains("status = open", md);
        // every statement names only its own product's table, one per product at most, never a join across them
        Assert.All(r.Runner.Calls, c => Assert.DoesNotContain("JOIN", c.Sql));
        Assert.DoesNotContain(r.Runner.Calls, c => c.Product == Sales && c.Sql.Contains("care."));
        Assert.DoesNotContain(r.Runner.Calls, c => c.Product == Care && c.Sql.Contains("public."));
    }

    [Fact]
    public async Task Each_asker_runs_the_queries_and_a_restriction_on_one_product_is_respected()
    {
        var r = Make();
        await SaveLink(r);
        r.Runner.Calls.Clear();
        var asOwner = await r.Answer(Owner).AnswerAsync(Person(Owner), "revenue for customers with open complaints", default);
        var asAna = await r.Answer(Ana).AnswerAsync(Person(Ana), "revenue for customers with open complaints", default);
        Assert.Equal(asOwner, asAna);
        Assert.Equal(new HashSet<long> { Owner, Ana }, r.Runner.Calls.Select(c => c.User).ToHashSet());
        Assert.All(r.Runner.Calls.Where(c => c.User == Ana), c => Assert.Equal(Ana, c.User));
        // Ana's access to the complaints rows is restricted at the product: the answer is a refusal, no numbers
        r.Runner.Refused.Add((Ana, Care));
        var refused = (await r.Answer(Ana).AnswerAsync(Person(Ana), "revenue for customers with open complaints", default))!;
        Assert.Contains("I can't answer this", refused);
        Assert.DoesNotMatch(@"\d{3}", refused);
    }

    [Fact]
    public async Task Without_one_of_the_products_the_answer_is_a_refusal_naming_it_and_nothing_is_queried()
    {
        var r = Make();
        await SaveLink(r);
        r.Runner.Calls.Clear();
        var md = (await r.Answer(Bea).AnswerAsync(Person(Bea), "revenue for customers with open complaints", default))!;
        Assert.Contains("factory-test Care", md);
        Assert.Contains("I can't answer this", md);
        Assert.DoesNotMatch(@"\d", md.Replace("factory-test", ""));
        Assert.Empty(r.Runner.Calls);
    }

    [Fact]
    public async Task A_limit_that_cuts_a_side_short_is_said_in_the_answer()
    {
        var r = Make();
        await SaveLink(r);
        r.Limits.MaxKeysPerSide = 3;
        var md = (await r.Answer(Owner).AnswerAsync(Person(Owner), "revenue for customers with open complaints", default))!;
        Assert.Contains("Limit reached", md);
        Assert.Contains("first 3 keys only", md);
        r.Limits.MaxKeysPerSide = 5000;
    }

    [Fact]
    public async Task A_question_on_one_product_is_not_taken_over()
    {
        var r = Make();
        await SaveLink(r);
        Assert.Null(await r.Answer(Owner).AnswerAsync(Person(Owner), "what is the total revenue by month?", default));
        Assert.Null(await r.Answer(Owner).AnswerAsync(Person(Owner), "how many complaints are open?", default));
    }

    [Fact]
    public async Task A_link_whose_column_changed_is_refused_not_guessed()
    {
        var r = Make();
        await SaveLink(r);
        r.Catalog.Products[Care][0].Tables[0].Columns.RemoveAll(c => c.Name == "customer_key");
        var md = (await r.Answer(Owner).AnswerAsync(Person(Owner), "revenue for customers with open complaints", default))!;
        Assert.Contains("out of date", md);
    }
}
