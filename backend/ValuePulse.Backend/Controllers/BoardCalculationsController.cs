using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Serialization;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Services;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Calculated fields on a dashboard: a formula checked on the board's data before it is saved or used.</summary>
[ApiController]
[Authorize]
public sealed class BoardCalculationsController : ControllerBase
{
    private readonly BoardFilteringService _boards;
    private readonly IResourceAccessEvaluator _access;

    public BoardCalculationsController(BoardFilteringService boards, IResourceAccessEvaluator access)
    {
        _boards = boards; _access = access;
    }

    public sealed class CheckInput
    {
        [JsonPropertyName("semantic")] public string? Semantic { get; set; }
        [JsonPropertyName("formula")] public string? Formula { get; set; }
        [JsonPropertyName("kind")] public string? Kind { get; set; }
    }

    [HttpPost("/bi/{id}/calculations/check")]
    public async Task<IActionResult> Check(string id, [FromBody] CheckInput body)
    {
        // writing a field is editing the board
        if (!await _access.HasBiBoardPermissionAsync(id, "biBoardUpdate", User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You can't edit this dashboard." });
        try { return Ok(await _boards.CheckCalculationAsync(id, body.Semantic ?? "", body.Formula ?? "", body.Kind)); }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
    }
}
