using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>
    /// Company-defined access levels for data products and connections (?kind=), reusable permission bundles
    /// shown in "Grant access".
    /// Anyone who can grant product access can use them; creating, changing or deleting them requires the
    /// permission to manage product grants.
    /// </summary>
    [ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("AccessLevel")]
    [Route("governance/access-levels")]
    [ApiController]
    public class AccessLevelsController : ControllerBase
    {
        private readonly AccessLevelService _levels;

        public AccessLevelsController(AccessLevelService levels) => _levels = levels;

        /// <summary>?kind=product (default) | connection</summary>
        private string Kind => string.Equals(Request.Query["kind"], ResourceGrantKinds.Connection, StringComparison.OrdinalIgnoreCase)
            ? ResourceGrantKinds.Connection : ResourceGrantKinds.Product;
        private string Scope => Kind == ResourceGrantKinds.Connection ? "connections" : "products";
        private string Prefix => Kind == ResourceGrantKinds.Connection ? "connection" : "product";
        private bool Has(string permission) => JwtScopeClaims.HasScope(User, Scope, Prefix + permission);
        private bool CanUse() => Has("PermissionCreate") || Has("PermissionUpdate") || Has("PermissionsList");
        private bool CanManage() => Has("PermissionCreate") && Has("PermissionUpdate");
        private ObjectResult Denied() => StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to manage access levels." });

        [HttpGet]
        public async Task<IActionResult> List(CancellationToken ct) =>
            CanUse() ? Ok(await _levels.ListAsync(Kind, ct)) : Denied();

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] AccessLevelWritePayload payload, CancellationToken ct)
        {
            if (!CanManage()) return Denied();
            try { return Ok(await _levels.CreateAsync(Kind, payload, ct)); }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, [FromBody] AccessLevelWritePayload payload, CancellationToken ct)
        {
            if (!CanManage()) return Denied();
            try
            {
                var r = await _levels.UpdateAsync(Kind, id, payload, ct);
                return r == null ? NotFound() : Ok(r);
            }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        {
            if (!CanManage()) return Denied();
            return await _levels.DeleteAsync(Kind, id, ct) ? NoContent() : NotFound();
        }
    }
}
