using System.Security.Claims;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A data product's General access (Company / Restricted): the pure rule, the lazy migration of products that predate
/// it, and the access evaluator every data path uses (single and batch checks). In-memory database, no services.
/// </summary>
public class GeneralAccessTests
{
    // ------------------------------------------------------------------ the pure rule

    [Theory]
    [InlineData(null, false, "company")]   // legacy, no grants → Company
    [InlineData(null, true, "restricted")] // legacy, ≥1 grant → Restricted
    [InlineData("company", true, "company")]   // grants never change an explicit setting
    [InlineData("restricted", false, "restricted")]
    public void Resolves_explicit_setting_or_legacy_rule(string? stored, bool hasGrants, string expected) =>
        GeneralAccess.Resolve(stored, hasGrants).Should().Be(expected);

    [Theory]
    [InlineData("internal", false, false, "company")]
    [InlineData(null, false, false, "company")]
    [InlineData("internal", false, true, "restricted")]    // company "closed by default"
    [InlineData("confidential", false, false, "restricted")]
    [InlineData("restricted", false, false, "restricted")]
    [InlineData("internal", true, false, "restricted")]    // a table classified as PII
    public void Default_at_publish_follows_sensitivity_pii_and_company_default(string? sensitivity, bool pii, bool closed, string expected) =>
        GeneralAccess.DefaultFor(sensitivity, pii, closed).Should().Be(expected);

    [Theory]
    [InlineData(false, false, "company")]
    [InlineData(true, false, "restricted")]
    [InlineData(false, true, "restricted")]   // closed company, no grants: roles were already shut out
    public void Pins_todays_effective_value_before_a_grant_change(bool hasGrants, bool closed, string expected) =>
        GeneralAccess.Pinned(hasGrants, closed).Should().Be(expected);

    [Fact]
    public void Restricted_keeps_it_discoverable_but_closes_docs_and_data()
    {
        foreach (var key in new[] { "productsList", "productRequest" })
            GeneralAccess.OpenByRole("restricted", false, key, false, false, false, false).Should().BeTrue(key);
        foreach (var key in new[] { "productDetailsRead", "productSemanticsRead", "productQuery", "productAIChat", "productInsightsRead" })
            GeneralAccess.OpenByRole("restricted", false, key, false, false, false, false).Should().BeFalse(key);
        // hidden by its labels: not even listed (access managers still find it)
        GeneralAccess.OpenByRole("restricted", false, "productsList", true, false, false, false).Should().BeFalse();
        GeneralAccess.OpenByRole("restricted", false, "productsList", true, false, false, true).Should().BeTrue();
    }

    [Fact]
    public void Access_managers_read_a_restricted_products_docs_but_never_its_data()
    {
        foreach (var key in new[] { "productDetailsRead", "productSemanticsRead", "productLineageRead", "productGlossaryRead", "productOntologyRead" })
            GeneralAccess.OpenByRole("restricted", false, key, false, false, false, true).Should().BeTrue(key);
        foreach (var key in new[] { "productQuery", "productAIChat", "productInsightsRead" })
            GeneralAccess.OpenByRole("restricted", false, key, false, false, false, true).Should().BeFalse(key);
        // legacy product with grants (resolves to Restricted): same rule
        GeneralAccess.OpenByRole(null, true, "productSemanticsRead", false, false, false, true).Should().BeTrue();
        GeneralAccess.OpenByRole(null, true, "productQuery", false, false, false, true).Should().BeFalse();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("internal", true)]
    [InlineData("confidential", false)]
    [InlineData("restricted", false)]
    public void Company_is_only_offered_below_confidential(string? sensitivity, bool allowed) =>
        GeneralAccess.CompanyAllowed(sensitivity).Should().Be(allowed);

    [Fact]
    public void Company_opens_to_roles_except_what_labels_close()
    {
        GeneralAccess.OpenByRole("company", true, "productQuery", false, false, false, false).Should().BeTrue();
        // Confidential: docs open, data by grant or request
        GeneralAccess.OpenByRole("company", false, "productDetailsRead", false, true, false, false).Should().BeTrue();
        GeneralAccess.OpenByRole("company", false, "productQuery", false, true, false, false).Should().BeFalse();
        // an explicit Company ignores the company's "closed by default" switch; an unset product still follows it
        GeneralAccess.OpenByRole("company", false, "productQuery", false, false, true, false).Should().BeTrue();
        GeneralAccess.OpenByRole(null, false, "productQuery", false, false, true, false).Should().BeFalse();
        GeneralAccess.OpenByRole(null, false, "productQuery", false, false, true, true).Should().BeTrue();
    }

    // ------------------------------------------------------------------ evaluator (the central check)

    private const long Co = 7, Owner = 1, Alice = 2, Bob = 3, Analyst = 50;
    private static readonly string[] ReadKeys = { "productsList", "productRequest", "productDetailsRead", "productSemanticsRead", "productQuery", "productAIChat" };

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId => Co;
        public long RoleId => Analyst;
    }

    private static ClaimsPrincipal RoleWithProductRead() =>
        new(new ClaimsIdentity(ReadKeys.Select(k => new Claim("scope", $"products:{k}")), "test"));

    /// <summary>An access manager: product read keys plus managing product permissions.</summary>
    private static ClaimsPrincipal AccessManager() =>
        new(new ClaimsIdentity(ReadKeys.Append("productPermissionCreate").Select(k => new Claim("scope", $"products:{k}")), "test"));

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        foreach (var (id, name) in new[] { (Owner, "Owner"), (Alice, "Alice"), (Bob, "Bob") })
            db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = name, Email = $"{name.ToLower()}@example.test", Status = "active", RoleId = Analyst });
        db.SaveChanges();
        return db;
    }

    private static void Product(AppDbContext db, long id, string? generalAccess, string? audience = null, string? sensitivity = null)
    {
        db.Products.Add(new ProductDB
        {
            Id = id, CompanyId = Co, OwnerId = Owner, Name = $"P{id}", Kit = "asset", Status = "active",
            GeneralAccess = generalAccess, Audience = audience, Sensitivity = sensitivity,
        });
        db.SaveChanges();
    }

    private static void Grant(AppDbContext db, long productId, long userId, string? source = null, params string[] keys)
    {
        var g = new ResourceGrantDb
        {
            Id = Guid.NewGuid(), CompanyId = Co, ResourceKind = ResourceGrantKinds.Product, ResourceId = productId.ToString(),
            Name = "grant", Status = "active", OwnerUserId = Owner, Source = source,
        };
        foreach (var k in keys.Length > 0 ? keys : ReadKeys) g.Permissions.Add(new ResourceGrantPermissionDb { GrantId = g.Id, PermissionKey = k });
        g.Principals.Add(new ResourceGrantPrincipalDb { GrantId = g.Id, PrincipalKind = "user", PrincipalId = userId });
        db.ResourceGrants.Add(g);
        db.SaveChanges();
    }

    private static Task<bool> Can(AppDbContext db, long user, long product, string key) =>
        new ResourceAccessEvaluator(db, new Me { UserId = user }).HasProductPermissionAsync(product, key, RoleWithProductRead());

    private static async Task<bool> CanBatch(AppDbContext db, long user, long product, string key)
    {
        var r = await new ResourceAccessEvaluator(db, new Me { UserId = user })
            .EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, new[] { product.ToString() }, new[] { key }, RoleWithProductRead());
        return r[product.ToString()].GetValueOrDefault(key);
    }

    [Fact]
    public async Task Legacy_products_keep_exactly_todays_access()
    {
        var db = NewDb();
        Product(db, 10, null);           // no grants → open to the role
        Product(db, 11, null);           // one grant → only the grantee
        Grant(db, 11, Alice);

        (await Can(db, Bob, 10, "productQuery")).Should().BeTrue();
        (await Can(db, Bob, 11, "productQuery")).Should().BeFalse();
        (await Can(db, Bob, 11, "productDetailsRead")).Should().BeFalse();
        (await Can(db, Alice, 11, "productQuery")).Should().BeTrue();
        (await Can(db, Owner, 11, "productQuery")).Should().BeTrue();
        (await CanBatch(db, Bob, 11, "productQuery")).Should().BeFalse();
        (await CanBatch(db, Bob, 10, "productQuery")).Should().BeTrue();
    }

    [Fact]
    public async Task Approved_request_grants_alone_dont_restrict_a_legacy_product()
    {
        var db = NewDb();
        Product(db, 12, null);
        Grant(db, 12, Alice, "request", "productQuery");
        (await Can(db, Bob, 12, "productQuery")).Should().BeTrue();
    }

    [Fact]
    public async Task Company_products_stay_open_when_grants_are_added()
    {
        var db = NewDb();
        Product(db, 20, GeneralAccess.Company);
        Grant(db, 20, Alice);
        (await Can(db, Bob, 20, "productQuery")).Should().BeTrue();
        (await CanBatch(db, Bob, 20, "productAIChat")).Should().BeTrue();
        (await Can(db, Alice, 20, "productQuery")).Should().BeTrue();
    }

    [Fact]
    public async Task Restricted_products_open_only_to_owner_and_grantees_but_stay_findable()
    {
        var db = NewDb();
        Product(db, 30, GeneralAccess.Restricted);   // no grants at all: still restricted
        (await Can(db, Bob, 30, "productQuery")).Should().BeFalse();
        (await Can(db, Bob, 30, "productSemanticsRead")).Should().BeFalse();
        (await Can(db, Bob, 30, "productDetailsRead")).Should().BeFalse();
        (await Can(db, Bob, 30, "productsList")).Should().BeTrue();
        (await Can(db, Bob, 30, "productRequest")).Should().BeTrue();
        (await CanBatch(db, Bob, 30, "productsList")).Should().BeTrue();
        (await Can(db, Owner, 30, "productQuery")).Should().BeTrue();

        Grant(db, 30, Alice);
        (await Can(db, Alice, 30, "productQuery")).Should().BeTrue();
        (await CanBatch(db, Alice, 30, "productAIChat")).Should().BeTrue();
        (await Can(db, Bob, 30, "productQuery")).Should().BeFalse();

        // an approved request adds read access too
        Grant(db, 30, Bob, "request", "productQuery");
        (await Can(db, Bob, 30, "productQuery")).Should().BeTrue();
    }

    [Fact]
    public async Task Access_managers_see_a_restricted_products_metadata_not_its_data()
    {
        var db = NewDb();
        Product(db, 35, GeneralAccess.Restricted);
        Grant(db, 35, Alice);
        var ev = new ResourceAccessEvaluator(db, new Me { UserId = Bob });
        (await ev.HasProductPermissionAsync(35, "productDetailsRead", AccessManager())).Should().BeTrue();
        (await ev.HasProductPermissionAsync(35, "productSemanticsRead", AccessManager())).Should().BeTrue();
        (await ev.HasProductPermissionAsync(35, "productQuery", AccessManager())).Should().BeFalse();
        (await ev.HasProductPermissionAsync(35, "productAIChat", AccessManager())).Should().BeFalse();
        var batch = await new ResourceAccessEvaluator(db, new Me { UserId = Bob })
            .EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, new[] { "35" }, new[] { "productDetailsRead", "productQuery" }, AccessManager());
        batch["35"]["productDetailsRead"].Should().BeTrue();
        batch["35"]["productQuery"].Should().BeFalse();
    }

    [Fact]
    public async Task Confidential_products_cant_be_company_and_read_as_restricted()
    {
        var db = NewDb();
        Product(db, 36, null, sensitivity: "confidential");
        Product(db, 37, GeneralAccess.Company, sensitivity: "confidential");   // an existing row: left as it is
        var svc = new GeneralAccessService(db, new Me { UserId = Owner });
        await FluentActions.Invoking(() => svc.SetAsync(36, "company")).Should().ThrowAsync<InvalidOperationException>()
            .WithMessage(GeneralAccess.ConfidentialNeedsGrant);
        (await svc.GetAsync(36))!.Value.Value.Should().Be(GeneralAccess.Restricted);
        (await svc.GetAsync(37))!.Value.Value.Should().Be(GeneralAccess.Restricted);
        db.Products.AsNoTracking().First(p => p.Id == 37).GeneralAccess.Should().Be(GeneralAccess.Company);
        // its data stays closed to roles either way (the Confidential label)
        (await Can(db, Bob, 37, "productQuery")).Should().BeFalse();
        (await svc.SetAsync(36, "restricted")).Should().Be(GeneralAccess.Restricted);
    }

    [Fact]
    public async Task Hidden_restricted_products_arent_listed_for_others()
    {
        var db = NewDb();
        Product(db, 40, GeneralAccess.Restricted, audience: "restricted");
        (await Can(db, Bob, 40, "productsList")).Should().BeFalse();
        Grant(db, 40, Bob, null, "productsList", "productDetailsRead");
        (await Can(db, Bob, 40, "productsList")).Should().BeTrue();
    }

    // ------------------------------------------------------------------ lazy migration

    [Fact]
    public async Task Pinning_before_a_grant_change_writes_todays_value_once()
    {
        var db = NewDb();
        Product(db, 50, null);
        Product(db, 51, null);
        Grant(db, 51, Alice);
        var svc = new GeneralAccessService(db, new Me { UserId = Owner });

        (await svc.GetAsync(50)).Should().Be((GeneralAccess.Company, false));
        (await svc.GetAsync(51)).Should().Be((GeneralAccess.Restricted, false));

        await svc.PinAsync(50);
        await svc.PinAsync(51);
        (await svc.GetAsync(50)).Should().Be((GeneralAccess.Company, true));
        (await svc.GetAsync(51)).Should().Be((GeneralAccess.Restricted, true));

        // removing the last grant no longer reopens it; adding one no longer closes the Company one
        db.ResourceGrants.RemoveRange(db.ResourceGrants.Where(g => g.ResourceId == "51"));
        db.SaveChanges();
        Grant(db, 50, Alice);
        (await Can(db, Bob, 51, "productQuery")).Should().BeFalse();
        (await Can(db, Bob, 50, "productQuery")).Should().BeTrue();
    }

    [Fact]
    public async Task Changing_general_access_is_explicit_and_grants_dont_touch_it()
    {
        var db = NewDb();
        Product(db, 60, null);
        var svc = new GeneralAccessService(db, new Me { UserId = Owner });
        (await svc.SetAsync(60, "restricted")).Should().Be(GeneralAccess.Restricted);
        (await Can(db, Bob, 60, "productQuery")).Should().BeFalse();
        (await svc.SetAsync(60, "company")).Should().Be(GeneralAccess.Company);
        (await Can(db, Bob, 60, "productQuery")).Should().BeTrue();
        await FluentActions.Invoking(() => svc.SetAsync(60, "everyone")).Should().ThrowAsync<ArgumentException>();
    }
}
