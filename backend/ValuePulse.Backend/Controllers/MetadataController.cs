using Azure;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers
{

    [ApiController]
    [Route("api/v1/internal/metadata")]
    public class MetadataController : ControllerBase
    {
        private readonly ArangoGraphService _arangoService;
        private readonly ILogger<MetadataController> _logger;

        public MetadataController(ArangoGraphService arangoService, ILogger<MetadataController> logger)
        {
            _arangoService = arangoService;
            _logger = logger;
        }

        /// <summary>
        /// Streams the complete metadata hierarchy for a specific tenant.
        /// This endpoint is designed for service-to-service communication.
        /// </summary>
        /// <param name="tenantId">The unique identifier for the tenant.</param>
        [HttpGet("{tenantId}")]
        [Produces("application/json")]
        public async Task GetMetadataForTenant(string tenantId)
        {
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                HttpContext.Response.StatusCode = 400;
                await HttpContext.Response.WriteAsync("Tenant ID must be provided.");
                return;
            }

            _logger.LogInformation("Streaming metadata request received for tenant: {TenantId}", tenantId);

            try
            {
                var metadataStream = _arangoService.GetFullMetadataForTenantStreamAsync(tenantId);

                Response.ContentType = "application/json";

                // Manually stream a JSON array to the response body. This is highly memory-efficient.
                await Response.WriteAsync("[");

                bool firstItem = true;
                await foreach (var vertex in metadataStream.WithCancellation(HttpContext.RequestAborted))
                {
                    if (!firstItem)
                    {
                        await Response.WriteAsync(",");
                    }

                    // Serialize and write one object at a time directly to the response stream
                    await JsonSerializer.SerializeAsync(Response.Body, vertex, cancellationToken: HttpContext.RequestAborted);
                    firstItem = false;
                }

                await Response.WriteAsync("]");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while streaming metadata for tenant {TenantId}", tenantId);
                if (!Response.HasStarted)
                {
                    Response.StatusCode = 500;
                    await Response.WriteAsync("An internal server error occurred.");
                }
            }
        }
    }

}


