using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Catalog trust signals: deprecating and restoring an asset need productCertify (no new role), the reason is
/// required, the replacement is checked, a reason that says "certified" never makes an asset certified, a viewer
/// gets counts and no board list, and certified / much-used assets score higher. In-memory database; the graph is
/// absent, so usage reads as zero (the query-log counts run against the real slot in the journey).
/// </summary>
public class CatalogTrustTests
{
    private const long Co = 1, Steward = 10, Viewer = 11, Old = 100, New = 101;

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    /// <summary>Access with a fixed set of permission keys on every product.</summary>
    private sealed class Access : IResourceAccessEvaluator
    {
        private readonly HashSet<string> _keys;
        public Access(params string[] keys) => _keys = keys.ToHashSet();
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(_keys.Contains(permissionKey));
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds, IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(resourceIds.ToDictionary(i => i,
                i => (IReadOnlyDictionary<string, bool>)permissionKeys.ToDictionary(k => k, k => _keys.Contains(k))));
    }

    private static (AppDbContext Db, CatalogTrustController Controller) Setup(long user, params string[] permissions)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new ProductDB { Id = Old, CompanyId = Co, OwnerId = 1, Name = "factory-test old orders", Kit = "asset", Status = "active", CertificationJson = null });
        db.Products.Add(new ProductDB { Id = New, CompanyId = Co, OwnerId = 1, Name = "factory-test orders", Kit = "asset", Status = "active" });
        db.SaveChanges();
        var access = new Access(permissions);
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var trust = new CatalogTrustService(db, null!, access, NullLogger<CatalogTrustService>.Instance);
        var controller = new CatalogTrustController(db, trust, access, new Me { UserId = user }, audit)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) } },
        };
        return (db, controller);
    }

    private static string Json(IActionResult r) => JsonSerializer.Serialize((r as ObjectResult)?.Value);

    [Fact]
    public async Task A_viewer_without_certify_cannot_deprecate_or_restore()
    {
        var (db, c) = Setup(Viewer, "productsList", "productDetailsRead");
        var deprecate = await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "Replaced" }, default);
        (deprecate as ObjectResult)!.StatusCode.Should().Be(403);
        var restore = await c.Restore(Old, default);
        (restore as ObjectResult)!.StatusCode.Should().Be(403);
        (await db.Products.FindAsync(Old))!.Certification?.Deprecated.Should().BeNull();
    }

    [Fact]
    public async Task Deprecating_needs_a_reason()
    {
        var (_, c) = Setup(Steward, "productsList", "productCertify");
        foreach (var reason in new[] { null, "", "   " })
        {
            var r = await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = reason }, default);
            (r as ObjectResult)!.StatusCode.Should().Be(400);
        }
    }

    [Fact]
    public async Task A_steward_deprecates_with_a_replacement_and_restores()
    {
        var (db, c) = Setup(Steward, "productsList", "productCertify");
        var r = await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "  Replaced by the new orders table  ", RetireOn = new DateTime(2027, 3, 1), ReplacementId = New }, default);
        // success is an OK result (its status may be left unset); a refusal would carry 400 or 403
        ((r as ObjectResult)!.StatusCode ?? 200).Should().Be(200);

        var d = (await db.Products.AsNoTracking().FirstAsync(p => p.Id == Old)).Certification!.Deprecated!;
        d.Reason.Should().Be("Replaced by the new orders table");
        d.ReplacementId.Should().Be(New);
        d.ReplacementName.Should().Be("factory-test orders");
        d.RetireOn.Should().Be(new DateTime(2027, 3, 1));
        d.ById.Should().Be(Steward.ToString());

        // already deprecated: restore it first
        ((await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "again", RetireOn = new DateTime(2027, 3, 1), ReplacementId = New }, default)) as ObjectResult)!.StatusCode.Should().Be(400);

        await c.Restore(Old, default);
        (await db.Products.AsNoTracking().FirstAsync(p => p.Id == Old)).Certification!.Deprecated.Should().BeNull();
        ((await c.Restore(Old, default)) as ObjectResult)!.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Deprecating_needs_a_retire_date_and_a_replacement()
    {
        var (db, c) = Setup(Steward, "productsList", "productCertify");
        var noDate = await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "old", ReplacementId = New }, default);
        (noDate as ObjectResult)!.StatusCode.Should().Be(400);
        Json(noDate).Should().Contain("retired");
        var noReplacement = await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "old", RetireOn = new DateTime(2027, 3, 1) }, default);
        (noReplacement as ObjectResult)!.StatusCode.Should().Be(400);
        Json(noReplacement).Should().Contain("instead");
        (await db.Products.AsNoTracking().FirstAsync(p => p.Id == Old)).Certification?.Deprecated.Should().BeNull();
    }

    [Fact]
    public async Task A_reason_over_500_characters_is_refused_not_cut()
    {
        var (db, c) = Setup(Steward, "productsList", "productCertify");
        var r = await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = new string('x', 501), RetireOn = new DateTime(2027, 3, 1), ReplacementId = New }, default);
        (r as ObjectResult)!.StatusCode.Should().Be(400);
        Json(r).Should().Contain("500");
        (await db.Products.AsNoTracking().FirstAsync(p => p.Id == Old)).Certification?.Deprecated.Should().BeNull();
        var ok = await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = new string('x', 500), RetireOn = new DateTime(2027, 3, 1), ReplacementId = New }, default);
        ((ok as ObjectResult)!.StatusCode ?? 200).Should().Be(200);
    }

    [Fact]
    public async Task The_replacement_must_be_another_visible_asset()
    {
        var (_, c) = Setup(Steward, "productsList", "productCertify");
        ((await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "x", RetireOn = new DateTime(2027, 3, 1), ReplacementId = Old }, default)) as ObjectResult)!.StatusCode.Should().Be(400);
        ((await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "x", RetireOn = new DateTime(2027, 3, 1), ReplacementId = 99999 }, default)) as ObjectResult)!.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task A_viewer_sees_counts_and_no_board_list_and_no_actions()
    {
        var (_, c) = Setup(Viewer, "productsList");
        var json = Json(await c.One(Old, default));
        json.Should().Contain("\"usage\"").And.Contain("\"queries\"").And.Contain("\"people\"");
        json.Should().Contain("\"canDeprecate\":false").And.Contain("\"canRestore\":false");
        json.Should().Contain("\"boards\":null");
    }

    [Fact]
    public async Task A_steward_is_offered_deprecate_then_restore()
    {
        var (_, c) = Setup(Steward, "productsList", "productCertify");
        Json(await c.One(Old, default)).Should().Contain("\"canDeprecate\":true").And.Contain("\"canRestore\":false");
        await c.Deprecate(Old, new CatalogTrustController.DeprecatePayload { Reason = "retired", RetireOn = new DateTime(2027, 3, 1), ReplacementId = New }, default);
        Json(await c.One(Old, default)).Should().Contain("\"canDeprecate\":false").And.Contain("\"canRestore\":true");
    }

    [Fact]
    public void A_reason_that_says_certified_does_not_make_an_asset_certified()
    {
        var cert = new Certification { Status = "pending", Deprecated = new Deprecation { At = DateTime.UtcNow, Reason = "the certified table is orders_v2" } };
        var p = new ProductDB { Certification = cert };
        Certification.IsCertifiedJson(p.CertificationJson).Should().BeFalse();
        Certification.IsCertifiedJson(new ProductDB { Certification = new Certification { Status = "certified" } }.CertificationJson).Should().BeTrue();
        Certification.IsCertifiedJson(null).Should().BeFalse();
        Certification.IsCertifiedJson("not json").Should().BeFalse();
    }

    [Fact]
    public void Certified_and_much_used_assets_score_higher()
    {
        var usedOnly = new TrustSignals(false, null, new TrustUsage(50, 2, 5));
        var certifiedLittle = new TrustSignals(true, null, new TrustUsage(1, 0, 1));
        var neither = new TrustSignals(false, null, new TrustUsage(0, 0, 0));
        CatalogTrustService.Boost(certifiedLittle, 50).Should().BeGreaterThan(CatalogTrustService.Boost(neither, 50));
        CatalogTrustService.Boost(usedOnly, 50).Should().BeGreaterThan(CatalogTrustService.Boost(neither, 50));
        var certifiedAndUsed = new TrustSignals(true, null, new TrustUsage(50, 2, 5));
        CatalogTrustService.Boost(certifiedAndUsed, 50).Should().BeGreaterThan(CatalogTrustService.Boost(usedOnly, 50));
        CatalogTrustService.Boost(certifiedAndUsed, 50).Should().BeLessThanOrEqualTo(1.5 + 1e-9, "trust never outweighs relevance by more than half");
        CatalogTrustService.Boost(neither, 0).Should().Be(1);
    }

    [Fact]
    public void Deprecation_is_read_back_from_the_stored_certification()
    {
        var p = new ProductDB { Certification = new Certification { Status = "certified", Deprecated = new Deprecation { At = new DateTime(2026, 12, 18), Reason = "old", ReplacementId = 5, ReplacementName = "New" } } };
        var d = CatalogTrustService.DeprecationOf(p.CertificationJson)!;
        (d.Reason, d.ReplacementId, d.ReplacementName).Should().Be(("old", "5", "New"));
        CatalogTrustService.DeprecationOf(new ProductDB { Certification = new Certification { Status = "certified" } }.CertificationJson).Should().BeNull();
    }
}
