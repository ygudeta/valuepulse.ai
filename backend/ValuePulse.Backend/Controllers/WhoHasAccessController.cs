using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>Who can reach a resource (owner, custodians, grantees, roles) — shown at the top of every Permissions tab.</summary>
    [Route("access")]
    [ApiController]
    public class WhoHasAccessController : ControllerBase
    {
        private readonly WhoHasAccessService _who;
        public WhoHasAccessController(WhoHasAccessService who) => _who = who;

        [HttpGet("{kind}/{id}/who")]
        public async Task<IActionResult> Get(string kind, string id, CancellationToken ct)
        {
            if (!WhoHasAccessService.Supports(kind)) return NotFound();
            try { return Ok(await _who.GetAsync(kind, id, User, ct)); }
            catch (KeyNotFoundException) { return NotFound(); }
            catch (UnauthorizedAccessException) { return StatusCode(StatusCodes.Status403Forbidden, new { message = "You can't see who has access to this." }); }
        }
    }
}
