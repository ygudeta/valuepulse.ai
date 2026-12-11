using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.AIModels;
using ValuePulse.Backend.Models.API.Base;

namespace ValuePulse.Backend.API.Controllers;

[Route("aimodels")]
[ApiController]
public class AiModelsController : ControllerBase
{
    private readonly AiModelCatalogService _catalog;
    private readonly ICurrentUserContext _currentUser;
    private readonly AiProviderDirectory _directory;

    public AiModelsController(AiModelCatalogService catalog, ICurrentUserContext currentUser, AiProviderDirectory directory)
    {
        _catalog = catalog;
        _currentUser = currentUser;
        _directory = directory;
    }

    [HttpGet("providers")]
    public async Task<ActionResult<IReadOnlyList<AiProviderDto>>> GetProviders(CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelsList"))
            return Forbid();

        var providers = await _catalog.GetProvidersAsync(_currentUser.CompanyId, cancellationToken);
        return Ok(providers);
    }

    [HttpGet("models")]
    public async Task<ActionResult<IReadOnlyList<AiModelDto>>> GetAllModels(CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelsList"))
            return Forbid();

        var models = await _catalog.GetAllModelsAsync(cancellationToken);
        return Ok(models);
    }

    [HttpGet("providers/{id}")]
    public async Task<ActionResult<IReadOnlyList<AiModelDto>>> GetModels(string id, CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelsList"))
            return Forbid();

        var models = await _catalog.GetModelsAsync(_currentUser.CompanyId, id, cancellationToken);
        return Ok(models);
    }

    [HttpGet("components")]
    public async Task<ActionResult<IReadOnlyList<AiComponentDto>>> GetComponents(CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelsList"))
            return Forbid();

        var components = await _catalog.GetComponentsAsync(_currentUser.CompanyId, cancellationToken);
        return Ok(components);
    }

    [HttpPut("providers/{id}/settings")]
    public async Task<ActionResult<DocumentApiResponse<object>>> SaveProviderSettings(
        string id,
        [FromBody] AiProviderSettingsPayload payload,
        CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelUpdate"))
            return Forbid();

        var configuration = await _catalog.SaveProviderSettingsAsync(
            _currentUser.CompanyId,
            _currentUser.UserId,
            id,
            payload.Settings,
            cancellationToken);

        return Ok(new DocumentApiResponse<object>
        {
            Meta = new MetaDocument(),
            Data = new
            {
                configuration.ProviderId,
                configuration.Status,
                settings = AiModelCatalogService.MaskSettings(configuration.Settings)
            }
        });
    }

    [HttpPost("components/{id}")]
    public async Task<ActionResult<AiComponentDto>> CreateComponentModel(
        string id,
        [FromBody] AiComponentModelSelectionPayload payload,
        CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelUpdate"))
            return Forbid();

        try
        {
            await _catalog.CreateComponentSelectionAsync(_currentUser.CompanyId, id, payload, cancellationToken);
            var component = await _catalog.GetComponentAsync(_currentUser.CompanyId, id, cancellationToken);
            return component == null ? NotFound() : StatusCode(StatusCodes.Status201Created, component);
        }
        catch (AiComponentSelectionException ex)
        {
            return StatusCode(ex.StatusCode, new { message = ex.Message });
        }
    }

    [HttpPut("components/{id}")]
    public async Task<ActionResult<AiComponentDto>> UpdateComponentModel(
        string id,
        [FromBody] AiComponentModelSelectionPayload payload,
        CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelUpdate"))
            return Forbid();

        try
        {
            await _catalog.UpdateComponentSelectionAsync(_currentUser.CompanyId, id, payload, cancellationToken);
            var component = await _catalog.GetComponentAsync(_currentUser.CompanyId, id, cancellationToken);
            return component == null ? NotFound() : Ok(component);
        }
        catch (AiComponentSelectionException ex)
        {
            return StatusCode(ex.StatusCode, new { message = ex.Message });
        }
    }

    [HttpDelete("components/{id}")]
    public async Task<ActionResult<AiComponentDto>> DeleteComponentModel(string id, CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelUpdate"))
            return Forbid();

        try
        {
            await _catalog.DeleteComponentSelectionAsync(_currentUser.CompanyId, id, cancellationToken);
            var component = await _catalog.GetComponentAsync(_currentUser.CompanyId, id, cancellationToken);
            return component == null ? NotFound() : Ok(component);
        }
        catch (AiComponentSelectionException ex)
        {
            return StatusCode(ex.StatusCode, new { message = ex.Message });
        }
    }

    [HttpPost("providers/{id}/test")]
    public async Task<IActionResult> TestProvider(string id, CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelUpdate"))
            return Forbid();

        var (ok, message) = await _directory.TestAsync(_currentUser.CompanyId, id, cancellationToken);
        await _catalog.MarkProviderTestedAsync(_currentUser.CompanyId, id, succeeded: ok, cancellationToken);
        return Ok(new { ok, message, status = ok ? "configured" : "invalid" });
    }

    [HttpGet("usage")]
    public async Task<ActionResult<CollectionApiResponse<AiUsageGroupDto>>> GetUsage(
        [FromQuery] string? groupBy,
        CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelsList"))
            return Forbid();

        var groups = await _catalog.GetUsageGroupsAsync(_currentUser.CompanyId, groupBy, cancellationToken);
        return Ok(new CollectionApiResponse<AiUsageGroupDto>
        {
            Meta = new MetaCollection { Total = groups.Count, Limit = groups.Count, Skip = 0 },
            Data = groups.ToList()
        });
    }

    [HttpGet("usage/summary")]
    public async Task<ActionResult<DocumentApiResponse<AiUsageSummaryDto>>> GetUsageSummary(CancellationToken cancellationToken)
    {
        if (!HasPermission("aimodelsList"))
            return Forbid();

        return Ok(new DocumentApiResponse<AiUsageSummaryDto>
        {
            Meta = new MetaDocument(),
            Data = await _catalog.GetUsageSummaryAsync(_currentUser.CompanyId, cancellationToken)
        });
    }

    private bool HasPermission(string permissionKey) =>
        JwtScopeClaims.HasScope(User, "aimodels", permissionKey);
}
