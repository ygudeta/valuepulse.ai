using ValuePulse.Backend.Models.API.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;

// For more information on enabling Web API for empty projects, visit https://go.microsoft.com/fwlink/?LinkID=397860

namespace ValuePulse.Backend.API.Controllers
{
    [Route("[controller]")]
    [ApiController]
    public class EnumsController : ControllerBase
    {
        public AppDbContext _context;

        public EnumsController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet("authentications")]
        public async Task<ActionResult<Dictionary<string, AuthMethodDetails>>> GetAuths()
        {
            var dictionary = AuthMethodProvider.CreateAuthMethods();
            return Ok(dictionary);
        }

        [HttpGet("platforms")]
        public async Task<ActionResult<Dictionary<string, Platform>>> GetPlatforms()
        {
            var dictionary = PlatformProvider.GetPlatforms(); 


            return Ok(dictionary);
        }

        /// <summary>The column classification taxonomy (one source of truth with the AI classifier).</summary>
        [HttpGet("classifications")]
        public ActionResult<object> GetClassifications() =>
            Ok(ClassificationTaxonomy.Categories.Select(c => new { key = c.Key, label = c.Label, attributes = c.Attributes.Select(a => new { key = a.Key, label = a.Label }) }));

        [HttpGet("flags")]
        public async Task<ActionResult<Dictionary<string, object>>> GetFlags()
        {
            var dictionary = FlagsDictionary.CreateDataDictionary();
            return Ok(dictionary);
        }


        /// <summary>Returns the governance permission catalog as a JSON array: <c>[{ "key", "label", "permissions": [{ "key", "label" }] }, ...]</c>.</summary>
        //[AllowAnonymous]
        /// <summary>
        /// Industries and their suggested business domains. Every company gets <c>core</c>;
        /// choosing an industry adds that industry's <c>domains</c>.
        /// </summary>
        [HttpGet("industries")]
        public ActionResult<object> GetIndustries()
        {
            static object Domain(DomainSeed d) => new { name = d.Name, @short = d.Short, symbol = $"vp:i-[mdi--{d.Icon}]", color = d.Color };
            return Ok(new
            {
                core = DefaultDomains.Core.Select(Domain),
                industries = DefaultDomains.Industries.Select(i => new
                {
                    key = i.Key,
                    label = i.Label,
                    symbol = $"vp:i-[mdi--{i.Icon}]",
                    domains = i.Domains.Select(Domain),
                }),
            });
        }

        public sealed class IndustrySuggestRequest
        {
            public string? Industry { get; set; }
        }

        /// <summary>
        /// AI-suggested domains for an industry that isn't in the catalog (e.g. "Mining").
        /// Returns only industry-specific domains; the client adds them on top of <c>core</c>.
        /// </summary>
        [HttpPost("industries/suggest")]
        public async Task<ActionResult<object>> SuggestIndustryDomains(
            [FromBody] IndustrySuggestRequest request,
            [FromServices] ValuePulse.Backend.API.Services.Company.IndustryDomainGenerator generator,
            CancellationToken cancellationToken)
        {
            var industry = request?.Industry?.Trim();
            if (string.IsNullOrWhiteSpace(industry))
                return BadRequest(new { message = "Please type an industry." });

            // A catalog industry needs no AI: return its built-in pack.
            var known = DefaultDomains.Industries.FirstOrDefault(i =>
                string.Equals(i.Key, industry, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(i.Label, industry, StringComparison.OrdinalIgnoreCase));
            static object Domain(DomainSeed d) => new { name = d.Name, @short = d.Short, symbol = $"vp:i-[mdi--{d.Icon}]", color = d.Color };
            if (known != null)
                return Ok(new { industry = known.Label, key = known.Key, generated = false, domains = known.Domains.Select(Domain) });

            try
            {
                var domains = await generator.GenerateAsync(industry, cancellationToken);
                return Ok(new { industry, key = (string?)null, generated = true, domains = domains.Select(Domain) });
            }
            catch (ValuePulse.Backend.API.Services.Company.IndustryDomainGenerator.GenerationException ex)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message });
            }
        }

        [HttpGet("permissions")]
        [ProducesResponseType(typeof(IReadOnlyList<GovernancePermissionScopeDto>), StatusCodes.Status200OK)]
        public ActionResult<IReadOnlyList<GovernancePermissionScopeDto>> GetPermissions() =>
            Ok(GovernancePermissionDictionary.CreateScopes());

        /// <summary>Ready-made roles (Business user, Data steward, Data engineer): starting permission sets for a new role.</summary>
        [HttpGet("role-templates")]
        public ActionResult<IReadOnlyList<RoleTemplateDto>> GetRoleTemplates() => Ok(RoleTemplates.List());


    }
}
