using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Dynamic.Core;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Services.DataQuality;
using PlatformProfile = ValuePulse.Backend.Models.API.Resources.PlatformProfile;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.API.Services.Auth;
using Microsoft.AspNetCore.Authorization;

namespace ValuePulse.Backend.API.Controllers
{
    [Route("products")]
    [ApiController]
    public class ProductsController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoService;
        private readonly RepositoryService _repositoryService;
        private readonly OpenAIService _openAIService;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly IProductJobScheduler _jobScheduler;
        private readonly RepositoryQualityLoader _repositoryQualityLoader;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IResourceAccessEvaluator _resourceAccess;
        private readonly IEffectivePermissionsService _effectivePermissions;

        public ProductsController(ArangoGraphService arangoService, AppDbContext context, RepositoryService repositoryService,
            OpenAIService openAIService, IServiceScopeFactory serviceScopeFactory,
            IProductJobScheduler jobScheduler,
            RepositoryQualityLoader repositoryQualityLoader,
            ICurrentUserContext currentUser,
            IResourceGrantService grantService,
            IResourceGrantEmbedService grantEmbed,
            IResourceAccessEvaluator resourceAccess,
            IEffectivePermissionsService effectivePermissions
            )
        {
            _arangoService = arangoService;
            _context = context;
            _repositoryService = repositoryService;
            _openAIService = openAIService;
            _serviceScopeFactory = serviceScopeFactory;
            _jobScheduler = jobScheduler;
            _repositoryQualityLoader = repositoryQualityLoader;
            _currentUser = currentUser;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _resourceAccess = resourceAccess;
            _effectivePermissions = effectivePermissions;
        }

        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<ProductBaseLight>>> List([FromQuery] Query? query, [FromQuery(Name = "")] ProductFilter? filter)
        {
            IQueryable<ProductDB> dbQuery = _context.Products
                .Include(p => p.Owner)
                .Include(p => p.Connection)
                .Include(p => p.Company)
                .Where(p => p.CompanyId == _currentUser.CompanyId)
                .AsQueryable();

            // restricted products only for those they're shared with (and their owner and access managers)
            var restrictedIds = await _context.Products.AsNoTracking()
                .Where(p => p.CompanyId == _currentUser.CompanyId && (p.Audience == "restricted" || p.Sensitivity == "restricted")).Select(p => p.Id).ToListAsync();
            if (restrictedIds.Count > 0)
            {
                var seen = await _resourceAccess.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product,
                    restrictedIds.Select(x => x.ToString()).ToList(), new[] { "productsList" }, User);
                var hidden = restrictedIds.Where(x => !(seen.TryGetValue(x.ToString(), out var k) && k.TryGetValue("productsList", out var ok) && ok)).ToList();
                if (hidden.Count > 0) dbQuery = dbQuery.Where(p => !hidden.Contains(p.Id));
            }

            // --- MULTI-VALUE FILTERING ---
            if (!string.IsNullOrEmpty(query?.Search))
            {
                dbQuery = dbQuery.Where(p => p.Name.ToLower().Contains(query.Search.ToLower()));
            }

            if (filter?.Status?.Any() == true)
            {
                // Supports multiple: e.g. ?status=draft&status=archived
                var statusList = filter.Status.Select(s => s.ToLower()).ToList();
                dbQuery = dbQuery.Where(p => statusList.Contains(p.Status.ToLower()));
            }

            if (filter?.Kit?.Any() == true)
            {
                var kitList = filter.Kit.Select(k => k.ToLower()).ToList();
                dbQuery = dbQuery.Where(p => kitList.Contains(p.Kit.ToLower()));
            }

            if (filter?.Department?.Any() == true)
            {
                dbQuery = dbQuery.Where(p => filter.Department.Contains(p.Department));
            }

            if (filter?.Lifecycle?.Any() == true)
            {
                // the cards' condition: archived (status), certified (certification), otherwise draft
                var lc = filter.Lifecycle.Select(x => x.Trim().ToLower()).ToList();
                bool cert = lc.Contains("certified"), arch = lc.Contains("archived"), draft = lc.Contains("draft");
                dbQuery = dbQuery.Where(p =>
                    (arch && p.Status == "archived")
                    || (cert && p.Status != "archived" && p.CertificationJson != null && (EF.Functions.JsonContains(p.CertificationJson, CertifiedJson) || EF.Functions.JsonContains(p.CertificationJson, CertifiedJsonLower)))
                    || (draft && p.Status != "archived" && (p.CertificationJson == null || !(EF.Functions.JsonContains(p.CertificationJson, CertifiedJson) || EF.Functions.JsonContains(p.CertificationJson, CertifiedJsonLower)))));
            }

            if (filter?.Sensitivity?.Any() == true)
            {
                // internal is stored as null (the default)
                var sens = filter.Sensitivity.Select(x => x.Trim().ToLower()).ToList();
                var withInternal = sens.Contains("internal");
                dbQuery = dbQuery.Where(p => (withInternal && (p.Sensitivity == null || p.Sensitivity == "internal")) || (p.Sensitivity != null && sens.Contains(p.Sensitivity)));
            }

            if (filter?.Certified.HasValue == true)
            {
                // Certification is a computed property over CertificationJson; filter on the stored JSON
                dbQuery = filter.Certified.Value
                    ? dbQuery.Where(p => p.CertificationJson != null && (EF.Functions.JsonContains(p.CertificationJson, CertifiedJson) || EF.Functions.JsonContains(p.CertificationJson, CertifiedJsonLower)))
                    : dbQuery.Where(p => p.CertificationJson == null || !(EF.Functions.JsonContains(p.CertificationJson, CertifiedJson) || EF.Functions.JsonContains(p.CertificationJson, CertifiedJsonLower)));
            }

            // Existing Relationship Filters
            if (filter?.Owner?.Any() == true)
            {
                var ownerIds = filter.Owner.Select(long.Parse).ToList();
                dbQuery = dbQuery.Where(p => ownerIds.Contains(p.OwnerId));
            }
            if (filter?.Connection?.Any() == true)
            {
                var connectionIds = filter.Connection.Select(long.Parse).ToList();
                dbQuery = dbQuery.Where(p => p.ConnectionId.HasValue && connectionIds.Contains(p.ConnectionId.Value));
            }
            if (filter?.Repository?.Any() == true)
            {
                dbQuery = dbQuery.Where(p => p.Kit == "asset" && p.RepositoryId != null && filter.Repository.Contains(p.RepositoryId));
            }
            if (filter?.Asset?.Any() == true)
            {
                var assetIds = filter.Asset.Select(long.Parse).ToList();
                dbQuery = dbQuery.Where(p => p.Kit == "360" && p.Assets.Any(assetId => assetIds.Contains(assetId)));
            }
            if (filter?.Approver?.Any() == true)
            {
                var predicate = PredicateBuilder.New<ProductDB>(false);
                foreach (var id in filter.Approver)
                {
                    string searchTerm = $"\"Signatory\":\"{id}\"";
                    predicate = predicate.Or(p => p.ApprovalsJson.Contains(searchTerm));
                }
                dbQuery = dbQuery.Where(predicate);
            }

            var totalCount = await dbQuery.CountAsync();

            // --- TRUST RANKING (pickers): certified and much-used first, deprecated last; only without an explicit sort ---
            var trustService = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Catalog.CatalogTrustService>();
            var rankByTrust = string.IsNullOrEmpty(query?.Sort) && string.Equals(Request.Query["rank"], "trust", StringComparison.OrdinalIgnoreCase);
            Dictionary<long, ValuePulse.Backend.API.Services.Catalog.TrustSignals>? rankedSignals = null;
            List<long>? rankedPage = null;
            if (rankByTrust)
            {
                // bounded: only the first RankCandidates of the usual order (newest first) are scored and reordered
                var cap = ValuePulse.Backend.API.Services.Catalog.CatalogTrustService.RankCandidates;
                var usual = dbQuery.OrderByDescending(p => p.CreatedDate).ThenByDescending(p => p.Id);
                var (rSkip, rLimit) = (query?.Skip ?? 0, query?.Limit ?? 10);
                var head = rSkip < cap ? await usual.Select(p => p.Id).Take(cap).ToListAsync() : new List<long>();
                rankedSignals = head.Count > 0 ? await trustService.SignalsAsync(_currentUser.CompanyId, User, head, HttpContext.RequestAborted) : new();
                var (pageHead, tailSkip, tailTake) = head.Count > 0
                    ? ValuePulse.Backend.API.Services.Catalog.CatalogTrustService.RankedPage(head, rankedSignals, rSkip, rLimit, cap)
                    : (new List<long>(), rSkip, rLimit);
                var tail = tailTake > 0 ? await usual.Select(p => p.Id).Skip(tailSkip).Take(tailTake).ToListAsync() : new List<long>();
                rankedPage = pageHead.Concat(tail).ToList();
                dbQuery = dbQuery.Where(p => rankedPage.Contains(p.Id));
                // only the page's signals are kept: the tail's are read below with the page
                rankedSignals = rankedSignals.Where(kv => rankedPage.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            }

            // --- SORTING ---
            if (rankByTrust) { /* the order is rankedPage's, applied after reading */ }
            else if (!string.IsNullOrEmpty(query?.Sort))
            {
                var sortField = query.Sort;
                // Map 'department' sort to the actual field if necessary
                if (sortField.Equals("department", StringComparison.OrdinalIgnoreCase)) sortField = "Department";

                var sortOrder = query.Order?.ToLower() == "descending" ? "desc" : "asc";
                dbQuery = dbQuery.OrderBy($"{sortField} {sortOrder}");
            }
            else
            {
                // Default Sort
                dbQuery = dbQuery.OrderByDescending(p => p.CreatedDate);
            }

            var skip = query?.Skip ?? 0;
            var limit = query?.Limit ?? 10;
            var productDbList = rankByTrust ? await dbQuery.ToListAsync() : await dbQuery.Skip(skip).Take(limit).ToListAsync();
            if (rankedPage != null) productDbList = productDbList.OrderBy(p => rankedPage.IndexOf(p.Id)).ToList();

            var productLightList = new List<ProductBaseLight>();
            foreach (var p in productDbList)
            {
                productLightList.Add(await MapProductDbToLight(p));
            }
            // use over the last 30 days, as counts only (the card and the picker show them)
            var unread = productDbList.Select(p => p.Id).Where(id => rankedSignals?.ContainsKey(id) != true).ToList();
            rankedSignals ??= new();
            if (unread.Count > 0)
                foreach (var (id, sig0) in await trustService.SignalsAsync(_currentUser.CompanyId, User, unread, HttpContext.RequestAborted)) rankedSignals[id] = sig0;
            for (var i = 0; i < productLightList.Count; i++)
                if (rankedSignals.TryGetValue(productDbList[i].Id, out var sig)) productLightList[i].Usage = new ProductUsage { Queries = sig.Usage.Queries, Boards = sig.Usage.Boards, People = sig.Usage.People };

            var productPerms = await _effectivePermissions.GetEffectiveForManyAsync(
                ResourceGrantKinds.Product, productDbList.Select(p => p.Id.ToString()).ToList(), User);
            for (var i = 0; i < productLightList.Count; i++)
            {
                var idStr = productDbList[i].Id.ToString();
                if (productPerms.TryGetValue(idStr, out var perms))
                    productLightList[i].Permissions = perms.ToList();
            }

            return Ok(new CollectionApiResponse<object>
            {
                Meta = new MetaCollection { Total = totalCount, Limit = limit, Skip = skip },
                Data = productLightList.ToList<object>()
            });
        }

        /// <summary>
        /// Products the caller can find (as on the Products list) — for the "Request data access" form, so someone
        /// without read access can still pick (or be pre-picked) the product they are asking for.
        /// Only name, id, kit, owner and sensitivity: nothing from the data, and no details-read check.
        /// </summary>
        [HttpGet("discoverable")]
        public async Task<IActionResult> Discoverable([FromQuery] string? q, [FromQuery] long? id, [FromQuery] int limit = 8)
        {
            var dbQuery = _context.Products.AsNoTracking()
                .Where(p => p.CompanyId == _currentUser.CompanyId && p.Status != "deleted");
            if (id is > 0) dbQuery = dbQuery.Where(p => p.Id == id);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim().ToLower();
                dbQuery = dbQuery.Where(p => p.Name.ToLower().Contains(term));
            }

            var rows = await dbQuery
                .OrderBy(p => p.Name)
                .Select(p => new { p.Id, p.Name, p.Kit, p.Sensitivity, p.Audience, OwnerId = p.OwnerId, OwnerName = p.Owner != null ? p.Owner.Name : null })
                .Take(Math.Clamp(limit, 1, 50) * 4) // headroom for hidden restricted ones
                .ToListAsync();

            // same visibility rule as the Products list: restricted ones only for those they're shared with
            var restricted = rows.Where(p => p.Audience == "restricted" || p.Sensitivity == "restricted").Select(p => p.Id.ToString()).ToList();
            var hidden = new HashSet<long>();
            if (restricted.Count > 0)
            {
                var seen = await _resourceAccess.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, restricted, new[] { "productsList" }, User);
                foreach (var rid in restricted)
                    if (!(seen.TryGetValue(rid, out var k) && k.TryGetValue("productsList", out var ok) && ok)) hidden.Add(long.Parse(rid));
            }

            var data = rows.Where(p => !hidden.Contains(p.Id)).Take(Math.Clamp(limit, 1, 50)).Select(p => new
            {
                id = p.Id.ToString(),
                name = p.Name,
                kit = p.Kit,
                sensitivity = string.IsNullOrEmpty(p.Sensitivity) ? "internal" : p.Sensitivity,
                owner = p.OwnerName == null ? null : new { id = p.OwnerId.ToString(), name = p.OwnerName }
            }).ToList();
            return Ok(new { data });
        }

        /// <summary>
        /// The body of a 403 on a product page the person can't open: a clear "You don't have access" the page shows, with
        /// the product's name and Request data access only when they may find it in the catalog (productsList); otherwise
        /// nothing that names it.
        /// </summary>
        private async Task<object> NoAccessBodyAsync(ProductDB productDb)
        {
            var findable = await _resourceAccess.HasProductPermissionAsync(productDb.Id, "productsList", User);
            return new
            {
                error = "no_access",
                message = findable ? $"You don't have access to {productDb.Name}." : "You don't have access to this data product.",
                productId = findable ? productDb.Id.ToString() : null,
                name = findable ? productDb.Name : null,
                canRequest = findable,
                requestUrl = findable ? $"/access/requests?new={productDb.Id}" : null,
            };
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<DocumentApiResponse<ProductBaseFull>>> Get(long id)
        {
            var productDb = await _context.Products
                .Include(p => p.Owner)
                .Include(p => p.Connection)
                .Include(p => p.Company)
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);

            if (productDb == null) return NotFound();

            if (!await _resourceAccess.HasProductPermissionAsync(id, "productDetailsRead", User))
                return StatusCode(StatusCodes.Status403Forbidden, await NoAccessBodyAsync(productDb));

            var productFull = await MapProductDbToFull(productDb);
            var trustSignals = await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Catalog.CatalogTrustService>()
                .SignalsAsync(_currentUser.CompanyId, User, new[] { id }, HttpContext.RequestAborted);
            if (trustSignals.TryGetValue(id, out var sig)) productFull.Usage = new ProductUsage { Queries = sig.Usage.Queries, Boards = sig.Usage.Boards, People = sig.Usage.People };
            productFull.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.Product, id.ToString(), User)).ToList();
            productFull.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.Product, id.ToString(), User)).ToList();

            return Ok(new DocumentApiResponse<object> { Meta = new MetaDocument(), Data = productFull });
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<ProductBaseFull>>> Create([FromQuery] string kit, [FromBody] JsonElement payload)
        {
            if (string.IsNullOrEmpty(kit))
            {
                return BadRequest("The 'kit' query parameter ('asset' or '360') is required.");
            }

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            try
            {
                if (kit.Equals("asset", StringComparison.OrdinalIgnoreCase))
                {
                    var assetPayload = payload.Deserialize<ProductAssetCreatePayload>(options);
                    if (assetPayload?.Repository == null || !assetPayload.Repository.Any())
                    {
                        return BadRequest("At least one repository is required for an asset product.");
                    }

                    var createdProducts = new List<ProductDB>();

                    List<UserLight> custodians = new List<UserLight>();
                    if (assetPayload.Custodians?.Any() == true)
                    {
                        var custodianIds = assetPayload.Custodians.Select(long.Parse).ToList();
                        custodians = await _context.Users.Where(u => custodianIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId)
                            .Select(u => new UserLight { Id = u.Id.ToString(), Name = u.Name, Email = u.Email, Status = u.Status })
                            .ToListAsync();
                    }

                    foreach (var repoId in assetPayload.Repository)
                    {
                        var repoDetails = await _repositoryService.GetRepositoryDetailsAsync("Table/" + repoId);
                        var aiResult = await _openAIService.GenerateProductDescriptionAsync(repoDetails);

                        long? resolvedConnectionId = assetPayload.Connection;
                        var dbVertex = await _arangoService.GetDatabaseByTableIdAsync("Table/" + repoId);
                        if (dbVertex != null && long.TryParse(dbVertex.ConnectionId, out var connId))
                        {
                            resolvedConnectionId = connId;
                        }

                        var productDb = new ProductDB
                        {
                            Kit = "asset",
                            ConnectionId = resolvedConnectionId,
                            RepositoryId = repoId,
                            // What the person typed wins; AI/table names only fill blanks. A typed name applies
                            // when one table is published (several tables each get their own table's name).
                            Name = assetPayload.Repository.Count == 1 ? TypedOr(assetPayload.Name, BuildAutoAssetProductName(repoDetails)) : BuildAutoAssetProductName(repoDetails),
                            Note = TypedOr(assetPayload.Note, aiResult.Description),
                            ChatContext = aiResult.ChatContext,
                            Status = assetPayload.Status,
                            Department = assetPayload.Department,
                            // several tables published at once: each keeps its own level unless the person chose one
                            Sensitivity = SensitivityOf(payload, repoId),
                            // who can open it, by sensitivity, PII and the company default (shown on the Publish form)
                            GeneralAccess = (await GeneralAccessSvc.DefaultForAsync(SensitivityOf(payload, repoId), new[] { repoId }, null)).Value,
                            Approvals = assetPayload.Approvals,
                            Custodians = custodians,
                            OwnerId = _currentUser.UserId,
                            CompanyId = _currentUser.CompanyId
                        };

                        _context.Products.Add(productDb);
                        createdProducts.Add(productDb);
                    }

                    await _context.SaveChangesAsync();

                    // One job for the whole batch (one step per product) instead of one Jobs row per product.
                    await _jobScheduler.EnqueueGlossaryGenerationBatch(createdProducts.Select(p => p.Id).ToList());

                    var createdIds = createdProducts.Select(p => p.Id).ToList();
                    var createdProductDbs = await _context.Products
                        .Include(p => p.Owner)
                        .Include(p => p.Connection)
                        .Include(p => p.Company)
                        .Where(p => createdIds.Contains(p.Id))
                        .ToListAsync();

                    var responseList = new List<object>();
                    foreach (var p in createdProductDbs)
                    {
                        responseList.Add(await MapProductDbToFull(p));
                    }

                    return CreatedAtAction(nameof(Get), new { id = createdProducts.First().Id },
                        new CollectionApiResponse<object>
                        {
                            Meta = new MetaCollection { Total = responseList.Count, Limit = responseList.Count, Skip = 0 },
                            Data = responseList
                        });
                }
                else if (kit.Equals("360", StringComparison.OrdinalIgnoreCase))
                {
                    var threeSixtyPayload = payload.Deserialize<ProductThreeSixtyCreatePayload>(options);
                    if (threeSixtyPayload?.Assets == null || !threeSixtyPayload.Assets.Any())
                    {
                        return BadRequest("At least one asset is required for a 360 product.");
                    }

                    List<UserLight> custodians = new List<UserLight>();
                    if (threeSixtyPayload.Custodians?.Any() == true)
                    {
                        var custodianIds = threeSixtyPayload.Custodians.Select(long.Parse).ToList();
                        custodians = await _context.Users.Where(u => custodianIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId)
                            .Select(u => new UserLight { Id = u.Id.ToString(), Name = u.Name, Email = u.Email, Status = u.Status })
                            .ToListAsync();
                    }
                    var repoDetailsList = new List<RepositoryBase>();
                    foreach (var assetIdStr in threeSixtyPayload.Assets)
                    {
                        if (long.TryParse(assetIdStr, out long assetId))
                        {
                            var assetProduct = await _context.Products.FirstOrDefaultAsync(p => p.Id == assetId && p.CompanyId == _currentUser.CompanyId);
                            if (assetProduct != null && !string.IsNullOrEmpty(assetProduct.RepositoryId))
                            {
                                var repo = await _repositoryService.GetRepositoryDetailsAsync("Table/" + assetProduct.RepositoryId);
                                if (repo != null)
                                {
                                    repoDetailsList.Add(repo);
                                }
                            }
                        }
                    }

                    var aiResult = repoDetailsList.Any()
                        ? await _openAIService.GenerateProduct360DescriptionAsync(repoDetailsList)
                        : new ProductAiGenerationResult
                        {
                            Description = threeSixtyPayload.Note ?? string.Empty,
                            ChatContext = threeSixtyPayload.ChatContext ?? string.Empty
                        };

                    var productDb = new ProductDB
                    {
                        Kit = "360",
                        Assets = threeSixtyPayload.Assets.Select(asset => Convert.ToInt64(asset)).ToList(),
                        Name = threeSixtyPayload.Name,
                        Note = TypedOr(threeSixtyPayload.Note, aiResult.Description), // typed description wins; AI fills a blank one
                        ChatContext = aiResult.ChatContext,
                        Status = threeSixtyPayload.Status,
                        Department = threeSixtyPayload.Department,
                        Sensitivity = SensitivityOf(payload),
                        // who can open it, by sensitivity, its assets' PII and the company default (shown on the Publish form)
                        GeneralAccess = (await GeneralAccessSvc.DefaultForAsync(SensitivityOf(payload), null,
                            threeSixtyPayload.Assets.Select(a => long.TryParse(a, out var x) ? x : 0).Where(x => x > 0))).Value,
                        Approvals = threeSixtyPayload.Approvals,
                        Custodians = custodians,
                        OwnerId = _currentUser.UserId,
                        CompanyId = _currentUser.CompanyId
                    };
                    _context.Products.Add(productDb);
                    await _context.SaveChangesAsync();

                    if (productDb.Kit == "360" && productDb.Assets != null && productDb.Assets.Count > 1)
                    {
                        await _jobScheduler.EnqueueProduct360Discovery(productDb.Id);
                        await _jobScheduler.EnqueueGlossaryGeneration(productDb.Id);
                    }

                    var createdProductDb = await _context.Products
                        .Include(p => p.Owner)
                        .Include(p => p.Connection)
                        .Include(p => p.Company)
                        .FirstAsync(p => p.Id == productDb.Id);

                    var responseData = await MapProductDbToFull(createdProductDb);
                    return CreatedAtAction(nameof(Get), new { id = productDb.Id }, new DocumentApiResponse<object> { Data = responseData });
                }
                else
                {
                    return BadRequest("Invalid 'kit' value. Must be 'asset' or '360'.");
                }
            }
            catch (JsonException ex)
            {
                return BadRequest($"Invalid payload format: {ex.Message}");
            }
        }

        [HttpPut("{id}")]
        public async Task<ActionResult<DocumentApiResponse<ProductBaseFull>>> Update(long id, [FromQuery] string kit, [FromBody] JsonElement payload)
        {
            var productDb = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);
            if (productDb == null) return NotFound();

            if (!await _resourceAccess.HasProductPermissionAsync(id, "productUpdate", User))
                return Forbid();

            if (string.IsNullOrEmpty(kit))
            {
                return BadRequest("The 'kit' query parameter ('asset' or '360') is required.");
            }

            // sensitivity from the edit form (owner or access managers only; others keep the current label)
            if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("sensitivity", out var sensEl) && sensEl.ValueKind == JsonValueKind.String
                && CanChangeAudience(productDb))
                productDb.Sensitivity = SensitivityOf(payload);

            // --- Change Detection Logic (Optimization) ---
            // We capture the old state to decide if we need to run the heavy discovery job later.
            var oldKit = productDb.Kit;
            var oldAssetIds = productDb.Assets != null ? new List<long>(productDb.Assets) : new List<long>();
            var oldRepositoryId = productDb.RepositoryId;

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            var newlyCreatedProducts = new List<ProductDB>();

            try
            {
                List<UserLight> custodians = new List<UserLight>();
                if (kit.Equals("asset", StringComparison.OrdinalIgnoreCase))
                {
                    var assetPayload = payload.Deserialize<ProductAssetUpdatePayload>(options);
                    if (assetPayload == null)
                    {
                        return BadRequest("Invalid asset update payload.");
                    }
                    if (assetPayload.Custodians?.Any() == true)
                    {
                        var custodianIds = assetPayload.Custodians.Select(long.Parse).ToList();
                        custodians = await _context.Users.Where(u => custodianIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId)
                            .Select(u => new UserLight { Id = u.Id.ToString(), Name = u.Name, Email = u.Email, Status = u.Status })
                            .ToListAsync();
                    }

                    var primaryRepoId = assetPayload.Repository?.FirstOrDefault() ?? productDb.RepositoryId;
                    ProductAiGenerationResult primaryAiResult = new ProductAiGenerationResult
                    {
                        Description = productDb.Note ?? string.Empty,
                        ChatContext = productDb.ChatContext ?? string.Empty
                    };

                    long? resolvedConnectionId = assetPayload.Connection;
                    if (!string.IsNullOrEmpty(primaryRepoId))
                    {
                        var primaryRepoDetails = await _repositoryService.GetRepositoryDetailsAsync("Table/" + primaryRepoId);
                        primaryAiResult = await _openAIService.GenerateProductDescriptionAsync(primaryRepoDetails);

                        var dbVertex = await _arangoService.GetDatabaseByTableIdAsync("Table/" + primaryRepoId);
                        if (dbVertex != null && long.TryParse(dbVertex.ConnectionId, out var connId))
                        {
                            resolvedConnectionId = connId;
                        }
                    }

                    productDb.Kit = "asset";
                    productDb.ConnectionId = resolvedConnectionId;
                    productDb.RepositoryId = primaryRepoId;
                    productDb.Name = TypedOr(assetPayload.Name, productDb.Name);
                    productDb.Note = TypedOr(assetPayload.Note, primaryAiResult.Description); // typed description wins; AI fills a blank one
                    productDb.ChatContext = primaryAiResult.ChatContext;
                    productDb.Status = assetPayload.Status;
                    productDb.Department = assetPayload.Department;
                    productDb.Approvals = assetPayload.Approvals;
                    productDb.Custodians = custodians;

                    if (assetPayload.Repository?.Count > 1)
                    {
                        foreach (var repoId in assetPayload.Repository.Skip(1))
                        {
                            var repoDetails = await _repositoryService.GetRepositoryDetailsAsync("Table/" + repoId);
                            var aiResult = await _openAIService.GenerateProductDescriptionAsync(repoDetails);

                            long? newConnId = assetPayload.Connection;
                            var newDbVertex = await _arangoService.GetDatabaseByTableIdAsync("Table/" + repoId);
                            if (newDbVertex != null && long.TryParse(newDbVertex.ConnectionId, out var cid))
                            {
                                newConnId = cid;
                            }

                            var newProduct = new ProductDB
                            {
                                Kit = "asset",
                                ConnectionId = newConnId,
                                RepositoryId = repoId,
                                Name = BuildAutoAssetProductName(repoDetails),
                                Note = TypedOr(assetPayload.Note, aiResult.Description),
                                ChatContext = aiResult.ChatContext,
                                Status = assetPayload.Status,
                                Department = assetPayload.Department,
                                Sensitivity = productDb.Sensitivity,
                                Approvals = assetPayload.Approvals,
                                Custodians = custodians,
                                OwnerId = productDb.OwnerId,
                                CompanyId = productDb.CompanyId
                            };

                            _context.Products.Add(newProduct);
                            newlyCreatedProducts.Add(newProduct);
                        }
                    }
                }
                else if (kit.Equals("360", StringComparison.OrdinalIgnoreCase))
                {
                    var threeSixtyPayload = payload.Deserialize<ProductThreeSixtyUpdatePayload>(options);
                    if (threeSixtyPayload == null)
                    {
                        return BadRequest("Invalid 360 update payload.");
                    }
                    if (threeSixtyPayload.Custodians?.Any() == true)
                    {
                        var custodianIds = threeSixtyPayload.Custodians.Select(long.Parse).ToList();
                        custodians = await _context.Users.Where(u => custodianIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId)
                            .Select(u => new UserLight { Id = u.Id.ToString(), Name = u.Name, Email = u.Email, Status = u.Status })
                            .ToListAsync();
                    }

                    var repoDetailsList = new List<RepositoryBase>();
                    foreach (var assetIdStr in threeSixtyPayload.Assets)
                    {
                        if (long.TryParse(assetIdStr, out long assetId))
                        {
                            var assetProduct = await _context.Products.FirstOrDefaultAsync(p => p.Id == assetId && p.CompanyId == _currentUser.CompanyId);
                            if (assetProduct != null && !string.IsNullOrEmpty(assetProduct.RepositoryId))
                            {
                                var repo = await _repositoryService.GetRepositoryDetailsAsync("Table/" + assetProduct.RepositoryId);
                                if (repo != null)
                                {
                                    repoDetailsList.Add(repo);
                                }
                            }
                        }
                    }

                    var aiResult = repoDetailsList.Any()
                        ? await _openAIService.GenerateProduct360DescriptionAsync(repoDetailsList)
                        : new ProductAiGenerationResult
                        {
                            Description = threeSixtyPayload.Note ?? string.Empty,
                            ChatContext = threeSixtyPayload.ChatContext ?? string.Empty
                        };

                    productDb.Kit = "360";
                    productDb.Assets = threeSixtyPayload.Assets.Select(asset => Convert.ToInt64(asset)).ToList();
                    productDb.Name = TypedOr(threeSixtyPayload.Name, productDb.Name);
                    productDb.Note = TypedOr(threeSixtyPayload.Note, aiResult.Description); // typed description wins; AI fills a blank one
                    productDb.ChatContext = aiResult.ChatContext;
                    productDb.Status = threeSixtyPayload.Status;
                    productDb.Department = threeSixtyPayload.Department;
                    productDb.Approvals = threeSixtyPayload.Approvals;
                    productDb.Custodians = custodians;
                }
                else
                {
                    return BadRequest("Invalid 'kit' value. Must be 'asset' or '360'.");
                }
            }
            catch (JsonException ex)
            {
                return BadRequest($"Invalid payload format: {ex.Message}");
            }

            await _context.SaveChangesAsync();

            // --- BACKGROUND JOBS ---

            bool isNew360 = productDb.Kit == "360" && oldKit != "360";
            // regenerate the 360 glossary only when its tables really changed (a rename or note edit must not rewrite it)
            bool assetsChanged = !(productDb.Assets ?? new List<long>()).OrderBy(x => x).SequenceEqual(oldAssetIds.OrderBy(x => x));

            // verified answers read the product's tables: when they change, each verified answer must be re-checked
            if (assetsChanged || oldRepositoryId != productDb.RepositoryId || oldKit != productDb.Kit)
            {
                try
                {
                    await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Hubs.VerifiedAnswerService>()
                        .FlagProductChangedAsync(_currentUser.CompanyId, id, "The product's tables changed. Re-check this answer before it is shown as verified again.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("VerifiedAnswers")
                        .LogWarning(ex, "Could not mark verified answers for review after a product change; the serve-time structure check still keeps them from being served");
                }
            }

            if ((isNew360 || assetsChanged) && productDb.Kit == "360" && productDb.Assets != null && productDb.Assets.Count > 1)
            {
                await _jobScheduler.EnqueueProduct360Discovery(productDb.Id);
                await _jobScheduler.EnqueueGlossaryGeneration(productDb.Id);
            }

            // a table product: only when it has no glossary yet or its table changed
            if (productDb.Kit == "asset" && (string.IsNullOrWhiteSpace(productDb.Glossary) || oldRepositoryId != productDb.RepositoryId))
            {
                await _jobScheduler.EnqueueGlossaryGeneration(productDb.Id);
            }

            foreach (var newProduct in newlyCreatedProducts)
            {
                await _jobScheduler.EnqueueGlossaryGeneration(newProduct.Id);
            }

            var allAffectedIds = new List<long> { id };
            allAffectedIds.AddRange(newlyCreatedProducts.Select(p => p.Id));

            var allProductDbs = await _context.Products
                .Include(p => p.Owner)
                .Include(p => p.Connection)
                .Include(p => p.Company)
                .Where(p => allAffectedIds.Contains(p.Id))
                .ToListAsync();

            var responseList = new List<object>();
            foreach (var p in allProductDbs)
            {
                responseList.Add(await MapProductDbToFull(p));
            }

            if (responseList.Count == 1)
            {
                return Ok(new DocumentApiResponse<object> { Data = responseList.First() });
            }

            return Ok(new CollectionApiResponse<object>
            {
                Meta = new MetaCollection { Total = responseList.Count, Limit = responseList.Count, Skip = 0 },
                Data = responseList
            });
        }

        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] ProductDeletePayload payload)
        {
            if (payload?.Products == null || !payload.Products.Any())
            {
                return BadRequest("Product list cannot be empty.");
            }
            var productIds = payload.Products.Select(product => Convert.ToInt64(product)).ToList();
            var productsToDelete = await _context.Products.Where(p => productIds.Contains(p.Id) && p.CompanyId == _currentUser.CompanyId).ToListAsync();

            // the ids are in the body: name each product on an agent's audit trail, before it is gone
            foreach (var id in productIds.Distinct())
                AgentActionScope.Current?.Target(id.ToString(), productsToDelete.FirstOrDefault(p => p.Id == id)?.Name);

            if (productsToDelete.Count != productIds.Count)
            {
                return NotFound("One or more products not found.");
            }

            // the products' jobs go with them (discovery, relationships, ontology, glossary runs and their child runs);
            // otherwise they stay in the Jobs list pointing at nothing
            var jobIds = await _context.JobExecutions.Where(j => j.ProductId != null && productIds.Contains(j.ProductId.Value)).Select(j => j.Id).ToListAsync();
            for (var frontier = jobIds.ToList(); frontier.Count > 0;)
            {
                var children = await _context.JobExecutions.Where(j => j.ParentJobId != null && frontier.Contains(j.ParentJobId.Value) && !jobIds.Contains(j.Id))
                    .Select(j => j.Id).ToListAsync();
                jobIds.AddRange(children);
                frontier = children;
            }
            if (jobIds.Count > 0)
            {
                // a job outside the set that names one of them as parent just loses that link
                await _context.JobExecutions.Where(j => j.ParentJobId != null && jobIds.Contains(j.ParentJobId.Value) && !jobIds.Contains(j.Id))
                    .ExecuteUpdateAsync(u => u.SetProperty(j => j.ParentJobId, (long?)null));
                await _context.JobExecutions.Where(j => jobIds.Contains(j.Id)).ExecuteUpdateAsync(u => u.SetProperty(j => j.ParentJobId, (long?)null));
                await _context.JobExecutions.Where(j => jobIds.Contains(j.Id)).ExecuteDeleteAsync();
            }

            _context.Products.RemoveRange(productsToDelete);
            await _context.SaveChangesAsync();

            // and their ontologies (document + concept/property records), so nothing keeps pointing at their tables
            foreach (var pid in productIds.Select(x => x.ToString()))
            {
                try
                {
                    await _arangoService.QueryAsync<object>("REMOVE CONCAT('ontology_', @p) IN Ontology OPTIONS { ignoreErrors: true } RETURN 1",
                        new Dictionary<string, object> { { "p", pid } });
                    foreach (var coll in new[] { "OntologyConcept", "OntologyProperty" })
                        await _arangoService.QueryAsync<object>($"FOR c IN {coll} FILTER c.productId == @p REMOVE c IN {coll} RETURN 1",
                            new Dictionary<string, object> { { "p", pid } });
                }
                catch (Exception) { /* best effort: the product is already deleted */ }
            }
            return NoContent();
        }

        [HttpGet("{id}/glossary")]
        public async Task<ActionResult<DocumentApiResponse<Glossary>>> GetGlossary(long id)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);
            if (product == null) return NotFound();
            if (!await CanReadGlossary(id)) return GlossaryForbidden();

            return Ok(new DocumentApiResponse<Glossary> { Data = await GlossaryResponse(product) });
        }

        // every glossary endpoint returns the glossary body, so each needs the product's own productGlossaryRead rule
        private Task<bool> CanReadGlossary(long id) => _resourceAccess.HasProductPermissionAsync(id, "productGlossaryRead", User);

        private ObjectResult GlossaryForbidden() =>
            StatusCode(403, new { message = "You can see this product, but not its glossary. Request access to the product." });

        /// <summary>The glossary with its versions, certification, any held-back AI suggestion, and who can review it.</summary>
        private async Task<Glossary> GlossaryResponse(ProductDB product)
        {
            var reviewers = await _context.Users.Where(u => u.CompanyId == _currentUser.CompanyId && u.Kind != "service" && u.Id != _currentUser.UserId)
                .OrderBy(u => u.Name).Select(u => new { id = u.Id, name = u.Name, email = u.Email }).Take(200).ToListAsync();
            return new Glossary { Id = product.Id.ToString(), Content = product.Glossary ?? "", Governance = product.GlossaryGovernance, Reviewers = reviewers, Me = _currentUser.UserId };
        }

        private async Task<string?> CurrentUserName() =>
            await _context.Users.Where(u => u.Id == _currentUser.UserId).Select(u => u.Name).FirstOrDefaultAsync();

        /// <summary>
        /// Glossary certification, as for dashboards: anyone asks a named reviewer (business or technical); only that
        /// reviewer certifies or rejects; the requester never certifies their own request. A later edit marks the
        /// certification stale until the new version is reviewed.
        /// </summary>
        [HttpPost("{id}/glossary/certify")]
        public async Task<IActionResult> CertifyGlossary(long id, [FromBody] GlossaryCertifyInput input)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);
            if (product == null) return NotFound();
            if (!await CanReadGlossary(id)) return GlossaryForbidden();
            var g = product.GlossaryGovernance;
            var name = await CurrentUserName();
            var note = string.IsNullOrWhiteSpace(input?.Note) ? null : input!.Note!.Trim();
            if (note?.Length > 500) note = note[..500];
            var now = DateTime.UtcNow;
            switch ((input?.Action ?? "").Trim().ToLowerInvariant())
            {
                case "request":
                    if (string.IsNullOrWhiteSpace(product.Glossary)) return BadRequest(new { error = "There is no glossary to certify yet." });
                    if (g.Certified != null && g.Certified.Stale != true) return BadRequest(new { error = "This version is already certified." });
                    if (input?.ReviewerId is not long reviewerId) return BadRequest(new { error = "Choose who should certify it." });
                    if (reviewerId == _currentUser.UserId) return BadRequest(new { error = "Ask someone else: you cannot review your own request." });
                    var reviewer = await _context.Users.Where(u => u.Id == reviewerId && u.CompanyId == _currentUser.CompanyId).Select(u => u.Name).FirstOrDefaultAsync();
                    if (reviewer == null) return BadRequest(new { error = "That reviewer is not in your company." });
                    if (await OssieSemanticsService.AuthorMustAskAnotherAsync(_context, _currentUser.CompanyId, reviewerId,
                            g.Edited && string.Equals(g.UpdatedBy, reviewer, StringComparison.Ordinal), HttpContext.RequestAborted))
                        return BadRequest(new { error = $"{reviewer} wrote this version, so someone else must certify it (four-eyes review)." });
                    var role = string.Equals(input.ReviewerRole, "technical", StringComparison.OrdinalIgnoreCase) ? "technical" : "business";
                    if (g.Version == 0) g.Version = 1; // a glossary from before versioning: its first tracked version
                    g.Request = new GlossarySignOff { Version = g.Version, By = name, ById = _currentUser.UserId, At = now, Note = note, ReviewerId = reviewerId, Reviewer = reviewer, ReviewerRole = role };
                    GlossaryRules.Event(g, "requested", name, $"Assigned to {reviewer} ({role} review)" + (note != null ? $": {note}" : ""));
                    break;
                case "cancel":
                    if (g.Request == null) return BadRequest(new { error = "No request to cancel." });
                    if (g.Request.ById != _currentUser.UserId && product.OwnerId != _currentUser.UserId) return Forbid();
                    g.Request = null;
                    GlossaryRules.Event(g, "cancelled", name, note);
                    break;
                case "certify":
                case "reject":
                    if (g.Request == null) return BadRequest(new { error = "Ask a reviewer first: certification goes through a request." });
                    if (g.Request.ReviewerId != _currentUser.UserId)
                        return BadRequest(new { error = $"Only {g.Request.Reviewer ?? "the assigned reviewer"} can review this request." });
                    if (input!.Action!.Trim().ToLowerInvariant() == "certify")
                    {
                        // four-eyes: the person who wrote this version doesn't certify it, unless nobody else can
                        if (await OssieSemanticsService.AuthorMustAskAnotherAsync(_context, _currentUser.CompanyId, _currentUser.UserId,
                                g.Edited && !string.IsNullOrEmpty(g.UpdatedBy) && string.Equals(g.UpdatedBy, name, StringComparison.Ordinal),
                                HttpContext.RequestAborted))
                            return BadRequest(new { error = "You wrote this version, so someone else must certify it (four-eyes review). Reject it and ask another reviewer." });
                        g.Certified = new GlossarySignOff { Version = g.Version, By = name, ById = _currentUser.UserId, At = now, Note = note, ReviewerRole = g.Request.ReviewerRole };
                        GlossaryRules.Event(g, "certified", name, note);
                    }
                    else GlossaryRules.Event(g, "rejected", name, note);
                    g.Request = null;
                    break;
                case "withdraw":
                    if (g.Certified == null) return BadRequest(new { error = "It is not certified." });
                    if (product.OwnerId != _currentUser.UserId && g.Certified.ById != _currentUser.UserId) return Forbid();
                    g.Certified = null;
                    GlossaryRules.Event(g, "withdrawn", name, note);
                    break;
                default:
                    return BadRequest(new { error = "Unknown action." });
            }
            product.GlossaryGovernance = g;
            await _context.SaveChangesAsync();
            return Ok(new DocumentApiResponse<Glossary> { Data = await GlossaryResponse(product) });
        }

        /// <summary>Accept or dismiss the AI's suggested update (held back because a person owns the glossary).</summary>
        [HttpPost("{id}/glossary/suggestion")]
        public async Task<IActionResult> GlossarySuggestion(long id, [FromBody] GlossarySuggestionInput input)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);
            if (product == null) return NotFound();
            if (!await CanReadGlossary(id)) return GlossaryForbidden();
            var g = product.GlossaryGovernance;
            if (g.Suggestion == null) return BadRequest(new { error = "There is no suggested update." });
            var name = await CurrentUserName();
            if (string.Equals(input?.Action, "accept", StringComparison.OrdinalIgnoreCase))
            {
                product.Glossary = g.Suggestion.Content;
                g.Suggestion = null;
                // accepted by a person: a new version of theirs (a certification of an older version goes stale)
                GlossaryRules.PersonSaved(g, name);
                g.History[0].Action = "accepted";
            }
            else
            {
                g.Suggestion = null;
                GlossaryRules.Event(g, "dismissed", name);
            }
            product.GlossaryGovernance = g;
            await _context.SaveChangesAsync();
            return Ok(new DocumentApiResponse<Glossary> { Data = await GlossaryResponse(product) });
        }

        [HttpPut("{id}/glossary")]
        public async Task<ActionResult<DocumentApiResponse<Glossary>>> UpdateGlossary(long id, [FromBody] GlossaryUpdatePayload payload)
        {
            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);
            if (product == null) return NotFound();
            if (!await CanReadGlossary(id)) return GlossaryForbidden();

            // a person's version: it is theirs from now on (the AI only suggests), and a certification of an older version goes stale
            if (!string.Equals(product.Glossary ?? "", payload.Content ?? "", StringComparison.Ordinal))
            {
                var g = product.GlossaryGovernance;
                GlossaryRules.PersonSaved(g, await CurrentUserName());
                product.GlossaryGovernance = g;
            }
            product.Glossary = payload.Content;
            await _context.SaveChangesAsync();
            return Ok(new DocumentApiResponse<Glossary> { Data = await GlossaryResponse(product) });
        }

        [HttpPost("{id}/glossary/generate")]
        public async Task<ActionResult<DocumentApiResponse<Glossary>>> GenerateGlossary(long id)
        {

            var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);
            if (product == null)
            {
                return NotFound(new { message = $"Product with ID {id} not found." });
            }
            if (!await CanReadGlossary(id)) return GlossaryForbidden();

            try
            {
                string generatedMarkdown = null;

                if (product.Kit == "asset" && !string.IsNullOrEmpty(product.RepositoryId))
                {
                    var tableId = $"Table/{product.RepositoryId}";
                    generatedMarkdown = await _repositoryService.GenerateBusinessGlossaryAsync(tableId);
                }
                else if (product.Kit == "360" && product.Assets != null && product.Assets.Any())
                {
                    var assets = await _context.Products
                        .Where(p => product.Assets.Contains(p.Id))
                        .ToListAsync();

                    var tableIds = assets
                        .Where(a => !string.IsNullOrEmpty(a.RepositoryId))
                        .Select(a => $"Table/{a.RepositoryId}")
                        .ToList();

                    if (!tableIds.Any())
                    {
                        return BadRequest(new { message = "Glossary generation for this 360 product is not possible: none of its assets are linked to a data repository." });
                    }

                    generatedMarkdown = await _repositoryService.GenerateProduct360GlossaryAsync(product.Name, tableIds);
                }
                else
                {
                    return BadRequest(new { message = "Glossary generation is only supported for 'asset' products linked to a repository, or '360' products containing linked assets." });
                }

                // a known reason (an empty table, an unreachable source) is the person's to fix: say it as the message
                if (generatedMarkdown?.StartsWith("# Error") == true)
                    return UnprocessableEntity(new { message = generatedMarkdown["# Error".Length..].Trim(), error = generatedMarkdown["# Error".Length..].Trim() });
                if (string.IsNullOrWhiteSpace(generatedMarkdown))
                {
                    return StatusCode(500, new { message = "The AI service failed to generate the glossary. This could be due to issues fetching sample data or an API error.", details = generatedMarkdown });
                }

                // a person owns an edited or certified glossary: the regeneration is offered as a suggested update
                var gov = product.GlossaryGovernance;
                if (GlossaryRules.AiGenerated(gov, generatedMarkdown, string.IsNullOrWhiteSpace(product.Glossary), "Regenerate clicked"))
                    product.Glossary = generatedMarkdown;
                product.GlossaryGovernance = gov;
                await _context.SaveChangesAsync();

                return Ok(new DocumentApiResponse<Glossary> { Data = await GlossaryResponse(product) });
            }
            catch (Exception ex)
            {

                return StatusCode(500, new { message = "An unexpected error occurred during glossary generation.", details = ex.Message });
            }
        }

        [HttpGet("{id}/insights")]
        public async Task<ActionResult<DocumentApiResponse<Insights>>> GetInsights(long id)
        {
            var product = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId);
            if (product == null)
            {
                return NotFound();
            }
            // insights are computed from the data (quality, profiles): reading them is reading the data
            if (!await _resourceAccess.HasProductPermissionAsync(id, "productInsightsRead", User))
                return StatusCode(403, new { message = "You can see this product's description, but not insights from its data. Request access to the product." });

            string? repositoryTableKey = null;
            if (string.Equals(product.Kit, "asset", StringComparison.OrdinalIgnoreCase))
            {
                repositoryTableKey = product.RepositoryId;
            }
            else if (string.Equals(product.Kit, "360", StringComparison.OrdinalIgnoreCase) && product.Assets?.Count > 0)
            {
                var firstAssetId = product.Assets[0];
                var assetProduct = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == firstAssetId);
                repositoryTableKey = assetProduct?.RepositoryId;
            }

            var workflows = await _context.Workflows.AsNoTracking().Where(w => w.ProductId == id).ToListAsync();
            // real usage: allowed views/queries of this product recorded in the Audit log (people, not jobs)
            var usageSince = DateTime.UtcNow.AddMonths(-12);
            var productKey = id.ToString();
            var usage = (await _context.AccessEvents.AsNoTracking()
                    .Where(e => e.CompanyId == product.CompanyId && e.ResourceKind == ResourceGrantKinds.Product && e.ResourceId == productKey
                                && e.Allowed && e.AtUtc >= usageSince && e.Action.StartsWith("product")
                                && (e.ActorType == null || e.ActorType == "user"))
                    .Select(e => new { e.AtUtc, e.Action })
                    .ToListAsync())
                .Select(e => new ProductInsightsBuilder.UsageEvent(e.AtUtc, e.Action))
                .ToList();
            var insights = await ProductInsightsBuilder.BuildAsync(product, workflows, _repositoryQualityLoader, repositoryTableKey, usage);

            return Ok(new DocumentApiResponse<Insights> { Data = insights });
        }

        [HttpPost("generate")]
        public async Task<ActionResult<DocumentApiResponse<object>>> Generate([FromBody] JsonElement payload)
        {
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            try
            {
                // 1. Detect if this is a 360 Product or an Asset Product based on payload properties
                bool isThreeSixty = payload.TryGetProperty("assets", out _);

                if (isThreeSixty)
                {
                    var threeSixtyPayload = payload.Deserialize<ProductThreeSixtyCreatePayload>(options);
                    if (threeSixtyPayload == null)
                    {
                        return BadRequest("Invalid 360 payload.");
                    }

                    if (threeSixtyPayload.Assets?.Any() == true)
                    {
                        // We need to fetch the repository details for every asset included in the 360
                        var repoDetailsList = new List<RepositoryBase>();

                        foreach (var assetIdStr in threeSixtyPayload.Assets)
                        {
                            if (long.TryParse(assetIdStr, out long assetId))
                            {
                                var assetProduct = await _context.Products.FirstOrDefaultAsync(p => p.Id == assetId && p.CompanyId == _currentUser.CompanyId);
                                if (assetProduct != null && !string.IsNullOrEmpty(assetProduct.RepositoryId))
                                {
                                    var repo = await _repositoryService.GetRepositoryDetailsAsync("Table/" + assetProduct.RepositoryId);
                                    if (repo != null) repoDetailsList.Add(repo);
                                }
                            }
                        }

                        if (repoDetailsList.Any())
                        {
                            var aiResult = await _openAIService.GenerateProduct360DescriptionAsync(repoDetailsList);
                            threeSixtyPayload.Note = aiResult.Description;
                            threeSixtyPayload.ChatContext = aiResult.ChatContext;
                        }
                    }

                    return Ok(new DocumentApiResponse<object> { Data = threeSixtyPayload });
                }
                else
                {
                    var assetPayload = payload.Deserialize<ProductAssetCreatePayload>(options);
                    if (assetPayload == null)
                    {
                        return BadRequest("Invalid asset payload.");
                    }

                    if (assetPayload.Repository?.Any() == true)
                    {
                        var repositoryBase = await _repositoryService.GetRepositoryDetailsAsync("Table/" + assetPayload.Repository.FirstOrDefault());
                        var aiResult = await _openAIService.GenerateProductDescriptionAsync(repositoryBase);
                        assetPayload.Note = aiResult.Description;
                        assetPayload.ChatContext = aiResult.ChatContext;
                    }

                    return Ok(new DocumentApiResponse<object> { Data = assetPayload });
                }
            }
            catch (JsonException ex)
            {
                return BadRequest($"Invalid payload format: {ex.Message}");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"An error occurred during generation: {ex.Message}");
            }
        }

        /// <summary>The person's typed text when there is any; otherwise the generated fallback.</summary>
        private static string TypedOr(string? typed, string? fallback) =>
            !string.IsNullOrWhiteSpace(typed) ? typed.Trim() : fallback ?? string.Empty;

        /// <summary>Uses <see cref="RepositoryTable.FriendlyName"/> when set; otherwise physical repository name.</summary>
        private static string BuildAutoAssetProductName(RepositoryBase repoDetails)
        {
            if (repoDetails is RepositoryTable rt && !string.IsNullOrWhiteSpace(rt.FriendlyName))
            {
                var label = rt.FriendlyName.Trim();
                if (label.Length > 400)
                    label = label[..400];
                return label;
            }
            return repoDetails.Name;
        }

        private async Task<ProductBaseFull> MapProductDbToFull(ProductDB product)
        {
            var lightPart = await MapProductDbToLight(product);

            var signatoryIds = product.Approvals?.Select(a => long.Parse(a.Signatory)).Distinct().ToList() ?? new List<long>();
            var signatoryUserMap = new Dictionary<long, UserLight>();
            if (signatoryIds.Any())
            {
                var users = await _context.Users
                    .Where(u => signatoryIds.Contains(u.Id))
                    .Select(u => new UserLight { Id = u.Id.ToString(), Name = u.Name, Status = u.Status, Email = u.Email })
                    .ToListAsync();
                signatoryUserMap = users.ToDictionary(u => long.Parse(u.Id), u => u);
            }

            var owner = product.Owner != null ? new UserLight { Id = product.Owner.Id.ToString(), Name = product.Owner.Name } : null;


            var approvals = product.Approvals?.Select(a => new ProductApprovalResponse
            {
                Step = a.Step,
                Sla = a.Sla,
                Signatory = signatoryUserMap.GetValueOrDefault(long.Parse(a.Signatory))
            }).ToList() ?? new List<ProductApprovalResponse>();

            if (lightPart is ProductAssetLight assetLight)
            {
                return new ProductAssetFull
                {
                    Id = assetLight.Id,
                    Name = assetLight.Name,
                    Note = assetLight.Note,
                    ChatContext = assetLight.ChatContext,
                    Status = assetLight.Status,
                    Kit = assetLight.Kit,
                    Certification = assetLight.Certification,
                    Sensitivity = assetLight.Sensitivity,
                    Department = assetLight.Department,
                    Connection = assetLight.Connection,
                    Repository = assetLight.Repository,
                    Sla = product.Sla,
                    Created = product.CreatedDate,
                    Owner = owner,
                    Approvals = approvals,
                    Custodians = product.Custodians
                };
            }

            if (lightPart is ProductThreeSixtyLight threeSixtyLight)
            {
                return new ProductThreeSixtyFull
                {
                    Id = threeSixtyLight.Id,
                    Name = threeSixtyLight.Name,
                    Note = threeSixtyLight.Note,
                    ChatContext = threeSixtyLight.ChatContext,
                    Status = threeSixtyLight.Status,
                    Kit = threeSixtyLight.Kit,
                    Certification = threeSixtyLight.Certification,
                    Sensitivity = threeSixtyLight.Sensitivity,
                    Department = threeSixtyLight.Department,
                    Assets = threeSixtyLight.Assets,
                    Sla = product.Sla,
                    Created = product.CreatedDate,
                    Owner = owner,
                    Approvals = approvals,
                    Custodians = product.Custodians
                };
            }

            return new ProductBaseFull
            {
                Id = product.Id.ToString(),
                Name = product.Name,
                Note = product.Note,
                ChatContext = product.ChatContext,
                Status = product.Status,
                Kit = product.Kit,
                Certification = product.Certification ?? new Certification { Status = "pending" },
                Sla = product.Sla,
                Created = product.CreatedDate,
                Owner = owner,
                Approvals = approvals,
                Custodians = product.Custodians
            };
        }

        private async Task<ProductBaseLight> MapProductDbToLight(ProductDB product)
        {
            if (product == null) return null;

            var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
            if (department == null && !string.IsNullOrEmpty(product.Department))
            {
                department = new Department { Id = product.Department };
            }
            var certification = product.Certification ?? new Certification { Status = "pending" };

            if (product.Kit == "asset")
            {
                RepositoryBase repository = null;
                if (!string.IsNullOrEmpty(product.RepositoryId))
                {
                    repository = await _repositoryService.GetRepositoryLightAsync("Table/" + product.RepositoryId);
                }

                if (product.Connection != null && repository != null)
                    repository.Platform = GetPlatformProfile(product.Connection.PlatformName);

                var assetLight = new ProductAssetLight
                {
                    Id = product.Id.ToString(),
                    Name = product.Name,
                    Note = product.Note,
                    ChatContext = product.ChatContext,
                    Status = product.Status,
                    Kit = product.Kit,
                    Certification = certification,
                    Sensitivity = product.Sensitivity ?? "internal",
                    Department = department,
                    Connection = product.Connection != null ? MapConnectionDbToLight(product.Connection) : null,

                    Repository = repository
                };
                ProductLightMappingHelper.ApplyTableVisuals(assetLight, repository);
                return assetLight;
            }

            List<ProductAssetLight> assetProducts = new List<ProductAssetLight>();
            if (product.Assets?.Any() == true)
            {

                var assetDbList = await _context.Products.Where(p => product.Assets.Contains(p.Id)).Include(p=>p.Company).Include(p=>p.Connection).ToListAsync();

                foreach (var p in assetDbList)
                {
                    assetProducts.Add((ProductAssetLight)await MapProductDbToLight(p));
                }
            }

            return new ProductThreeSixtyLight
            {
                Id = product.Id.ToString(),
                Name = product.Name,
                Note = product.Note,
                ChatContext = product.ChatContext,
                Status = product.Status,
                Kit = product.Kit,
                Certification = certification,
                Sensitivity = product.Sensitivity ?? "internal",
                Department = department,
                Assets = assetProducts

            };
        }

        private ConnectionLight MapConnectionDbToLight(ConnectionDB db)
        {
            return new ConnectionLight
            {
                Id = db.Id,
                Name = db.Name,
                Status = db.Status,
                Note = db.Note,
                Platform = GetPlatformProfile(db.PlatformName)
            };
        }

        private PlatformProfile GetPlatformProfile(string platformKey)
        {
            var platformMap = PlatformProvider.GetPlatforms();
            var platformInfo = platformMap.FirstOrDefault(p => p.Key == platformKey);

            return new PlatformProfile
            {
                Key = platformKey,
                Label = platformInfo?.Label ?? platformKey,
                Type = platformInfo?.Type ?? "unknown",
                Image = platformInfo?.Image
            };
        }

        /// <summary>Who can find the product and read its docs: "organization" (everyone; data on request) or "restricted"
        /// (only the people, roles and departments it's shared with). The owner and access managers can change it.</summary>
        [HttpGet("{id:long}/audience")]
        public async Task<ActionResult> GetAudience(long id)
        {
            var p = await _context.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _currentUser.CompanyId);
            if (p == null || !await _resourceAccess.HasProductPermissionAsync(id, "productDetailsRead", User)) return NotFound();
            var deps = (await _context.Companies.AsNoTracking().Where(c => c.Id == _currentUser.CompanyId).Select(c => c.Departments).FirstOrDefaultAsync()) ?? new();
            var dep = deps.Where(d => d.Id == p.Department).Select(d => new { id = d.Id, name = d.Name }).FirstOrDefault();
            var tags = dep == null ? new List<DepartmentGroupDb>() : await _context.DepartmentGroups.AsNoTracking().Where(d => d.CompanyId == _currentUser.CompanyId && d.DepartmentId == dep.id).ToListAsync();
            var roleNames = await _context.Roles.AsNoTracking().Where(r => r.CompanyId == _currentUser.CompanyId).ToDictionaryAsync(r => r.Id.ToString(), r => r.Name);
            var teamNames = _teams == null ? new Dictionary<string, string>() : (await _teams.ListAsync(_currentUser.CompanyId)).ToDictionary(t => t.Key, t => t.Name);
            var ga = await GeneralAccessSvc.GetAsync(id);
            return Ok(new
            {
                audience = p.Audience ?? "organization",
                sensitivity = p.Sensitivity ?? "internal",
                // who can open it: "company" or "restricted" (grants only add); explicit = set on the product, not resolved
                generalAccess = ga?.Value ?? GeneralAccess.Company,
                generalAccessExplicit = ga?.Explicit ?? false,
                department = dep,
                groups = tags.Select(t => new { kind = t.GroupKind, id = t.GroupId, level = t.Level, name = (t.GroupKind == "role" ? roleNames : teamNames).GetValueOrDefault(t.GroupId, t.GroupId) }),
                canChange = CanChangeAudience(p),
            });
        }

        public sealed class ProductConditionPayload { public string? Status { get; set; } public string? Note { get; set; } }

        /// <summary>
        /// The product's lifecycle from its ⋯ menu (ProductStage): certify a draft, return it to draft, or archive a
        /// certified product. Each needs its own permission on the product (productCertify / productDraft / productArchive).
        /// </summary>
        [HttpPut("{id:long}/condition")]
        public async Task<ActionResult> SetCondition(long id, [FromBody] ProductConditionPayload payload)
        {
            var p = await _context.Products.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _currentUser.CompanyId);
            if (p == null) return NotFound();
            var status = (payload?.Status ?? "").Trim().ToLowerInvariant();
            var permission = status switch { "certified" => "productCertify", "draft" => "productDraft", "archived" => "productArchive", _ => null };
            if (permission == null) return BadRequest(new { message = "Status is certified, draft or archived." });
            if (!await _resourceAccess.HasProductPermissionAsync(id, permission, User))
                return StatusCode(403, new { message = "You don't have permission to change this product's status." });
            var note = string.IsNullOrWhiteSpace(payload!.Note) ? null : payload.Note.Trim();
            if (note?.Length > 1000) note = note[..1000];
            if (status != "draft" && note == null) return BadRequest(new { message = "Add a note explaining the change." });

            var me = new UserLight { Id = _currentUser.UserId.ToString(), Name = await CurrentUserName() };
            var cert = p.Certification;
            var isCertified = string.Equals(cert?.Status, "certified", StringComparison.OrdinalIgnoreCase);
            switch (status)
            {
                case "certified":
                    if (p.Status == "archived") return BadRequest(new { message = "Archived products go back to draft before they are certified again." });
                    if (isCertified) return BadRequest(new { message = "It is already certified." });
                    // a deprecation is its own decision: certifying again does not undo it
                    p.Certification = new Certification { Status = "certified", Created = DateTime.UtcNow, Issuer = me, Note = note, Deprecated = cert?.Deprecated };
                    break;
                case "draft":
                    // back to draft: uncertified and, if it was archived, active again
                    p.Certification = new Certification { Status = "pending", Deprecated = cert?.Deprecated };
                    if (p.Status == "archived") p.Status = "active";
                    break;
                case "archived":
                    if (p.Status == "archived") return BadRequest(new { message = "It is already archived." });
                    cert ??= new Certification { Status = "pending" };
                    cert.ArchivedAt = DateTime.UtcNow;
                    cert.ArchivedBy = me;
                    cert.ArchiveNote = note;
                    p.Certification = cert;
                    p.Status = "archived";
                    break;
            }
            await _context.SaveChangesAsync();
            return Ok(new { id = p.Id.ToString(), status = p.Status, certification = p.Certification, archival = p.Status == "archived" ? new ProductArchival { Created = p.Certification?.ArchivedAt, Owner = p.Certification?.ArchivedBy, Note = p.Certification?.ArchiveNote } : null });
        }

        public sealed class ProductAudiencePayload { public string? Audience { get; set; } public string? Sensitivity { get; set; } public string? GeneralAccess { get; set; } }

        [HttpPut("{id:long}/audience")]
        public async Task<ActionResult> SetAudience(long id, [FromBody] ProductAudiencePayload payload)
        {
            var p = await _context.Products.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _currentUser.CompanyId);
            if (p == null) return NotFound();
            if (!CanChangeAudience(p)) return StatusCode(403, new { message = "Only the product's owner or an access manager can change who can find it." });
            if (payload.Audience != null)
            {
                var a = payload.Audience.Trim().ToLowerInvariant();
                if (a is not ("organization" or "restricted")) return BadRequest(new { message = "Audience is organization or restricted." });
                p.Audience = a == "organization" ? null : a;
            }
            if (payload.Sensitivity != null)
            {
                var sv = payload.Sensitivity.Trim().ToLowerInvariant();
                if (sv is not ("internal" or "confidential" or "restricted")) return BadRequest(new { message = "Sensitivity is internal, confidential or restricted." });
                p.Sensitivity = sv == "internal" ? null : sv;
            }
            await _context.SaveChangesAsync();
            // General access: the same permission as managing its grants (owner or productPermissionCreate), audited
            if (payload.GeneralAccess != null)
            {
                if (GeneralAccess.Normalize(payload.GeneralAccess) is not { } ga) return BadRequest(new { message = "General access is company or restricted." });
                // Confidential and stricter products can't be Company (their data needs a grant or approved request)
                try { await GeneralAccessSvc.SetAsync(id, ga); }
                catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
            }
            return await GetAudience(id);
        }

        /// <summary>
        /// The General access a new product would get (Publish form: "Who can open it"): Restricted for Confidential or
        /// Restricted sensitivity or tables classified as PII, otherwise the company's access default.
        /// </summary>
        [HttpGet("general-access/default")]
        public async Task<ActionResult> GeneralAccessDefault([FromQuery] string? sensitivity, [FromQuery] List<string>? repository, [FromQuery] List<long>? asset)
        {
            var (value, reason) = await GeneralAccessSvc.DefaultForAsync(sensitivity, repository, asset);
            return Ok(new { generalAccess = value, reason });
        }

        private GeneralAccessService GeneralAccessSvc => HttpContext.RequestServices.GetRequiredService<GeneralAccessService>();

        private AccessTeamService? _teams => HttpContext.RequestServices.GetService(typeof(AccessTeamService)) as AccessTeamService;

        /// <summary>CertificationJson (jsonb) of a certified product: {"Status":"certified",…} (camelCase too).</summary>
        private const string CertifiedJson = "{\"Status\":\"certified\"}";
        private const string CertifiedJsonLower = "{\"status\":\"certified\"}";

        /// <summary>The form's sensitivity: internal (stored as null, the default), confidential or restricted.</summary>
        /// <summary>
        /// Per-table level from "sensitivityByRepository" (sent by the Publish form when several tables are
        /// published and the person left the level as suggested), else the form's single level.
        /// </summary>
        private static string? SensitivityOf(JsonElement payload, string repoId)
        {
            if (payload.ValueKind == JsonValueKind.Object
                && payload.TryGetProperty("sensitivityByRepository", out var map) && map.ValueKind == JsonValueKind.Object
                && map.TryGetProperty(repoId, out var el) && el.ValueKind == JsonValueKind.String)
            {
                var v = (el.GetString() ?? "").Trim().ToLowerInvariant();
                return v is "confidential" or "restricted" ? v : null;
            }
            return SensitivityOf(payload);
        }

        private static string? SensitivityOf(JsonElement payload)
        {
            if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("sensitivity", out var el) || el.ValueKind != JsonValueKind.String) return null;
            var v = (el.GetString() ?? "").Trim().ToLowerInvariant();
            return v is "confidential" or "restricted" ? v : null;
        }

        private bool CanChangeAudience(ProductDB p) =>
            p.OwnerId == _currentUser.UserId || JwtScopeClaims.HasScope(User, "products", "productPermissionCreate");

        [HttpGet("{id}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListProductGrants(long id)
        {
            try
            {
                return Ok(await _grantService.ListAsync(ResourceGrantKinds.Product, id.ToString(), User));
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
        }

        [HttpPost("{id}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateProductGrant(long id, [FromBody] ResourceGrantWritePayload payload)
        {
            try
            {
                var created = await _grantService.CreateAsync(ResourceGrantKinds.Product, id.ToString(), payload, User);
                return CreatedAtAction(nameof(ListProductGrants), new { id }, created);
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPut("{id}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateProductGrant(long id, Guid grantId, [FromBody] ResourceGrantWritePayload payload)
        {
            try
            {
                var u = await _grantService.UpdateAsync(ResourceGrantKinds.Product, id.ToString(), grantId, payload, User);
                return u == null ? NotFound() : Ok(u);
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpDelete("{id}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteProductGrant(long id, Guid grantId)
        {
            try
            {
                var ok = await _grantService.DeleteAsync(ResourceGrantKinds.Product, id.ToString(), grantId, User);
                return ok ? NoContent() : NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
        }
    }

    // Helper class for building filter queries dynamically.
    public static class PredicateBuilder
    {
        public static Expression<Func<T, bool>> New<T>(bool defaultExpression)
        {
            return f => defaultExpression;
        }

        public static Expression<Func<T, bool>> Or<T>(this Expression<Func<T, bool>> expr1, Expression<Func<T, bool>> expr2)
        {
            var invokedExpr = Expression.Invoke(expr2, expr1.Parameters.Cast<Expression>());
            return Expression.Lambda<Func<T, bool>>(Expression.OrElse(expr1.Body, invokedExpr), expr1.Parameters);
        }
    }
}