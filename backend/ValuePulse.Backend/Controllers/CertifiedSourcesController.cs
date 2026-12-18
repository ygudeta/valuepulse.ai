using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using Valuepulse.Backend.Agents.Pipeline;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>
    /// The company default for PulseIQ "Certified sources only" (off / on / choose). Everyone signed in may read it (the chat
    /// needs it to show the toggle); only administrators who can edit roles change it. Stored with the company's governance
    /// settings (graph store, no schema migration); a configuration value is only the fallback when nothing was saved.
    /// </summary>
    [Authorize]
    [ApiController]
    [ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("Governance")]
    [Route("system/certified-sources")]
    public class CertifiedSourcesController : ControllerBase
    {
        private readonly IConfiguration _config;
        private readonly GovernanceSettingsService _settings;
        private readonly ICurrentUserContext _current;

        public CertifiedSourcesController(IConfiguration config, GovernanceSettingsService settings, ICurrentUserContext current)
        { _config = config; _settings = settings; _current = current; }

        public sealed record ModePayload(string? Mode);

        /// <summary>Config fallback: PulseIQ:CertifiedSourcesMode:{companyId}, else PulseIQ:CertifiedSourcesMode.</summary>
        public static string? ConfiguredMode(IConfiguration? config, string? companyId) =>
            (!string.IsNullOrEmpty(companyId) ? config?["PulseIQ:CertifiedSourcesMode:" + companyId] : null) ?? config?["PulseIQ:CertifiedSourcesMode"];

        /// <summary>The saved company default, else the configuration fallback. Unknown or missing values mean off (see NormalizeMode).</summary>
        public static async Task<string?> CompanyModeAsync(IServiceProvider services, string? companyId)
        {
            if (long.TryParse(companyId, out var id) && id > 0 && services.GetService(typeof(GovernanceSettingsService)) is GovernanceSettingsService gs)
            {
                var (doc, readable) = await gs.GetWithStatusAsync(id);
                // the saved default cannot be read and was never loaded: a compliance control fails closed, not open
                if (!readable) return CertifiedSourcesPolicy.On;
                if (!string.IsNullOrWhiteSpace(doc.CertifiedSourcesMode)) return doc.CertifiedSourcesMode;
            }
            return ConfiguredMode(services.GetService(typeof(IConfiguration)) as IConfiguration, companyId);
        }

        [HttpGet]
        public async Task<IActionResult> Get() =>
            Ok(new { mode = CertifiedSourcesPolicy.NormalizeMode(await CompanyModeAsync(HttpContext.RequestServices, User.FindFirst("company_id")?.Value)) });

        /// <summary>Admin only: set the company default to off, on or choose.</summary>
        [HttpPut]
        public async Task<IActionResult> Put([FromBody] ModePayload payload)
        {
            if (!JwtScopeClaims.HasScope(User, "governance", "governancePage") || !JwtScopeClaims.HasScope(User, "roles", "roleUpdate"))
                return StatusCode(403, new { message = "Only administrators can change the Certified sources only default." });
            var mode = (payload.Mode ?? "").Trim().ToLowerInvariant();
            if (mode is not ("off" or "on" or "choose")) return BadRequest(new { message = "mode is off, on or choose." });
            HttpContext.Items[AuditChangesFilter.AuditIdItem] = "certified-sources";
            HttpContext.Items[AuditChangesFilter.AuditNameItem] = "Certified sources only (" + mode + ")";
            GovernanceSettingsDoc d;
            try { d = await _settings.SaveCertifiedSourcesAsync(_current.CompanyId, mode, User.Identity?.Name); }
            catch (GovernanceSettingsUnavailableException)
            {
                // the current settings can't be read: nothing was written, so the company's other settings stay as they are
                return StatusCode(503, new { message = "The governance settings can't be reached right now. Nothing was changed; please try again." });
            }
            return Ok(new { mode = CertifiedSourcesPolicy.NormalizeMode(d.CertifiedSourcesMode) });
        }
    }
}
