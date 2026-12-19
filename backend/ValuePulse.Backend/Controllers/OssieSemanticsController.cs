using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers
{
    public sealed class OssieYamlRequest
    {
        /// <summary>The Ossie semantic model document (YAML; JSON is accepted too).</summary>
        public string Yaml { get; set; } = "";
    }

    public sealed class OssieAssistRequestBody
    {
        /// <summary>The current editor text (empty: start from the draft, else live).</summary>
        public string Yaml { get; set; } = "";
        /// <summary>What PulseIQ should change.</summary>
        public string Prompt { get; set; } = "";
        /// <summary>The selected part of the document, when the request is about it.</summary>
        public string? Selection { get; set; }
    }

    /// <summary>
    /// Product and table semantics as Apache Ossie (incubating) core semantic-model YAML: read (live or draft),
    /// validate, save as a draft, discard, certify. Product routes go through <see cref="SemanticAccessFilter"/>
    /// (company + product permission); table routes through <see cref="TableAccessAttribute"/>.
    /// </summary>
    [ApiController]
    [TypeFilter(typeof(SemanticAccessFilter))]
    public class OssieSemanticsController : ControllerBase
    {
        private readonly OssieSemanticsService _ossie;

        public OssieSemanticsController(OssieSemanticsService ossie) => _ossie = ossie;

        // ------------------------------------------------------------------ products

        /// <summary>The product's semantics as Ossie YAML. version=live (default) or draft; format=yaml returns the bare YAML.</summary>
        [HttpGet("/products/{id}/semantics/ossie")]
        public Task<IActionResult> GetProduct(long id, [FromQuery] string? version, [FromQuery] string? format, CancellationToken ct) =>
            Run(async () => Respond(await _ossie.ExportProductAsync(id, IsDraft(version), ct), format, $"product-{id}"));

        [HttpPost("/products/{id}/semantics/ossie/validate")]
        public Task<IActionResult> ValidateProduct(long id, [FromBody] OssieYamlRequest request, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.ValidateProductAsync(id, request?.Yaml ?? "", ct)));

        /// <summary>Saves the YAML as the product's draft (live semantics unchanged). 422 with the issues when it has errors.</summary>
        [HttpPut("/products/{id}/semantics/ossie/draft")]
        public Task<IActionResult> SaveProductDraft(long id, [FromBody] OssieYamlRequest request, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.SaveProductDraftAsync(id, request?.Yaml ?? "", ct)));

        [HttpDelete("/products/{id}/semantics/ossie/draft")]
        public Task<IActionResult> DiscardProductDraft(long id, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.DiscardProductDraftAsync(id, ct)));

        /// <summary>Makes the draft live. 409 when the live semantics changed since the draft was saved (unless force=true).</summary>
        [HttpPost("/products/{id}/semantics/ossie/certify")]
        public Task<IActionResult> CertifyProduct(long id, [FromQuery] bool force, [FromServices] ValuePulse.Backend.API.Hubs.VerifiedAnswerService verified, CancellationToken ct)
        {
            if (!JwtScopeClaims.HasScope(User, "products", "productCertify"))
                return Task.FromResult<IActionResult>(StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to certify this product." }));
            return Run(async () =>
            {
                var result = await _ossie.CertifyProductAsync(id, force, ct);
                // the product's metrics just changed: verified answers on it must be re-checked
                // best effort: if this fails, the structure fingerprint check at serve time still keeps them from being served
                if (long.TryParse(User.FindFirst("company_id")?.Value, out var company) && company > 0)
                {
                    try { await verified.FlagProductChangedAsync(company, id, "The product's metrics changed. Re-check this answer before it is shown as verified again."); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("VerifiedAnswers")
                            .LogWarning(ex, "Could not mark verified answers for review after certifying product {Product}", id);
                    }
                }
                return Ok(result);
            });
        }

        /// <summary>PulseIQ revises the YAML as asked and returns the whole document with its issues. Never saves.</summary>
        [HttpPost("/products/{id}/semantics/ossie/assist")]
        public Task<IActionResult> AssistProduct(long id, [FromBody] OssieAssistRequestBody request, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.AssistProductAsync(id, request?.Yaml ?? "", request?.Prompt ?? "", request?.Selection, ct)));

        // ------------------------------------------------------------------ tables (repository)

        [TableAccess("repositorySemanticsRead")]
        [HttpGet("/repository/{id}/semantics/ossie")]
        public Task<IActionResult> GetTable(string id, [FromQuery] string? version, [FromQuery] string? format, CancellationToken ct) =>
            Run(async () => Respond(await _ossie.ExportTableAsync(id, IsDraft(version), ct), format, $"table-{id}"));

        [TableAccess("repositorySemanticsRead")]
        [HttpPost("/repository/{id}/semantics/ossie/validate")]
        public Task<IActionResult> ValidateTable(string id, [FromBody] OssieYamlRequest request, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.ValidateTableAsync(id, request?.Yaml ?? "", ct)));

        [TableAccess("repositoryDetailsUpdate")]
        [HttpPut("/repository/{id}/semantics/ossie/draft")]
        public Task<IActionResult> SaveTableDraft(string id, [FromBody] OssieYamlRequest request, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.SaveTableDraftAsync(id, request?.Yaml ?? "", ct)));

        [TableAccess("repositoryDetailsUpdate")]
        [HttpDelete("/repository/{id}/semantics/ossie/draft")]
        public Task<IActionResult> DiscardTableDraft(string id, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.DiscardTableDraftAsync(id, ct)));

        [TableAccess("repositoryDetailsUpdate")]
        [HttpPost("/repository/{id}/semantics/ossie/certify")]
        public Task<IActionResult> CertifyTable(string id, [FromQuery] bool force, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.CertifyTableAsync(id, force, ct)));

        [TableAccess("repositoryDetailsUpdate")]
        [HttpPost("/repository/{id}/semantics/ossie/assist")]
        public Task<IActionResult> AssistTable(string id, [FromBody] OssieAssistRequestBody request, CancellationToken ct) =>
            Run(async () => Ok(await _ossie.AssistTableAsync(id, request?.Yaml ?? "", request?.Prompt ?? "", request?.Selection, ct)));

        // ------------------------------------------------------------------ no context

        /// <summary>Schema + reference checks only (no table context), e.g. for a file before choosing where it goes.</summary>
        [HttpPost("/semantic-views/ossie/validate")]
        public IActionResult Validate([FromBody] OssieYamlRequest request) =>
            Ok(OssieSemanticsService.ValidateStandalone(request?.Yaml ?? ""));

        // ------------------------------------------------------------------ helpers

        private static bool IsDraft(string? version) => string.Equals(version, "draft", StringComparison.OrdinalIgnoreCase);

        private IActionResult Respond(OssieSemanticsResponse response, string? format, string fileStem)
        {
            if (!string.Equals(format, "yaml", StringComparison.OrdinalIgnoreCase)) return Ok(response);
            Response.Headers["Content-Disposition"] = $"inline; filename=\"{fileStem}.semantic_model.yaml\"";
            return Content(response.Yaml, "application/yaml; charset=utf-8");
        }

        private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
        {
            try
            {
                return await action();
            }
            catch (OssieSemanticsException ex)
            {
                return StatusCode(ex.Status, new { message = ex.Message, details = ex.Details });
            }
        }
    }
}
