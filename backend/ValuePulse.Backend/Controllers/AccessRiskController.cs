using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers
{
    public sealed class AccessGrantExpireRequest
    {
        [JsonPropertyName("days")] public int Days { get; set; }
    }

    public sealed class AccessGrantBulkRequest
    {
        /// <summary>expire | revoke</summary>
        [JsonPropertyName("action")] public string Action { get; set; } = "";
        [JsonPropertyName("days")] public int? Days { get; set; }
        [JsonPropertyName("grantIds")] public List<string> GrantIds { get; set; } = new();
    }

    /// <summary>
    /// Access risk for data products (asset and 360): who holds standing, unused or elevated access, and one-click
    /// fixes (expire in N days, revoke). Changes go through <see cref="IResourceGrantService"/>, so the usual
    /// product-owner / permission-management checks and the time-bound access policy still apply per grant.
    /// </summary>
    [Route("governance/access-risk")]
    [ApiController]
    public class AccessRiskController : ControllerBase
    {
        private readonly AccessRiskService _risk;
        private readonly IResourceGrantService _grants;
        private readonly AppDbContext _db;
        private readonly ICurrentUserContext _current;

        public AccessRiskController(AccessRiskService risk, IResourceGrantService grants, AppDbContext db, ICurrentUserContext current)
        {
            _risk = risk;
            _grants = grants;
            _db = db;
            _current = current;
        }

        private bool CanView() =>
            JwtScopeClaims.HasScope(User, "products", "productPermissionsList") ||
            JwtScopeClaims.HasScope(User, "connections", "connectionPermissionsList");

        [HttpGet]
        public async Task<ActionResult<AccessRiskSummaryDto>> Get(CancellationToken ct)
        {
            if (!CanView()) return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to review access to data products or connections." });
            return Ok(await _risk.GetAsync(ct));
        }

        [HttpPost("grants/{grantId:guid}/expire")]
        public async Task<IActionResult> Expire(Guid grantId, [FromBody] AccessGrantExpireRequest request, CancellationToken ct)
        {
            var (ok, error) = await ExpireOneAsync(grantId, request.Days, ct);
            return ok ? NoContent() : BadRequest(new { message = error });
        }

        [HttpDelete("grants/{grantId:guid}")]
        public async Task<IActionResult> Revoke(Guid grantId, CancellationToken ct)
        {
            var (ok, error) = await RevokeOneAsync(grantId, ct);
            return ok ? NoContent() : BadRequest(new { message = error });
        }

        /// <summary>Applies one action to many grants; reports which ones failed and why instead of stopping.</summary>
        [HttpPost("grants/bulk")]
        public async Task<IActionResult> Bulk([FromBody] AccessGrantBulkRequest request, CancellationToken ct)
        {
            var done = 0;
            var failed = new List<object>();
            foreach (var id in request.GrantIds.Distinct())
            {
                if (!Guid.TryParse(id, out var gid)) { failed.Add(new { id, reason = "Unknown grant." }); continue; }
                var (ok, error) = request.Action switch
                {
                    "expire" => await ExpireOneAsync(gid, request.Days ?? 0, ct),
                    "revoke" => await RevokeOneAsync(gid, ct),
                    _ => (false, $"Unknown action '{request.Action}'."),
                };
                if (ok) done++; else failed.Add(new { id, reason = error });
            }
            return Ok(new { done, failed });
        }

        private async Task<(bool Ok, string? Error)> ExpireOneAsync(Guid grantId, int days, CancellationToken ct)
        {
            if (days < 1 || days > 365) return (false, "Choose between 1 and 365 days.");
            var g = await FindAsync(grantId, ct);
            if (g == null) return (false, "Grant not found.");
            try
            {
                var until = DateTime.UtcNow.Date.AddDays(days + 1).AddSeconds(-1);
                return await _grants.SetExpiryAsync(g.Value.Kind, g.Value.ResourceId, grantId, until, User, ct) != null
                    ? (true, null) : (false, "Grant not found.");
            }
            catch (UnauthorizedAccessException) { return (false, "You can't manage access to this resource."); }
            catch (InvalidOperationException ex) { return (false, ex.Message); }
        }

        private async Task<(bool Ok, string? Error)> RevokeOneAsync(Guid grantId, CancellationToken ct)
        {
            var g = await FindAsync(grantId, ct);
            if (g == null) return (false, "Grant not found.");
            try
            {
                return await _grants.DeleteAsync(g.Value.Kind, g.Value.ResourceId, grantId, User, ct) ? (true, null) : (false, "Grant not found.");
            }
            catch (UnauthorizedAccessException) { return (false, "You can't manage access to this resource."); }
        }

        private async Task<(string Kind, string ResourceId)?> FindAsync(Guid grantId, CancellationToken ct)
        {
            var g = await _db.ResourceGrants.AsNoTracking()
                .Where(x => x.Id == grantId && x.CompanyId == _current.CompanyId
                    && (x.ResourceKind == ResourceGrantKinds.Product || x.ResourceKind == ResourceGrantKinds.Connection))
                .Select(x => new { x.ResourceKind, x.ResourceId })
                .FirstOrDefaultAsync(ct);
            return g == null ? null : (g.ResourceKind, g.ResourceId);
        }
    }
}
