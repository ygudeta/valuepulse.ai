using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Engines;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Composable engines (Trino, Spark, DuckDB) that read Iceberg REST catalogs of existing connections.</summary>
[ApiController]
[Authorize]
[Route("/composable-engines")]
public sealed class ComposableEnginesController : ControllerBase
{
    private readonly ComposableEngineService _engines;

    public ComposableEnginesController(ComposableEngineService engines) => _engines = engines;

    [HttpGet]
    public Task<IActionResult> List(CancellationToken ct) => Guard("connectionsList", async () => Ok(await _engines.ListAsync(ct)));

    [HttpPost]
    public Task<IActionResult> Create([FromBody] EngineSaveRequest req, CancellationToken ct) => Guard("connectionCreate", async () => Ok(await _engines.SaveAsync(null, req, ct)));

    [HttpPut("{key}")]
    public Task<IActionResult> Update(string key, [FromBody] EngineSaveRequest req, CancellationToken ct) => Guard("connectionUpdate", async () => Ok(await _engines.SaveAsync(key, req, ct)));

    [HttpDelete("{key}")]
    public Task<IActionResult> Delete(string key, CancellationToken ct) => Guard("connectionDelete", async () =>
    {
        await _engines.DeleteAsync(key, ct);
        return NoContent();
    });

    /// <summary>Registers the catalogs on the engine with fresh tokens, lists their tables and reads one (vended credentials).</summary>
    [HttpPost("{key}/test")]
    public Task<IActionResult> Test(string key, [FromQuery] string? catalog, CancellationToken ct) =>
        Guard("connectionsList", async () => Ok(await _engines.TestAsync(key, ct, string.IsNullOrWhiteSpace(catalog) ? null : catalog)));

    private async Task<IActionResult> Guard(string permission, Func<Task<IActionResult>> action)
    {
        if (!JwtScopeClaims.HasScope(User, "connections", permission))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        try
        {
            return await action();
        }
        catch (EngineException ex)
        {
            return StatusCode(ex.Status, new { message = ex.Message });
        }
    }
}
