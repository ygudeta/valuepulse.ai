using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Catalog trust signals of an asset or data product: certified, deprecated (reason, retire date, "use this instead")
/// and use over the last 30 days as counts. Deprecating and restoring need the same right as certifying
/// (productCertify); there is no new role. Every change is written to the audit log.
/// </summary>
[ApiController]
[Route("catalog/trust")]
public sealed class CatalogTrustController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CatalogTrustService _trust;
    private readonly IResourceAccessEvaluator _access;
    private readonly ICurrentUserContext _me;
    private readonly AccessEventLog _audit;

    public CatalogTrustController(AppDbContext db, CatalogTrustService trust, IResourceAccessEvaluator access, ICurrentUserContext me, AccessEventLog audit)
    { _db = db; _trust = trust; _access = access; _me = me; _audit = audit; }

    private static object Shape(TrustSignals s) => new
    {
        certified = s.Certified,
        deprecated = s.Deprecated == null ? null : new
        {
            at = s.Deprecated.At, reason = s.Deprecated.Reason, retireOn = s.Deprecated.RetireOn,
            replacementId = s.Deprecated.ReplacementId, replacementName = s.Deprecated.ReplacementName,
        },
        usage = new { queries = s.Usage.Queries, boards = s.Usage.Boards, people = s.Usage.People, days = CatalogTrustService.Days },
    };

    /// <summary>Signals of several assets at once (the list, the pickers): only those the caller may find.</summary>
    [HttpGet]
    public async Task<IActionResult> Many([FromQuery] string? ids, CancellationToken ct)
    {
        var wanted = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Distinct().Take(100).ToList();
        if (wanted.Count == 0) return Ok(new Dictionary<string, object>());
        var seen = await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, wanted.Select(x => x.ToString()).ToList(), new[] { "productsList" }, User, ct);
        var visible = wanted.Where(x => seen.TryGetValue(x.ToString(), out var k) && k.GetValueOrDefault("productsList")).ToList();
        var signals = await _trust.SignalsAsync(_me.CompanyId, User, visible, ct);
        return Ok(signals.ToDictionary(kv => kv.Key.ToString(), kv => Shape(kv.Value)));
    }

    /// <summary>One asset's signals; a steward (productCertify) also gets the boards that still use it, by name where they may open them.</summary>
    [HttpGet("{id:long}")]
    public async Task<IActionResult> One(long id, CancellationToken ct)
    {
        if (!await _db.Products.AsNoTracking().AnyAsync(p => p.Id == id && p.CompanyId == _me.CompanyId, ct)) return NotFound(new { message = "Product not found." });
        if (!await _access.HasProductPermissionAsync(id, "productsList", User, ct)) return StatusCode(403, new { message = "You don't have access to this data product." });
        var s = (await _trust.SignalsAsync(_me.CompanyId, User, new[] { id }, ct)).GetValueOrDefault(id);
        if (s == null) return NotFound(new { message = "Product not found." });
        var canChange = await _access.HasProductPermissionAsync(id, "productCertify", User, ct);
        return Ok(new
        {
            signals = Shape(s),
            canDeprecate = canChange && s.Deprecated == null,
            canRestore = canChange && s.Deprecated != null,
            boards = canChange ? await _trust.DependentBoardsAsync(_me.CompanyId, User, id, ct) : null,
        });
    }

    /// <summary>The longest reason kept; a longer one is refused rather than cut.</summary>
    public const int MaxReason = 500;

    public sealed class DeprecatePayload
    {
        public string? Reason { get; set; }
        public DateTime? RetireOn { get; set; }
        public long? ReplacementId { get; set; }
    }

    [HttpPost("{id:long}/deprecate")]
    public async Task<IActionResult> Deprecate(long id, [FromBody] DeprecatePayload? payload, CancellationToken ct)
    {
        var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId, ct);
        if (p == null) return NotFound(new { message = "Product not found." });
        if (!await _access.HasProductPermissionAsync(id, "productCertify", User, ct))
            return StatusCode(403, new { message = "You don't have permission to deprecate this product." });
        var reason = (payload?.Reason ?? "").Trim();
        if (reason.Length == 0) return BadRequest(new { message = "Say why it is deprecated." });
        if (reason.Length > MaxReason) return BadRequest(new { message = $"The reason is too long: at most {MaxReason} characters." });
        // the journey asks for all three: why, by when, and what to use instead
        if (payload?.RetireOn is not { } retireOn) return BadRequest(new { message = "Give the date it will be retired." });
        if (payload.ReplacementId is not { } rid) return BadRequest(new { message = "Pick the asset to use instead." });
        var cert = p.Certification ?? new Certification { Status = "pending" };
        if (cert.Deprecated != null) return BadRequest(new { message = "It is already deprecated. Restore it first to change the details." });

        if (rid == id) return BadRequest(new { message = "The replacement must be a different asset." });
        var r = await _db.Products.AsNoTracking().Where(x => x.Id == rid && x.CompanyId == _me.CompanyId && x.Status != "archived").Select(x => new { x.Name }).FirstOrDefaultAsync(ct);
        if (r == null || !await _access.HasProductPermissionAsync(rid, "productsList", User, ct)) return BadRequest(new { message = "The replacement was not found." });
        var replacementName = r.Name;

        cert.Deprecated = new Deprecation
        {
            At = DateTime.UtcNow, ById = _me.UserId.ToString(), Reason = reason,
            RetireOn = retireOn.Date, ReplacementId = rid, ReplacementName = replacementName,
        };
        p.Certification = cert;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(_me.CompanyId, "product", id.ToString(), _me.UserId, "product.deprecate", true, "catalog",
            detail: $"Deprecated: {reason} · use {replacementName} instead", collapse: false, ct: ct);
        return await One(id, ct);
    }

    [HttpPost("{id:long}/restore")]
    public async Task<IActionResult> Restore(long id, CancellationToken ct)
    {
        var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId, ct);
        if (p == null) return NotFound(new { message = "Product not found." });
        if (!await _access.HasProductPermissionAsync(id, "productCertify", User, ct))
            return StatusCode(403, new { message = "You don't have permission to restore this product." });
        var cert = p.Certification;
        if (cert?.Deprecated == null) return BadRequest(new { message = "It is not deprecated." });
        cert.Deprecated = null;
        p.Certification = cert;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(_me.CompanyId, "product", id.ToString(), _me.UserId, "product.restore", true, "catalog",
            detail: "Deprecation removed", collapse: false, ct: ct);
        return await One(id, ct);
    }
}
