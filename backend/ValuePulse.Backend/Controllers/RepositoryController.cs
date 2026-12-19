using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.API.Enum;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Services.DataQuality;


namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [Route("repository")]
    [Produces("application/json")]
    public class RepositoryController : ControllerBase
    {
        private readonly RepositoryService _repositoryService;
        private readonly DataQualityService _dataQualityService;
        private readonly DataQualityRuleGeneratorService _dataQualityRuleGeneratorService;
        private readonly RepositoryQualityLoader _repositoryQualityLoader;
        private readonly AppDbContext _context;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IResourceAccessEvaluator _resourceAccess;
        private readonly IEffectivePermissionsService _effectivePermissions;

        public RepositoryController(
            RepositoryService repositoryService,
            DataQualityService dataQualityService,
            DataQualityRuleGeneratorService dataQualityRuleGeneratorService,
            RepositoryQualityLoader repositoryQualityLoader,
            AppDbContext context,
            IResourceGrantService grantService,
            IResourceGrantEmbedService grantEmbed,
            IResourceAccessEvaluator resourceAccess,
            IEffectivePermissionsService effectivePermissions)
        {
            _repositoryService = repositoryService;
            _dataQualityService = dataQualityService;
            _dataQualityRuleGeneratorService = dataQualityRuleGeneratorService;
            _repositoryQualityLoader = repositoryQualityLoader;
            _context = context;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _resourceAccess = resourceAccess;
            _effectivePermissions = effectivePermissions;
        }

        [HttpGet]
        [ProducesResponseType(typeof(CollectionApiResponse<RepositoryBase>), 200)]
        [ProducesResponseType(typeof(IEnumerable<RepositoryBase>), 200)]
        [ProducesResponseType(typeof(string), 400)]
        public async Task<IActionResult> GetRepositoryList(
            [FromQuery] string? from,
            [FromQuery] string? entity,
            [FromQuery] Query? query,
            [FromQuery(Name = "")] RepositoryFilter? filter,
            [FromQuery] bool deep = false,
            [FromQuery] string? tag = null,
            CancellationToken ct = default)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(entity))
                {
                    var companyConnections = await HttpContext.RequestServices.GetRequiredService<TenantScope>()
                        .ConnectionIdsAsync(HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>().CompanyId, ct);
                    if (!string.IsNullOrWhiteSpace(tag))
                    {
                        // a tag brought in from the source ("name" or "name:value"): only tables that carry it and that the
                        // caller may read (same rule as the asset page and the tag options), so a restricted asset never shows
                        var tagged = await ValuePulse.Backend.API.Services.Catalog.SourceCatalogAccess.TagFilterKeysAsync(_context,
                            HttpContext.RequestServices.GetRequiredService<ITableAccessGuard>(), User,
                            HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>().CompanyId, tag,
                            filter?.RepoIds, ct);
                        filter ??= new RepositoryFilter();
                        filter.RepoIds = tagged.Count == 0 ? new List<string> { "-" } : tagged;
                    }
                    var catalog = await _repositoryService.GetRepositoryCatalogAsync(query, filter, deep, companyConnections);
                    var catalogIds = new List<string>();
                    foreach (var row in catalog.Data)
                        CollectRepositoryGrantIds(row, catalogIds);
                    var catalogGrantMap = await _grantEmbed.GetGrantsForManyAsync(ResourceGrantKinds.Repository, catalogIds, User, ct);
                    var catalogPermMap = await _effectivePermissions.GetEffectiveForManyAsync(ResourceGrantKinds.Repository, catalogIds, User, ct);
                    foreach (var row in catalog.Data)
                        await ApplyRepositoryNodeAsync(row, catalogGrantMap, catalogPermMap, User, ct);
                    // tables of hidden data products (Restricted, restricted audience, shared) the caller can't find
                    var hiddenKeys = await HttpContext.RequestServices.GetRequiredService<ITableAccessGuard>().HiddenTableKeysAsync(User, ct);
                    if (hiddenKeys.Count > 0)
                    {
                        var before = catalog.Data.Count();
                        catalog.Data = catalog.Data.Where(r => r.Id == null || !hiddenKeys.Contains(r.Id)).ToList();
                        if (catalog.Meta != null) { var removed = before - catalog.Data.Count(); catalog.Meta.Total = (catalog.Meta.Total ?? 0) > removed ? (catalog.Meta.Total ?? 0) - removed : 0; }
                    }
                    return Ok(catalog);
                }

                if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(entity))
                {
                    return BadRequest("Provide both 'from' and 'entity' for context listing, or omit both for catalog listing.");
                }

                // the listed connection / product / catalog item must belong to the caller's company
                var tenantScope = HttpContext.RequestServices.GetRequiredService<TenantScope>();
                var me = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>().CompanyId;
                var inTenant = from.ToLowerInvariant() switch
                {
                    "connection" => await tenantScope.ConnectionBelongsAsync(me, entity, ct),
                    "product" => long.TryParse(entity, out var pid) && await _context.Products.AnyAsync(p => p.Id == pid && p.CompanyId == me, ct),
                    _ => await tenantScope.CatalogBelongsAsync(me, entity, ct),
                };
                if (!inTenant) return NotFound();

                var result = await _repositoryService.GetRepositoryListAsync(from, entity, null, false, false);
                var platform = new PlatformProfile();
                object department = null;

                switch (from.ToLowerInvariant())
                {
                    case "connection":
                        var connection = await _context.Connections.FindAsync(long.Parse(entity));
                        // Fix: Use PlatformName instead of Type to get the correct icon/label
                        platform = GetPlatformProfile(connection?.PlatformName);
                        break;

                    case "schema":
                        // Logic for schema can be added here if needed
                        break;

                    case "product":
                        var product = await _context.Products
                            .Include(p => p.Connection)
                            .Include(p => p.Company)
                            .FirstOrDefaultAsync(p => p.Id == long.Parse(entity));

                        if (product != null)
                        {
                            // Fix: Use PlatformName for specific platform metadata
                            platform = GetPlatformProfile(product.Connection?.PlatformName);

                            // Hydration: Resolve the Department object from the Company's department list
                            department = product.Company?.Departments?
                                .FirstOrDefault(d => d.Id.ToString() == product.Department);
                        }
                        break;

                    case "repository":
                        // Logic for repository context if applicable
                        break;

                    default:
                        throw new NotSupportedException($"The 'from' value '{from}' is not supported for listing.");
                }

                foreach (var repo in result)
                {
                    repo.Platform = platform;

                    // Hydrate the department into the repository metadata
                    //if (department != null)
                    //{
                    //    repo.Department = department;
                    //}

                    repo.AdditionalData = null;
                }

                var listIds = new List<string>();
                foreach (var repo in result)
                    CollectRepositoryGrantIds(repo, listIds);
                var listGrantMap = await _grantEmbed.GetGrantsForManyAsync(ResourceGrantKinds.Repository, listIds, User, ct);
                var listPermMap = await _effectivePermissions.GetEffectiveForManyAsync(ResourceGrantKinds.Repository, listIds, User, ct);
                foreach (var repo in result)
                    await ApplyRepositoryNodeAsync(repo, listGrantMap, listPermMap, User, ct);

                var hidden = await HttpContext.RequestServices.GetRequiredService<ITableAccessGuard>().HiddenTableKeysAsync(User, ct);
                if (hidden.Count > 0) result = PruneHiddenTables(result, hidden).ToList();
                return Ok(result);
            }
            catch (NotSupportedException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        /// <summary>Drops tables in <paramref name="hidden"/> from a connection's database › schema › table tree.</summary>
        private static IEnumerable<RepositoryBase> PruneHiddenTables(IEnumerable<RepositoryBase> nodes, HashSet<string> hidden)
        {
            foreach (var n in nodes)
            {
                if (n.Id != null && hidden.Contains(n.Id)) continue;
                if (n.Items != null) n.Items = PruneHiddenTables(n.Items, hidden).ToList();
                yield return n;
            }
        }

        [HttpGet("{id}")]
        [ProducesResponseType(typeof(RepositoryBase), 200)]
        [ProducesResponseType(404)]
        [TableAccess("repositoryDetailsRead")]
        public async Task<IActionResult> GetRepositoryDetails(string id, CancellationToken ct = default)
        {
            var result = await _repositoryService.GetRepositoryDetailsAsync("Table/" + id);
            if (result == null) return NotFound();
            var detailIds = new List<string>();
            CollectRepositoryGrantIds(result, detailIds);
            var detailGrantMap = await _grantEmbed.GetGrantsForManyAsync(ResourceGrantKinds.Repository, detailIds, User, ct);
            var detailPermMap = await _effectivePermissions.GetEffectiveForManyAsync(ResourceGrantKinds.Repository, detailIds, User, ct);
            await ApplyRepositoryNodeAsync(result, detailGrantMap, detailPermMap, User, ct);
            return Ok(result);
        }

        [HttpGet("{id}/lineage")]
        [ProducesResponseType(typeof(Lineage), 200)]
        [ProducesResponseType(404)]
        [TableAccess("repositoryLineageRead")]
        public async Task<IActionResult> GetRepositoryLineage(string id, [FromQuery] string? objects = null)
        {
            // objects can be "targets", "sources", or null (for both)
            var result = await _repositoryService.GetRepositoryLineageAsync(id, objects);
            if (result == null) return NotFound();
            // what ValuePulse wrote from or into this table (Explorer saves, DecisionIQ plans, WorkIQ workbooks)
            var user = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
            await _repositoryService.MergePublishedLineageAsync(result,
                HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Data.PublishedLineageService>(), user.CompanyId, objects);
            return Ok(result);
        }

        [HttpGet("lineage/job/{jobId}")]
        [ProducesResponseType(typeof(Lineage), 200)]
        public async Task<IActionResult> GetJobLineage(string jobId, [FromQuery] string? objects = null)
        {
            // objects can be "targets", "sources", or null (for both)
            var result = await _repositoryService.GetLineageByJobIdAsync(jobId, objects);
            return Ok(result);
        }

        //[HttpGet("{id}/lineage")]
        //[ProducesResponseType(typeof(Lineage), 200)]
        //[ProducesResponseType(404)]
        //// MODIFICATION: The method signature is changed to accept the optional 'depth' parameter.
        //public async Task<IActionResult> GetRepositoryLineage(string id, [FromQuery] int? depth)
        //{
        //    Lineage result;
        //    var fullId = "Table/" + id;  
        //    result = await _repositoryService.GetRepositoryDeepLineageAsync(fullId, 5);


        //    //if (depth.HasValue && depth > 1)
        //    //{
        //    //    result = await _repositoryService.GetRepositoryDeepLineageAsync(fullId, depth.Value);
        //    //}
        //    //else
        //    //{
        //    //    // This call remains unchanged, preserving backward compatibility.
        //    //    result = await _repositoryService.GetRepositoryLineageAsync(fullId);
        //    //}

        //    return result == null ? NotFound() : Ok(result);
        //}

        [HttpPost("{id}/query")]
        [ProducesResponseType(typeof(QueryResultTable), 200)]
        [ProducesResponseType(typeof(string), 500)]
        [TableAccess("repositoryQuery")]
        public async Task<IActionResult> ExecuteRepositoryQuery(string id, [FromBody] QueryRequest payload)
        {
            try
            {
                var queryRequestModel = _repositoryService.Attribute(new QueryRequestModel { Input = payload.Input }, id);
                var result = await _repositoryService.ExecuteQueryAsync(id, queryRequestModel);
                return Ok(result.Output);
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        /// <summary>
        /// Runs a query and returns the rows as an Apache Arrow stream for the canvas grid (DuckDB-WASM in the browser).
        /// Up to Query:MaxStreamRows rows (default 1,000,000) on PostgreSQL; other platforms send their usual capped result.
        /// </summary>
        /// <summary>
        /// Sigma-style write-back: saves the grid's shaped result (Explorer) to the table's source system as a new view or
        /// table. With preview=true only returns the statement it would run. Requires Repository Write Back on the table.
        /// </summary>
        [HttpPost("{id}/writeback")]
        [TableAccess("repositoryWriteBack")]
        public async Task<IActionResult> WriteBack(string id, [FromBody] ValuePulse.Backend.API.Services.Data.WriteBackRequest payload, [FromQuery] bool preview, CancellationToken ct)
        {
            var svc = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Data.WriteBackService>();
            var user = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
            try
            {
                if (preview)
                {
                    var p = await svc.PrepareAsync(id, payload, ct);
                    return Ok(new
                    {
                        statement = p.Statement, target = p.Target, platform = p.Connection.PlatformName, connection = p.Connection.Name,
                        schemas = await svc.SchemasAsync(id), exists = await svc.ExistsAsync(id, p.Target),
                    });
                }
                return Ok(await svc.SaveAsync(id, payload, user.CompanyId, user.UserId, ct));
            }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }

        public sealed class GridQueryInput
        {
            public string SourceSql { get; set; } = "";
            /// <summary>the grid's steps: DuckDB SQL over __vp_source__ (one page of rows, a count, a summary)</summary>
            public string Transform { get; set; } = "";
            public int? Limit { get; set; }
        }

        /// <summary>
        /// Warehouse mode: runs the grid's steps in the source (for results too large to bring into the browser) and
        /// streams the rows as Arrow. The steps are translated to the source's dialect and must be read-only.
        /// </summary>
        [HttpPost("{id}/query/grid")]
        [TableAccess("repositoryQuery")]
        public async Task GridQuery(string id, [FromBody] GridQueryInput payload, CancellationToken ct)
        {
            try
            {
                var svc = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Data.WriteBackService>();
                var sql = await svc.PrepareReadAsync(id, payload.SourceSql, payload.Transform, ct);
                await _repositoryService.StreamQueryAsync(id, sql, Math.Clamp(payload.Limit ?? 1000, 1, 100_000), Response, ct);
            }
            catch (Exception ex) when (!Response.HasStarted)
            {
                var refused = DatabaseRefusal(ex);
                Response.StatusCode = ex is KeyNotFoundException ? 404 : ex is InvalidOperationException || refused != null ? 400 : 500;
                await Response.WriteAsJsonAsync(new { message = refused?.Message ?? ex.Message }, ct);
            }
        }

        /// <summary>
        /// The database's own error for a statement it refused (a DbException such as Npgsql's PostgresException or
        /// SqlException, or a driver's SQL error), found in the exception or the ones it wraps; null for anything else
        /// (connection down, timeouts), which stays a server error.
        /// </summary>
        private static Exception? DatabaseRefusal(Exception ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
            {
                if (e is TimeoutException or OperationCanceledException or System.Net.Http.HttpRequestException or System.Net.Sockets.SocketException) return null;
                // SQLSTATE classes that are about the statement or its data, not the connection or the server's resources
                if (e is System.Data.Common.DbException { SqlState: { Length: 5 } state })
                    return state[..2] is "08" or "53" or "57" or "58" or "XX" ? null : e;
                // SQL Server: severity 11-16 is the user's statement; 17+ is the server or the connection
                if (e.GetType().Name == "SqlException" && e.GetType().GetProperty("Class")?.GetValue(e) is byte severity)
                    return severity is >= 11 and <= 16 ? e : null;
            }
            return null;
        }

        /// <summary>
        /// The grid's steps (calculated columns, filters, hidden columns, grouping) written into the query itself, in the
        /// source's dialect: Explorer's "Apply to query" puts it in the editor. Nothing runs here.
        /// </summary>
        [HttpPost("{id}/query/grid/sql")]
        [TableAccess("repositoryQuery")]
        public async Task<IActionResult> GridSql(string id, [FromBody] GridQueryInput payload, CancellationToken ct)
        {
            try
            {
                var svc = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Data.WriteBackService>();
                return Ok(new { sql = await svc.PrepareReadAsync(id, payload.SourceSql, payload.Transform, ct) });
            }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }

        /// <summary>The other tables of the table's database (all schemas), for Explorer lookups.</summary>
        [HttpGet("{id}/siblings")]
        [TableAccess("repositoryQuery")]
        public async Task<IActionResult> Siblings(string id)
        {
            var graph = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var list = await graph.GetSiblingTablesAsync(id.Split('/').Last());
            // newest first: a connection that was re-created leaves older copies of its tables in the graph
            return Ok(list.Where(t => !string.IsNullOrWhiteSpace(t.Id) && !string.IsNullOrWhiteSpace(t.FullName))
                .GroupBy(t => t.FullName, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .Select(t => new { id = t.Id, name = t.Name, path = t.FullName, schema = t.Schema }));
        }

        [HttpPost("{id}/query/arrow")]
        [TableAccess("repositoryQuery")]
        public async Task ExecuteRepositoryQueryArrow(string id, [FromBody] QueryRequest payload, CancellationToken ct)
        {
            var cap = HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue<int?>("Query:MaxStreamRows") ?? 2_000_000;
            var maxRows = Math.Clamp(payload.Limit is > 0 ? payload.Limit.Value : cap, 1, cap);
            try
            {
                if (!string.IsNullOrWhiteSpace(payload.Engine))
                    // composable engine: the statement runs on Trino / Spark / DuckDB over the table's Iceberg REST catalog
                    await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>()
                        .StreamSqlAsync(payload.Engine, id, payload.Input, maxRows, Response,
                            HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Connectors.SqLGlot.SqlGlotClient>(), ct);
                else
                    await _repositoryService.StreamQueryAsync(id, payload.Input, maxRows, Response, ct);
            }
            catch (ValuePulse.Backend.API.Services.Engines.EngineException ex) when (!Response.HasStarted)
            {
                Response.StatusCode = ex.Status;
                await Response.WriteAsJsonAsync(new { message = ex.Message }, ct);
            }
            catch (Exception ex) when (!Response.HasStarted)
            {
                // the database refused the statement (bad column, syntax): the reader's SQL, so 400 with the database's own words
                var refused = DatabaseRefusal(ex);
                Response.StatusCode = ex is KeyNotFoundException ? 404 : ex is InvalidOperationException || refused != null ? 400 : 500;
                var message = refused?.Message ?? ex.Message;
                // the read-only check refuses what it can't read: say whether it is a typo (and where) or a write
                if (message.StartsWith("Unsafe SQL query detected", StringComparison.OrdinalIgnoreCase))
                    message = await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Connectors.SqLGlot.SqlGlotClient>()
                        .WhyBlockedAsync(payload.Input ?? "", await DialectForTableAsync(id), ct);
                await Response.WriteAsJsonAsync(new { message }, ct);
            }
        }

        /// <summary>Composable engines that can run queries on this table (Iceberg REST catalog of its connection).</summary>
        [HttpGet("{id}/engines")]
        [TableAccess("repositoryQuery")]
        public async Task<IActionResult> AvailableEngines(string id, CancellationToken ct) =>
            Ok(await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>().AvailableForTableAsync(id, ct));

        /// <summary>
        /// The tables every catalog of an engine serves, by engine name (catalog.namespace.table) with their columns:
        /// Explorer's autocomplete for cross-platform joins. Only tables registered in ValuePulse, minus hidden ones; each
        /// is still checked when a query reads it.
        /// </summary>
        [HttpGet("{id}/engines/{key}/tables")]
        [TableAccess("repositoryQuery")]
        public async Task<IActionResult> EngineTables(string id, string key, CancellationToken ct)
        {
            var svc = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>();
            var hidden = await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>().HiddenTableKeysAsync(User, ct);
            try { return Ok(await svc.EngineTablesAsync(key, hidden, ct)); }
            catch (ValuePulse.Backend.API.Services.Engines.EngineException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        }

        public sealed class EstimateInput
        {
            public string Input { get; set; } = "";
        }

        /// <summary>Cost before you run: tables and rows the statement reads, BigQuery's dry-run bytes and price, warnings.</summary>
        [HttpPost("{id}/query/estimate")]
        [TableAccess("repositoryQuery")]
        public async Task<IActionResult> EstimateQuery(string id, [FromBody] EstimateInput payload, CancellationToken ct)
        {
            try
            {
                var svc = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Data.QueryEstimateService>();
                return Ok(await svc.EstimateAsync(id, payload.Input, ct));
            }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        }

        /// <summary>The SQL dialect of a table's connection (sqlglot's names), for messages about a statement.</summary>
        private async Task<string> DialectForTableAsync(string id)
        {
            try
            {
                var db = await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>().GetDatabaseByTableIdAsync("Table/" + id);
                if (!long.TryParse(db?.ConnectionId, out var cid)) return "postgres";
                var platform = (await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>().Connections.FindAsync(cid))?.PlatformName?.ToLowerInvariant();
                return platform switch
                {
                    "mssql" or "sqlserver" => "tsql",
                    "oracledb" or "oracle" => "oracle",
                    "postgresql" or "postgres" => "postgres",
                    "mysql" or "mariadb" => "mysql",
                    "clickhouse" => "clickhouse",
                    "bigquery" => "bigquery",
                    "snowflake" => "snowflake",
                    "databricks" => "databricks",
                    "redshift" => "redshift",
                    _ => "postgres",
                };
            }
            catch { return "postgres"; }
        }

        /// <summary>
        /// Generates a preview of AI-suggested classifications, summaries, and rules for a table.
        /// </summary>
        /// <param name="id">The full ID of the table, e.g., "Table/12345".</param>
        /// <returns>The full repository object populated with non-persistent AI suggestions.</returns>
        [HttpPost("{id}/generate")]
        [ProducesResponseType(typeof(RepositoryBase), 200)]
        [ProducesResponseType(typeof(string), 400)]
        [ProducesResponseType(404)]
        [TableAccess("repositoryDetailsGenerate")]
        public async Task<IActionResult> GenerateAiSuggestions(string id)
        {
            var result = await _repositoryService.GenerateAiSuggestionsAsync("Table/" + id);

            return result == null
                ? NotFound($"Could not find a table with ID '{id}' or its required profile data.")
                : Ok(result);
        }



        /// <summary>
        /// Updates the mutable metadata of a repository, such as notes and column classifications.
        /// </summary>
        /// <param name="id">The key of the table (e.g., "12345").</param>
        /// <param name="payload">The update payload.</param>
        //[HttpPut("{id}")]
        //[ProducesResponseType(typeof(RepositoryBase), 200)]
        //[ProducesResponseType(404)]
        //[ProducesResponseType(typeof(string), 500)]
        //public async Task<IActionResult> UpdateRepositoryDetails(string id, [FromBody] RepositoryUpdatePayload payload)
        //{
        //    try
        //    {
        //        // The 'payload' object will now correctly contain the rules and tags.
        //        // The service layer is responsible for the persistence logic in ArangoDB.
        //        var result = await _repositoryService.UpdateRepositoryDetailsAsync("Table/" + id, payload);
        //        return result == null ? NotFound($"Table with ID '{id}' not found.") : Ok(result);
        //    }
        //    catch (Exception ex)
        //    {
        //        return StatusCode(500, ex.Message);
        //    }
        //}


        [HttpGet("{id}/quality")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> GetRepositoryQuality(string id)
        {
            var result = await _repositoryQualityLoader.LoadRepositoryQualityAsync("Table/"+id);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [HttpGet("{id}/profiles")]
        [ProducesResponseType(typeof(IEnumerable<QualityProfileListItem>), 200)]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> GetQualityProfiles(string id)
        {
            var result = await _dataQualityService.GetQualityProfilesAsync(id);
            return Ok(result);
        }

        [HttpGet("{id}/profiles/{qualityId}")]
        [ProducesResponseType(typeof(QualityProfile), 200)]
        [ProducesResponseType(404)]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> GetQualityProfileDetails(string id, string qualityId)
        {
            var result = await _dataQualityService.GetQualityProfileDetailsAsync(id, qualityId);
            
            return result == null ? NotFound() : Ok(result);
        }

        /// <summary>
        /// Creates a task to generate a new data quality profile for a table.
        /// This is an asynchronous operation; the task is queued for a background job.
        /// </summary>
        /// <param name="id">The key of the table (e.g., "12345").</param>
        /// <returns>The repository details of the table for which the task was created.</returns>      
        [ProducesResponseType(typeof(RepositoryBase), 202)]  
        [ProducesResponseType(404)]
        [HttpPost("{id}/profiles/generate")]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> CreateProfilingTask(string id)
        {
            var result = await _dataQualityService.CreateProfilingTaskAsync("Table/" + id);
            return result == null
                ? NotFound($"Table with ID '{id}' not found or its connection could not be determined.")
                : Accepted(result);
        }

        /// <summary>
        /// Triggers an AI agent to suggest and create new data quality rules for a table.
        /// </summary>
        /// <param name="id">The full ID of the table, e.g., "Table/12345".</param>
        /// <returns>A list of the newly created data quality rules.</returns>
       
        [ProducesResponseType(typeof(IEnumerable<QualityRule>), 200)]
        [ProducesResponseType(typeof(string), 400)]
        [ProducesResponseType(404)]
        [HttpPost("{id}/rules/generate")]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> GenerateRuleSuggestions(string id)
        {
             
            try
            {
                var createdRules = await _dataQualityRuleGeneratorService.SuggestDataQualityRulesAsync("Table/"+id);
                if (createdRules == null)
                {
                    return NotFound($"Table with ID '{id}' not found or has no profile data for analysis.");
                }
                return Ok(createdRules);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"An error occurred during rule suggestion: {ex.Message}");
            }
        }

        // Add these actions inside your RepositoryController class

        /// <summary>
        /// Updates the mutable metadata of a repository, such as notes and column classifications.
        /// </summary>
        /// <param name="id">The key of the table (e.g., "12345").</param>
        /// <param name="payload">The update payload.</param>
        [HttpPut("{id}")]
        [ProducesResponseType(typeof(RepositoryBase), 200)]
        [ProducesResponseType(404)]
        [ProducesResponseType(typeof(string), 500)]
        [TableAccess("repositoryDetailsUpdate")]
        public async Task<IActionResult> UpdateRepositoryDetails(string id, [FromBody] RepositoryUpdatePayload payload)
        {
            try
            {
                var result = await _dataQualityService.UpdateRepositoryDetailsAsync("Table/" + id, payload);
                return result == null ? NotFound($"Table with ID '{id}' not found.") : Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        /// <summary>
        /// Gets a list of data quality rules that are available to be applied to a specific column (definition).
        /// </summary>
        /// <param name="id">The key of the table (e.g., "12345").</param>
        /// <param name="definitionId">The key of the column/definition (e.g., "54321").</param>
        [HttpGet("{id}/definition/{definitionId}/rules")]
        [ProducesResponseType(typeof(IEnumerable<QualityRule>), 200)]
        [ProducesResponseType(404)]
        [TableAccess("repositoryDetailsRead")]
        public async Task<IActionResult> GetAvailableQualityRules(string id, string definitionId)
        {
            var result = await _dataQualityService.GetAvailableQualityRulesAsync("Column/" + definitionId);
            return result == null ? NotFound($"Column with ID '{definitionId}' not found.") : Ok(result);
        }

        /// <summary>
        /// Applies a set of user-defined data quality rules to one or more columns within a table.
        /// This creates new DQRule vertices and links them to the columns.
        /// </summary>
        /// <param name="id">The key of the table (e.g., "12345").</param>
        /// <param name="payload">The list of columns and the rules with conditions to apply.</param>
        [HttpPost("{id}/profiles")]  
        [ProducesResponseType(typeof(List<string>), 201)]
        [ProducesResponseType(typeof(string), 500)]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> ApplyQualityProfileRules(string id, [FromBody] QualityProfileCreatePayload payload)
        {
             
            try
            {
                var createdRuleIds = await _dataQualityService.CreateQualityProfileAsync("Table/" + id, payload);
                // Returns 201 Created with a list of the new rule IDs in the body.
                return CreatedAtAction(nameof(GetRepositoryDetails), new { id = id }, createdRuleIds);
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        /// <summary>Checks suggested from each column's classification (no AI call): unique keys, allowed values, no negatives, fresh loads, formats.</summary>
        [HttpGet("{id}/checks/suggest")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> SuggestChecks(string id)
        {
            var graph = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var table = await graph.GetTableWithColumnsByIdAsync("Table/" + id);
            if (table?.Columns == null) return NotFound();
            var suggested = ValuePulse.Backend.Services.DataQuality.QualityCheckSuggester.Suggest(table.Columns);
            // ranges learned from the run history replace the bare "can't be negative" guess for the same column
            var watcher = ActivatorUtilities.CreateInstance<ValuePulse.Backend.Services.DataQuality.QualityWatcher>(HttpContext.RequestServices);
            var learned = (await watcher.WatchAsync("Table/" + id)).Learned;
            foreach (var l in learned)
            {
                var i = suggested.FindIndex(x => x.Column == l.Column && x.Type == "plausibility");
                if (i >= 0) suggested[i] = l; else suggested.Add(l);
            }
            return Ok(suggested);
        }

        /// <summary>The quality agent's read of the run history: what changed in the latest run, and ranges it learned.</summary>
        [HttpGet("{id}/checks/watch")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> WatchChecks(string id)
        {
            var watcher = ActivatorUtilities.CreateInstance<ValuePulse.Backend.Services.DataQuality.QualityWatcher>(HttpContext.RequestServices);
            return Ok(await watcher.WatchAsync("Table/" + id));
        }

        /// <summary>"Why did this fail?": the failing rows, what they share, the offending values, an explanation and a proposed fix, and the dashboards affected.</summary>
        [HttpPost("{id}/checks/investigate")]
        [TableAccess("repositoryQuery")]
        public async Task<IActionResult> InvestigateCheck(string id, [FromBody] InvestigateInput input)
        {
            if (string.IsNullOrWhiteSpace(input?.Column) || string.IsNullOrWhiteSpace(input.Type)) return BadRequest(new { error = "Which check?" });
            try
            {
                var job = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.QualityJobService>();
                // one after the other: both use the request's database context
                var investigation = await job.InvestigateAsync("Table/" + id, input.Column, input.Type, input.Conditions);
                var impact = await _dataQualityService.ImpactAsync(id, input.Column);
                return Ok(new { investigation, impact });
            }
            catch (Exception ex)
            {
                return UnprocessableEntity(new { message = "We couldn't look into this check: " + ex.Message, error = ex.Message });
            }
        }

        public class InvestigateInput
        {
            public string Column { get; set; } = "";
            public string Type { get; set; } = "";
            public Dictionary<string, System.Text.Json.JsonElement>? Conditions { get; set; }
        }

        /// <summary>Assign a check's issue, accept it as expected (reason + days), or reopen it.</summary>
        [HttpPost("{id}/checks/issue")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> ActOnIssue(string id, [FromBody] IssueInput input)
        {
            var (ok, error) = await _dataQualityService.ActOnIssueAsync("Table/" + id, input?.RuleId ?? "", input?.Action ?? "", input?.OwnerId, input?.Reason, input?.Days);
            return ok ? Ok(new { ok }) : BadRequest(new { message = error, error });
        }

        public class IssueInput
        {
            public string RuleId { get; set; } = "";
            /// <summary>assign | accept | reopen</summary>
            public string Action { get; set; } = "";
            public long? OwnerId { get; set; }
            public string? Reason { get; set; }
            public int? Days { get; set; }
        }

        /// <summary>The table's quality report definition and its report history.</summary>
        [HttpGet("{id}/reports")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> Reports(string id) => Ok(await _dataQualityService.ReportsAsync("Table/" + id));

        /// <summary>The table across its reports: rows, checks, freshness, drift, and each column's mix, spread and blanks over time.</summary>
        [HttpGet("{id}/reports/trend")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> ReportTrend(string id, [FromQuery] int days = 400) => Ok(await _dataQualityService.TrendAsync("Table/" + id, Math.Clamp(days, 7, 2600)));

        /// <summary>One quality report in full (with the previous report's columns for comparison).</summary>
        [HttpGet("{id}/reports/{reportId}")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> Report(string id, string reportId) =>
            await _dataQualityService.ReportAsync(reportId) is { } r ? Ok(r) : NotFound();

        /// <summary>People in the company (to assign an issue to).</summary>
        [HttpGet("{id}/checks/people")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> CheckPeople(string id) => Ok(await _dataQualityService.PeopleAsync());

        /// <summary>The current user's open quality issues (Inbox).</summary>
        [HttpGet("issues/mine")]
        public async Task<IActionResult> MyIssues() => Ok(await _dataQualityService.MyIssuesAsync());

        /// <summary>Adds the agent's proposed check to the table's checks ("make this a check").</summary>
        [HttpPost("{id}/checks/adopt")]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> AdoptCheck(string id, [FromBody] ValuePulse.Backend.Services.DataQuality.SuggestedCheck check) =>
            await _dataQualityService.AdoptCheckAsync("Table/" + id, check) ? Ok(new { adopted = true }) : BadRequest(new { message = "Set up checks for this table first.", error = "No profile" });

        /// <summary>The table's current checks (its newest active profile) exactly as saved, for editing.</summary>
        [HttpGet("{id}/checks")]
        [TableAccess("repositoryQualityRead")]
        public async Task<IActionResult> GetChecks(string id) =>
            Ok(await _dataQualityService.GetEditableChecksAsync("Table/" + id) ?? new { });

        /// <summary>Edits a profile in place (no new profile, no copied rules).</summary>
        [HttpPut("{id}/profiles/{profileId}")]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> UpdateProfile(string id, string profileId, [FromBody] QualityProfileCreatePayload payload) =>
            await _dataQualityService.UpdateQualityProfileAsync("Table/" + id, profileId, payload) ? Ok(new { profileId }) : NotFound();

        /// <summary>Changes only a report's schedules (Pause / Resume / Delete from the quality tab; empty: manual runs only).</summary>
        [HttpPut("{id}/profiles/{profileId}/schedules")]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> UpdateProfileSchedules(string id, string profileId, [FromBody] ValuePulse.Backend.API.Service.SchedulesPayload payload)
        {
            var schedules = ValuePulse.Backend.API.Service.ScheduleRules.ReadList(null, payload?.Schedules ?? new List<Schedule>());
            if (ValuePulse.Backend.API.Service.ScheduleRules.Problem(schedules) is { } problem) return BadRequest(new { message = problem });
            return await _dataQualityService.UpdateQualityProfileSchedulesAsync("Table/" + id, profileId, schedules) ? Ok(new { profileId, schedules }) : NotFound();
        }

        /// <summary>Tries checks on the current data and returns pass/fail per check, saving nothing.</summary>
        [HttpPost("{id}/checks/test")]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> TestChecks(string id, [FromBody] TestChecksInput input)
        {
            if (input?.Checks == null || input.Checks.Count == 0) return BadRequest(new { error = "No checks to test." });
            if (input.Checks.Count > 200) return BadRequest(new { error = "Too many checks to test at once." });
            var rules = input.Checks.Select((c, i) => new ValuePulse.Backend.Models.Graph.DataQuality.DQRuleVertex
            {
                Key = $"t{i}",
                Id = $"DQRule/t{i}",
                RuleDefinitionId = c.Type,
                TargetType = "Column",
                TargetName = c.Column,
                ConfiguredConditionsJson = System.Text.Json.JsonSerializer.Serialize(c.Conditions ?? new()),
                IsEnabled = true,
                Severity = c.Severity,
            }).ToList();
            try
            {
                var job = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.QualityJobService>();
                var outcomes = await job.TestChecksAsync("Table/" + id, rules);
                return Ok(outcomes.Select(o => new { status = o.Status, failingRows = o.FailingRows, detail = o.Detail }));
            }
            catch (Exception ex)
            {
                return UnprocessableEntity(new { message = "We couldn't read this table's data to test the checks: " + ex.Message, error = ex.Message });
            }
        }

        /// <summary>Runs the table's quality checks now (every active profile of the table).</summary>
        [HttpPost("{id}/checks/run")]
        [TableAccess("repositoryQualityProfileCreate")]
        public async Task<IActionResult> RunChecksNow(string id)
        {
            var job = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.QualityJobService>();
            var n = await job.RunNowAsync("Table/" + id);
            return n == 0 ? BadRequest(new { message = "This table has no quality checks to run yet.", error = "No checks" }) : Ok(new { queued = n });
        }

        public class TestChecksInput
        {
            public List<TestCheck> Checks { get; set; } = new();
        }

        public class TestCheck
        {
            public string Column { get; set; } = "";
            public string Type { get; set; } = "";
            public Dictionary<string, object?>? Conditions { get; set; }
            public string? Severity { get; set; }
        }

        /// <summary>Confirms the current classifications of these columns as a person's (they then stay on re-sync).</summary>
        [HttpPost("{id}/classifications/confirm")]
        [TableAccess("repositoryDetailsUpdate")]
        public async Task<IActionResult> ConfirmClassifications(string id, [FromBody] ConfirmClassificationsInput input)
        {
            var count = await _dataQualityService.ConfirmClassificationsAsync("Table/" + id, input?.ColumnIds ?? new());
            var result = await _repositoryService.GetRepositoryDetailsAsync("Table/" + id);
            return Ok(new { confirmed = count, repository = result });
        }

        public class ConfirmClassificationsInput
        {
            public List<string> ColumnIds { get; set; } = new();
        }

        [HttpGet("{id}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListRepositoryGrants(string id) =>
            await ResourceGrantHttpResponses.List(_grantService, ResourceGrantKinds.Repository, id, User);

        [HttpPost("{id}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateRepositoryGrant(string id, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Create(_grantService, ResourceGrantKinds.Repository, id, payload, User, nameof(ListRepositoryGrants), new { id });

        [HttpPut("{id}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateRepositoryGrant(string id, Guid grantId, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Update(_grantService, ResourceGrantKinds.Repository, id, grantId, payload, User);

        [HttpDelete("{id}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteRepositoryGrant(string id, Guid grantId) =>
            await ResourceGrantHttpResponses.Delete(_grantService, ResourceGrantKinds.Repository, id, grantId, User);

        private PlatformProfile GetPlatformProfile(string platformKey)
        {
            var normalizedKey = platformKey?.ToLowerInvariant() switch
            {
                "postgres" => "postgresql",
                var k => k
            };

            var platformMap = PlatformProvider.GetPlatforms();
            var platformInfo = platformMap.FirstOrDefault(p => p.Key == normalizedKey);

            return new PlatformProfile
            {
                Key = platformKey ?? normalizedKey ?? "unknown",
                Label = platformInfo?.Label ?? platformKey ?? "Unknown",
                Type = platformInfo?.Type ?? "unknown",
                Image = platformInfo?.Image
            };
        }

        private static void CollectRepositoryGrantIds(RepositoryBase? node, List<string> acc)
        {
            if (node == null || string.IsNullOrEmpty(node.Id)) return;
            acc.Add(node.Id);
            if (node.Items is { Count: > 0 })
            {
                foreach (var c in node.Items)
                    CollectRepositoryGrantIds(c, acc);
            }
        }

        private async Task ApplyRepositoryNodeAsync(RepositoryBase? node, IReadOnlyDictionary<string, IReadOnlyList<ResourceGrantDto>> grantMap, IReadOnlyDictionary<string, IReadOnlyList<GovernancePermissionItemDto>> permissionsMap, ClaimsPrincipal user, CancellationToken ct)
        {
            if (node == null) return;
            if (!string.IsNullOrEmpty(node.Id))
            {
                if (grantMap.TryGetValue(node.Id, out var g))
                    node.Grants = g.ToList();
                else
                    node.Grants = new List<ResourceGrantDto>();
                if (permissionsMap.TryGetValue(node.Id, out var p))
                    node.Permissions = p.ToList();
                else
                    node.Permissions = new List<GovernancePermissionItemDto>();
            }

            if (node.Items is { Count: > 0 })
            {
                foreach (var c in node.Items)
                    await ApplyRepositoryNodeAsync(c, grantMap, permissionsMap, user, ct);
            }
        }
    }
}
