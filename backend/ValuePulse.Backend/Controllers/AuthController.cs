using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>
    /// Legacy token-exchange endpoints (removed). Use server-side BFF login at <c>/bff/login/{provider}</c> instead.
    /// </summary>
    [ApiController]
    [Route("auth")]
    [AllowAnonymous]
    public class AuthController : ControllerBase
    {
        private const int Gone = StatusCodes.Status410Gone;

        private IActionResult GoneResult(string provider) => StatusCode(Gone, new
        {
            message = $"POST /auth/{provider} is no longer supported. Use browser navigation to the BFF login endpoint with returnUrl, then call the API with credentials: 'include'.",
            bffLoginPath = $"/bff/login/{provider}",
            docs = "See docs/AUTH_SETUP_AND_UI.md for BFF setup.",
        });

        [HttpPost("google")]
        public IActionResult Google() => GoneResult("google");

        [HttpPost("github")]
        public IActionResult Github() => GoneResult("github");

        [HttpPost("microsoft")]
        public IActionResult Microsoft() => GoneResult("microsoft");
    }
}
