using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Valuepulse.Backend.Agents.Pipeline;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>The company default for PulseIQ "Certified sources only", so the chat knows whether to show the toggle.</summary>
    [Authorize]
    [ApiController]
    [Route("system/certified-sources")]
    public class CertifiedSourcesController : ControllerBase
    {
        private readonly IConfiguration _config;

        public CertifiedSourcesController(IConfiguration config) => _config = config;

        /// <summary>Config key for the company default: PulseIQ:CertifiedSourcesMode:{companyId}, else PulseIQ:CertifiedSourcesMode.</summary>
        public static string? ConfiguredMode(IConfiguration? config, string? companyId) =>
            (!string.IsNullOrEmpty(companyId) ? config?["PulseIQ:CertifiedSourcesMode:" + companyId] : null) ?? config?["PulseIQ:CertifiedSourcesMode"];

        [HttpGet]
        public IActionResult Get() =>
            Ok(new { mode = CertifiedSourcesPolicy.NormalizeMode(ConfiguredMode(_config, User.FindFirst("company_id")?.Value)) });
    }
}
