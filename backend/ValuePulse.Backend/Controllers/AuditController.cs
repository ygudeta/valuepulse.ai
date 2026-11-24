using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>Audit tab for data products (asset, 360) and connections: access in ValuePulse and in the source platform.</summary>
    [Route("audit")]
    [ApiController]
    public class AuditController : ControllerBase
    {
        private readonly AuditService _audit;
        private readonly IResourceAccessEvaluator _access;

        public AuditController(AuditService audit, IResourceAccessEvaluator access)
        {
            _audit = audit;
            _access = access;
        }

        private async Task<bool> CanReadAsync(string kind, string id, CancellationToken ct) =>
            long.TryParse(id, out var n) && kind switch
            {
                ResourceGrantKinds.Product => await _access.HasProductPermissionAsync(n, "productAuditRead", User, ct),
                ResourceGrantKinds.Connection => await _access.HasConnectionPermissionAsync(n, "connectionAuditRead", User, ct),
                _ => false,
            };

        [HttpGet("{kind}/{id}")]
        public async Task<IActionResult> Trail(string kind, string id, [FromQuery] int days = 30, CancellationToken ct = default) =>
            await CanReadAsync(kind, id, ct) ? Ok(await _audit.GetTrailAsync(kind, id, days, ct)) : Denied();

        [HttpGet("{kind}/{id}/source")]
        public async Task<IActionResult> Source(string kind, string id, [FromQuery] int days = 30, CancellationToken ct = default) =>
            await CanReadAsync(kind, id, ct) ? Ok(await _audit.GetSourceAsync(kind, id, days, ct)) : Denied();

        private ObjectResult Denied() => StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to see this audit trail." });
    }
}
