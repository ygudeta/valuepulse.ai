using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Services; // Namespace for SearchIndexerService

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [Route("api/admin/search")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = "BackofficeAdmin")] // re-indexes every company's search data
    public class SearchAdminController : ControllerBase
    {
        private readonly IBackgroundTaskQueue _queue;

        public SearchAdminController(IBackgroundTaskQueue queue)
        {
            _queue = queue;
        }

        [HttpGet("reindex-all")]
        public IActionResult ReindexAll()
        {
            // We queue a lambda that accepts (sp, token).
            // 'sp' is the ServiceProvider created by the Background Worker for this specific job.
            _queue.QueueBackgroundWorkItem(async (sp, token) =>
            {
                // CRITICAL: Resolve the service FROM the 'sp' provided by the queue.
                // This ensures a fresh Scope is used and AppDbContext is alive.
                using var scope = sp.CreateScope();
                var indexer = scope.ServiceProvider.GetRequiredService<SearchIndexerService>();

                // Run the heavy tasks
                await indexer.IndexProductsAsync();
                //await indexer.IndexExplorerQueriesAsync();
                //await indexer.IndexBiAssetsAsync();
            });

            return Accepted(new { message = "Full re-indexing job queued." });
        }

        [HttpGet("reindex-products")]
        public IActionResult ReindexProducts()
        {
            _queue.QueueBackgroundWorkItem(async (sp, token) =>
            {
                using var scope = sp.CreateScope();
                var indexer = scope.ServiceProvider.GetRequiredService<SearchIndexerService>();
                await indexer.IndexProductsAsync();
            });

            return Accepted(new { message = "Products re-indexing queued." });
        }
    }
}