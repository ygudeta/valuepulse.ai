using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Text.Json;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers
{
    [Route("[controller]")]
    [ApiController]
    public class ExplorerController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoService;
        private readonly RepositoryService _repositoryService;
        private readonly OpenAIService _openAIService;
        private readonly SemanticInferenceService _inferenceService;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IResourceAccessEvaluator _resourceAccess;
        private readonly IEffectivePermissionsService _effectivePermissions;
        private readonly AccessEventLog? _accessLog;

        public ExplorerController(
            ArangoGraphService arangoService,
            AppDbContext context,
            RepositoryService repositoryService,
            OpenAIService openAIService,
            SemanticInferenceService inferenceService,
            ICurrentUserContext currentUser,
            IResourceGrantService grantService,
            IResourceGrantEmbedService grantEmbed,
            IResourceAccessEvaluator resourceAccess,
            IEffectivePermissionsService effectivePermissions,
            AccessEventLog? accessLog = null)
        {
            _accessLog = accessLog;
            _arangoService = arangoService;
            _context = context;
            _repositoryService = repositoryService;
            _openAIService = openAIService;
            _inferenceService = inferenceService;
            _currentUser = currentUser;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _resourceAccess = resourceAccess;
            _effectivePermissions = effectivePermissions;
        }

        // GET: /explorer?pinned=true&limit=10&skip=0&from=product&entity=123&search=load factor
        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<ExplorerQueryModel>>> List(
            [FromQuery] bool? pinned,
            [FromQuery] string? from,
            [FromQuery] string? entity,
            [FromQuery] int? limit,
            [FromQuery] int? skip,
            [FromQuery] string? search)
        {
            var query = _context.Explorers.Where(e => e.CompanyId == _currentUser.CompanyId);

            // Search: every word must appear in the name, the note or the SQL (case-insensitive)
            if (!string.IsNullOrWhiteSpace(search))
                foreach (var word in search.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
                {
                    var like = "%" + word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                    query = query.Where(e => EF.Functions.ILike(e.Name, like) || EF.Functions.ILike(e.Note ?? "", like) || EF.Functions.ILike(e.Input, like));
                }

            // Filters
            if (pinned.HasValue)
                query = query.Where(e => e.Pinned == pinned.Value);

            if (!string.IsNullOrWhiteSpace(from))
                query = query.Where(e => e.SourceFrom == from);

            if (!string.IsNullOrWhiteSpace(entity))
                query = query.Where(e => e.SourceEntity == entity);

            var totalRecords = await query.CountAsync();

            int pageLimit = limit ?? 10;
            int pageSkip = skip ?? 0;

            // 2. Original Projection Logic
            var intermediateData = await query
                .OrderByDescending(e => e.CreatedDate)
                .Select(e => new
                {
                    e.Id,
                    e.CreatedDate,
                    e.Name,
                    e.Note,
                    e.Pinned,
                    e.Input,
                    e.SourceFrom,
                    e.SourceEntity,
                    e.Engine,
                    e.Semantic,
                    Product = e.SourceFrom == "product"
                        ? _context.Products.Where(p => p.Id.ToString() == e.SourceEntity)
                            .Select(p => new
                            {
                                p.Id,
                                p.Status,
                                p.Name,
                                p.Kit,
                                p.Note,
                                DepartmentId = p.Department,
                                p.RepositoryId,
                                p.RepositoryJson,
                                p.CertificationJson,
                                p.ConnectionId,
                                p.Assets
                            }).FirstOrDefault()
                        : null,
                    Connection = e.SourceFrom == "connection"
                        ? _context.Connections.Where(c => c.Id.ToString() == e.SourceEntity)
                            .Select(c => new
                            {
                                c.Id,
                                c.Name,
                                c.Status,
                                c.Note,
                                c.PlatformName
                            }).FirstOrDefault()
                        : null
                })
                .Skip(pageSkip)
                .Take(pageLimit)
                .ToListAsync();

            var explorers = new List<ExplorerQueryModel>();

            // 3. Fixed Hydration Loop
            foreach (var d in intermediateData)
            {
                object sourceEntity = null;

                if (d.SourceFrom == "product" && d.Product != null)
                {
                    var productWithCompany = await _context.Products.Include(p => p.Company)
                        .FirstOrDefaultAsync(p => p.Id == d.Product.Id);

                    var department = productWithCompany?.Company?.Departments?
                        .FirstOrDefault(dep => dep.Id.ToString() == d.Product.DepartmentId);

                    var certification = !string.IsNullOrEmpty(d.Product.CertificationJson)
                        ? JsonSerializer.Deserialize<Certification>(d.Product.CertificationJson)
                        : new Certification { Status = "pending" };

                    if (string.Equals(d.Product.Kit, "360", StringComparison.OrdinalIgnoreCase))
                    {
                        // 360: load each child asset to build the assets list
                        var assetIds = d.Product.Assets ?? new List<long>();
                        var assetEntities = new List<object>();
                        foreach (var assetId in assetIds)
                        {
                            var assetDb = await _context.Products
                                .Include(p => p.Connection)
                                .FirstOrDefaultAsync(p => p.Id == assetId);
                            if (assetDb == null) continue;

                            var assetPlatform = GetPlatformProfile(assetDb.Connection?.PlatformName);
                            RepositoryBase assetRepo = null;
                            if (!string.IsNullOrEmpty(assetDb.RepositoryId))
                            {
                                assetRepo = await _repositoryService.GetRepositoryLightAsync("Table/" + assetDb.RepositoryId);
                                if (assetRepo != null) { assetRepo.Definitions = null; assetRepo.Platform = assetPlatform; }
                            }

                            string? assetIcon = null;
                            string? assetColor = null;
                            if (assetRepo is RepositoryTable art)
                            {
                                assetIcon = art.Icon;
                                assetColor = art.Color;
                            }

                            assetEntities.Add(new
                            {
                                id = assetDb.Id.ToString(),
                                name = assetDb.Name,
                                kit = assetDb.Kit,
                                connection = assetDb.Connection != null
                                    ? new { id = assetDb.Connection.Id.ToString(), name = assetDb.Connection.Name, platform = assetPlatform }
                                    : (object)null,
                                repository = (object)assetRepo,
                                icon = assetIcon,
                                color = assetColor
                            });
                        }

                        sourceEntity = new
                        {
                            id = d.Product.Id.ToString(),
                            status = d.Product.Status,
                            name = d.Product.Name,
                            kit = d.Product.Kit,
                            note = d.Product.Note,
                            department,
                            certification,
                            assets = assetEntities
                        };
                    }
                    else
                    {
                        // asset: single connection + repository
                        var connDb = d.Product.ConnectionId.HasValue
                            ? await _context.Connections.FindAsync(d.Product.ConnectionId.Value)
                            : null;
                        var platform = GetPlatformProfile(connDb?.PlatformName);

                        RepositoryBase repository = null;
                        if (!string.IsNullOrEmpty(d.Product.RepositoryId))
                        {
                            repository = await _repositoryService.GetRepositoryLightAsync("Table/" + d.Product.RepositoryId);
                            if (repository != null) { repository.Definitions = null; repository.Platform = platform; }
                        }

                        string? icon = null;
                        string? color = null;
                        if (repository is RepositoryTable rtList)
                        {
                            icon = rtList.Icon;
                            color = rtList.Color;
                        }

                        sourceEntity = new
                        {
                            id = d.Product.Id.ToString(),
                            status = d.Product.Status,
                            name = d.Product.Name,
                            kit = d.Product.Kit,
                            note = d.Product.Note,
                            department,
                            repository = (object)repository,
                            icon,
                            color,
                            connection = connDb != null ? new { id = connDb.Id.ToString(), name = connDb.Name, platform } : (object)null,
                            certification
                        };
                    }
                }
                else if (d.SourceFrom == "connection" && d.Connection != null)
                {
                    sourceEntity = new
                    {
                        id = d.Connection.Id.ToString(),
                        d.Connection.Name,
                        d.Connection.Status,
                        d.Connection.Note,
                        platform = GetPlatformProfile(d.Connection.PlatformName)
                    };
                }

                else if (d.SourceFrom == "repository")
                {
                    var repository = await _repositoryService.GetRepositoryLightAsync("Table/" + d.SourceEntity);

                    if (repository != null)
                    {
                        repository.Definitions = null;
                        repository.Platform = GetPlatformProfile(await TablePlatformKeyAsync(d.SourceEntity, repository.Platform?.Key));

                        sourceEntity = repository;
                    }
                }

                explorers.Add(new ExplorerQueryModel
                {
                    Id = d.Id.ToString(),
                    Created = d.CreatedDate,
                    Name = d.Name,
                    Note = d.Note,
                    Pinned = d.Pinned,
                    Input = d.Input,
                    Engine = d.Engine,
                    Semantic = d.Semantic,
                    Source = new ExplorerSourceModel
                    {
                        From = d.SourceFrom,
                        Entity = sourceEntity
                    }
                });
            }

            var explorerIds = intermediateData.ConvertAll(d => d.Id.ToString());
            var explorerPerms = await _effectivePermissions.GetEffectiveForManyAsync(
                ResourceGrantKinds.Explorer, explorerIds, User);
            foreach (var ex in explorers)
            {
                if (explorerPerms.TryGetValue(ex.Id, out var perms))
                    ex.Permissions = perms.ToList();
            }

            return Ok(new CollectionApiResponse<ExplorerQueryModel>
            {
                Meta = new MetaCollection { Total = totalRecords, Limit = pageLimit, Skip = pageSkip },
                Data = explorers
            });
        }

        // GET: /explorer/{id}
        [HttpGet("{id:long}")]
        public async Task<ActionResult<DocumentApiResponse<ExplorerQueryModel>>> GetById(long id)
        {
            var intermediateData = await _context.Explorers
                .Where(e => e.Id == id && e.CompanyId == _currentUser.CompanyId)
                .Select(e => new
                {
                    e.Id,
                    e.CreatedDate,
                    e.Name,
                    e.Note,
                    e.Pinned,
                    e.Input,
                    e.SourceFrom,
                    e.SourceEntity,
                    e.Engine,
                    e.Semantic, // <--- Select Semantic Data
                    Product = e.SourceFrom == "product"
                        ? _context.Products.Where(p => p.Id.ToString() == e.SourceEntity)
                            .Select(p => new
                            {
                                p.Id,
                                p.Status,
                                p.Name,
                                p.Kit,
                                p.Note,
                                DepartmentName = p.Department,
                                p.RepositoryId,
                                p.RepositoryJson,
                                p.CertificationJson,
                                p.ConnectionId,
                                p.Assets
                            }).FirstOrDefault()
                        : null,
                    Connection = e.SourceFrom == "connection"
                        ? _context.Connections.Where(c => c.Id.ToString() == e.SourceEntity)
                            .Select(c => new
                            {
                                c.Id,
                                c.Name,
                                c.Status,
                                c.Note,
                                c.PlatformName
                            }).FirstOrDefault()
                        : null
                })
                .FirstOrDefaultAsync();

            if (intermediateData == null)
            {
                return NotFound();
            }

            if (!await _resourceAccess.HasExplorerPermissionAsync(id, "queriesList", User))
                return Forbid();

            object entity = null;

            if (intermediateData.SourceFrom == "product" && intermediateData.Product != null)
            {
                var department = await _context.Departments
                    .Where(d => d.Name == intermediateData.Product.DepartmentName)
                    .Select(d => new { id = d.Id.ToString(), name = d.Name })
                    .FirstOrDefaultAsync();

                var certification = !string.IsNullOrEmpty(intermediateData.Product.CertificationJson)
                    ? JsonSerializer.Deserialize<Certification>(intermediateData.Product.CertificationJson)
                    : new Certification { Status = "pending" };

                if (string.Equals(intermediateData.Product.Kit, "360", StringComparison.OrdinalIgnoreCase))
                {
                    var assetIds = intermediateData.Product.Assets ?? new List<long>();
                    var assetEntities = new List<object>();
                    foreach (var assetId in assetIds)
                    {
                        var assetDb = await _context.Products
                            .Include(p => p.Connection)
                            .FirstOrDefaultAsync(p => p.Id == assetId);
                        if (assetDb == null) continue;

                        var assetPlatform = GetPlatformProfile(assetDb.Connection?.PlatformName);
                        RepositoryBase assetRepo = null;
                        if (!string.IsNullOrEmpty(assetDb.RepositoryId))
                        {
                            assetRepo = await _repositoryService.GetRepositoryLightAsync("Table/" + assetDb.RepositoryId);
                            if (assetRepo != null) { assetRepo.Definitions = null; assetRepo.Platform = assetPlatform; }
                        }

                        string? assetIconDetail = null;
                        string? assetColorDetail = null;
                        if (assetRepo is RepositoryTable art2)
                        {
                            assetIconDetail = art2.Icon;
                            assetColorDetail = art2.Color;
                        }

                        assetEntities.Add(new
                        {
                            id = assetDb.Id.ToString(),
                            name = assetDb.Name,
                            kit = assetDb.Kit,
                            connection = assetDb.Connection != null
                                ? new { id = assetDb.Connection.Id.ToString(), name = assetDb.Connection.Name, platform = assetPlatform }
                                : (object)null,
                            repository = (object)assetRepo,
                            icon = assetIconDetail,
                            color = assetColorDetail
                        });
                    }

                    entity = new
                    {
                        id = intermediateData.Product.Id.ToString(),
                        status = intermediateData.Product.Status,
                        name = intermediateData.Product.Name,
                        kit = intermediateData.Product.Kit,
                        note = intermediateData.Product.Note,
                        department,
                        certification,
                        assets = assetEntities
                    };
                }
                else
                {
                    var connection = intermediateData.Product.ConnectionId.HasValue
                        ? await _context.Connections
                            .Where(c => c.Id == intermediateData.Product.ConnectionId)
                            .Select(c => new
                            {
                                id = c.Id.ToString(),
                                name = c.Name,
                                platform = new { key = c.PlatformName.ToLower(), label = c.PlatformName, type = "database" }
                            })
                            .FirstOrDefaultAsync()
                        : null;

                    RepositoryBase repository = null;
                    if (!string.IsNullOrEmpty(intermediateData.Product.RepositoryId))
                    {
                        repository = await _repositoryService.GetRepositoryLightAsync("Table/" + intermediateData.Product.RepositoryId);
                        if (repository != null) repository.Definitions = null;
                    }

                    string? iconDetail = null;
                    string? colorDetail = null;
                    if (repository is RepositoryTable rtDetail)
                    {
                        iconDetail = rtDetail.Icon;
                        colorDetail = rtDetail.Color;
                    }

                    entity = new
                    {
                        id = intermediateData.Product.Id.ToString(),
                        status = intermediateData.Product.Status,
                        name = intermediateData.Product.Name,
                        kit = intermediateData.Product.Kit,
                        note = intermediateData.Product.Note,
                        department,
                        repository = (object)repository,
                        icon = iconDetail,
                        color = colorDetail,
                        certification,
                        connection = (object)connection
                    };
                }
            }
            else if (intermediateData.SourceFrom == "connection" && intermediateData.Connection != null)
            {
                entity = new
                {
                    id = intermediateData.Connection.Id.ToString(),
                    intermediateData.Connection.Name,
                    intermediateData.Connection.Status,
                    intermediateData.Connection.Note,
                    platform = new
                    {
                        key = intermediateData.Connection.PlatformName.ToLower(),
                        label = intermediateData.Connection.PlatformName,
                        type = "database"
                    }
                };
            }

            else if (intermediateData.SourceFrom == "repository")
            {
                var repository = await _repositoryService.GetRepositoryLightAsync("Table/" + intermediateData.SourceEntity);
                if (repository != null)
                {
                    repository.Definitions = null;
                    repository.Platform = GetPlatformProfile(await TablePlatformKeyAsync(intermediateData.SourceEntity, repository.Platform?.Key));

                    entity = repository;
                }
            }

            var explorerModel = TransformToQueryModel(new
            {
                intermediateData.Id,
                intermediateData.CreatedDate,
                intermediateData.Name,
                intermediateData.Note,
                intermediateData.Pinned,
                intermediateData.Input,
                intermediateData.SourceFrom,
                intermediateData.SourceEntity,
                intermediateData.Engine,
                intermediateData.Semantic, // <--- Pass Semantic
                Entity = entity
            });

            explorerModel.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.Explorer, id.ToString(), User)).ToList();
            explorerModel.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.Explorer, id.ToString(), User)).ToList();

            return Ok(new DocumentApiResponse<ExplorerQueryModel> { Data = explorerModel });
        }


        // POST: /explorer
        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<ExplorerQueryModel>>> Create([FromBody] ExplorerCreateModel payload)
        {
            var entity = new ExplorerDb
            {
                Name = payload.Name,
                Note = payload.Note,
                Pinned = payload.Pinned ?? false,
                Input = payload.Input,
                Engine = string.IsNullOrWhiteSpace(payload.Engine) ? null : payload.Engine,
                SourceFrom = payload.Source.From,
                SourceEntity = payload.Source.Entity.ToString(),
                OwnerId = _currentUser.UserId,
                CompanyId = _currentUser.CompanyId
            };

            // --- SEMANTIC INFERENCE ---
            // Before saving, we run the query via the repositories to get the schema,
            // then match against the Graph to find dimensions and measures.
            entity.Semantic = await _inferenceService.GenerateSemanticsAsync(entity);
            // --------------------------

            _context.Explorers.Add(entity);
            await _context.SaveChangesAsync();

            return await GetById(entity.Id);
        }

        [HttpPut("{id:long}")]
        public async Task<ActionResult<DocumentApiResponse<ExplorerQueryModel>>> Update(long id, [FromBody] ExplorerCreateModel payload)
        {
            var entity = await _context.Explorers.FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == _currentUser.CompanyId);
            if (entity == null)
            {
                return NotFound();
            }

            if (!await _resourceAccess.HasExplorerPermissionAsync(id, "querySave", User))
                return Forbid();

            // Check if the query changed, requiring a re-run of inference
            bool inputChanged = entity.Input != payload.Input;

            entity.Name = payload.Name;
            entity.Note = payload.Note;
            entity.Pinned = payload.Pinned ?? entity.Pinned;
            entity.Input = payload.Input;
            entity.Engine = string.IsNullOrWhiteSpace(payload.Engine) ? null : payload.Engine;
            entity.SourceFrom = payload.Source.From;
            entity.SourceEntity = payload.Source.Entity.ToString();

            // --- SEMANTIC INFERENCE ---
            // Update semantic layer if the query changed OR if it was never generated
            if (inputChanged || entity.Semantic == null)
            {
                entity.Semantic = await _inferenceService.GenerateSemanticsAsync(entity);
            }
            // --------------------------

            await _context.SaveChangesAsync();

            return await GetById(id);
        }

        /// <summary>The grid's steps saved with the query (null when none).</summary>
        [HttpGet("{id:long}/grid")]
        public async Task<IActionResult> GetGrid(long id)
        {
            var grid = await _context.Explorers.Where(e => e.Id == id && e.CompanyId == _currentUser.CompanyId).Select(e => new { e.Id, e.Grid }).FirstOrDefaultAsync();
            if (grid == null) return NotFound();
            if (!await _resourceAccess.HasExplorerPermissionAsync(id, "queriesList", User)) return Forbid();
            return Content(grid.Grid ?? "null", "application/json");
        }

        /// <summary>Saves the grid's steps with the query (autosave from Explorer; the query itself is unchanged).</summary>
        [HttpPut("{id:long}/grid")]
        public async Task<IActionResult> SaveGrid(long id, [FromBody] System.Text.Json.JsonElement grid)
        {
            var entity = await _context.Explorers.FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == _currentUser.CompanyId);
            if (entity == null) return NotFound();
            if (!await _resourceAccess.HasExplorerPermissionAsync(id, "querySave", User)) return Forbid();
            var json = grid.ValueKind is System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined ? null : grid.GetRawText();
            if (json?.Length > 4_000_000) return BadRequest(new { message = "The grid's steps are too large to save (over 4 MB)." });
            entity.Grid = json;
            await _context.SaveChangesAsync();
            return NoContent();
        }

        // DELETE: /explorer
        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] ExplorerDeleteModel payload)
        {
            if (payload?.Queries == null || !payload.Queries.Any())
            {
                return BadRequest("A list of query IDs must be provided.");
            }

            var idsToDelete = payload.Queries
                .Select(idStr => long.TryParse(idStr, out var parsedId) ? parsedId : (long?)null)
                .Where(id => id.HasValue).Select(id => id.Value).ToList();

            if (!idsToDelete.Any())
            {
                return BadRequest("No valid query IDs were provided.");
            }

            idsToDelete = idsToDelete.Distinct().ToList();

            var entities = await _context.Explorers
                .Where(e => idsToDelete.Contains(e.Id) && e.CompanyId == _currentUser.CompanyId)
                .ToListAsync();

            // Per query: the owner or someone with the querySave permission (the same check Update uses) may delete.
            // Ids that don't exist, belong to another company, or aren't permitted are all reported as failed alike.
            var allowed = new List<ExplorerDb>();
            foreach (var entity in entities)
            {
                if (await _resourceAccess.HasExplorerPermissionAsync(entity.Id, "querySave", User))
                    allowed.Add(entity);
            }

            var deleted = allowed.Select(e => e.Id).ToList();
            var failed = idsToDelete.Except(deleted).ToList();

            // the ids are in the body: name each query on an agent's audit trail, before it is gone (missing or refused = failed)
            foreach (var id in idsToDelete.Distinct())
            {
                var found = entities.FirstOrDefault(e => e.Id == id);
                AgentActionScope.Current?.Target(id.ToString(), found?.Name, deleted.Contains(id) ? null : "failed");
            }

            if (allowed.Count == 0) return Forbid();

            _context.Explorers.RemoveRange(allowed);
            await _context.SaveChangesAsync();

            // An agent's action already leaves one named row per query (above); an event here would replace those rows.
            if (_accessLog != null && AgentActionScope.Current == null)
            {
                foreach (var id in deleted)
                    await _accessLog.WriteAsync(_currentUser.CompanyId, "explorer", id.ToString(), _currentUser.UserId,
                        "explorer.delete", true, "owner_or_permission", collapse: false);
            }

            if (failed.Count == 0) return NoContent();
            return Ok(new { deleted, failed });
        }

        [HttpPost("generate")]
        public async Task<ActionResult<DocumentApiResponse<ExplorerUpsertGenerateModel>>> Generate([FromBody] ExplorerUpsertGenerateModel payload)
        {
            // Auto fills both fields. A placeholder name ("Untitled 1") is no name: the AI names the query from its SQL
            // and writes the note for that name (it used to keep "Untitled 1" and even describe it in the note)
            var placeholder = string.IsNullOrWhiteSpace(payload.Name)
                || System.Text.RegularExpressions.Regex.IsMatch(payload.Name.Trim(), @"^(untitled|new query|query)(\s*\d+)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (placeholder && !string.IsNullOrWhiteSpace(payload.Input))
            {
                try
                {
                    var prompt = new System.Text.StringBuilder()
                        .AppendLine("You are a helpful data analyst writing for a shared workspace.")
                        .AppendLine("Name this saved SQL query and describe it. Reply with JSON only: {\"name\": \"...\", \"note\": \"...\"}.")
                        .AppendLine("name: 3-8 words in Title Case saying what the query returns (e.g. \"Patients by Diagnosis\"), no quotes or trailing period.")
                        .AppendLine("note: 1-2 sentences on the business question it answers. Do not mention the query's name.")
                        .AppendLine($"Data source: {payload.Source?.From} {payload.Source?.Entity}")
                        .AppendLine("SQL:").AppendLine("```sql").AppendLine(payload.Input).AppendLine("```")
                        .ToString();
                    var raw = (await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
                    {
                        ComponentId = "explorer-description-generator",
                        ComponentName = "Explorer Description Generator",
                        TierKey = "tier2",
                    }))?.Trim() ?? "";
                    var json = System.Text.RegularExpressions.Regex.Match(raw, @"\{[\s\S]*\}").Value;
                    if (json.Length > 0)
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString()))
                        {
                            var name = n.GetString()!.Trim().Trim('"', '.').Trim();
                            payload.Name = name.Length > 120 ? name[..120] : name;
                        }
                        if (string.IsNullOrEmpty(payload.Note) && doc.RootElement.TryGetProperty("note", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String)
                            payload.Note = t.GetString()?.Trim();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // fall through to the note-only path below (the name stays as typed)
                    _ = ex;
                }
            }

            // 1. Generate the note using the AI service if it is missing
            if (string.IsNullOrEmpty(payload.Note))
            {
                payload.Note = await _openAIService.GenerateExplorerDescriptionAsync(payload);
            }

            // 2. Return the object with the AI-generated note directly to the UI
            return Ok(new DocumentApiResponse<ExplorerUpsertGenerateModel> { Data = payload });
        }

        [HttpGet("{id:long}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListExplorerGrants(long id)
        {
            try
            {
                return Ok(await _grantService.ListAsync(ResourceGrantKinds.Explorer, id.ToString(), User));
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

        [HttpPost("{id:long}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateExplorerGrant(long id, [FromBody] ResourceGrantWritePayload payload)
        {
            try
            {
                var created = await _grantService.CreateAsync(ResourceGrantKinds.Explorer, id.ToString(), payload, User);
                return CreatedAtAction(nameof(ListExplorerGrants), new { id }, created);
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

        [HttpPut("{id:long}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateExplorerGrant(long id, Guid grantId, [FromBody] ResourceGrantWritePayload payload)
        {
            try
            {
                var u = await _grantService.UpdateAsync(ResourceGrantKinds.Explorer, id.ToString(), grantId, payload, User);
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

        [HttpDelete("{id:long}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteExplorerGrant(long id, Guid grantId)
        {
            try
            {
                var ok = await _grantService.DeleteAsync(ResourceGrantKinds.Explorer, id.ToString(), grantId, User);
                return ok ? NoContent() : NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
        }

        // ==================
        // PRIVATE HELPER
        // ==================

        /// <summary>
        /// A table's platform (snowflake, databricks, …): the table record doesn't carry it, so it comes from the table's
        /// database connection. Remembered per connection for the request (a list of queries shares a few connections).
        /// </summary>
        private readonly Dictionary<string, string> _platformByConnection = new();
        private async Task<string> TablePlatformKeyAsync(string? tableKey, string? known)
        {
            if (!string.IsNullOrWhiteSpace(known) || string.IsNullOrWhiteSpace(tableKey)) return known ?? "";
            try
            {
                var db = await _arangoService.GetDatabaseByTableIdAsync("Table/" + tableKey);
                if (db?.ConnectionId == null) return "";
                if (_platformByConnection.TryGetValue(db.ConnectionId, out var hit)) return hit;
                var platform = long.TryParse(db.ConnectionId, out var cid)
                    ? (await _context.Connections.AsNoTracking().Where(c => c.Id == cid).Select(c => c.PlatformName).FirstOrDefaultAsync())?.ToLowerInvariant() ?? ""
                    : "";
                return _platformByConnection[db.ConnectionId] = platform;
            }
            catch { return ""; }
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

        /// <summary>
        /// Transforms the raw, anonymous data type from an EF Core query into the final ExplorerQueryModel DTO.
        /// This is where in-memory operations like JSON deserialization occur.
        /// </summary>
        /// <param name="data">The anonymous data object fetched from the database.</param>
        /// <returns>A fully constructed ExplorerQueryModel.</returns>
        private ExplorerQueryModel TransformToQueryModel(dynamic data)
        {
            object finalEntity = null;

            if (data.Entity != null)
            {
                if (data.SourceFrom == "product" || data.SourceFrom == "repository")
                {
                    // Entity is already fully hydrated by the caller (GetById builds it completely)
                    finalEntity = data.Entity;
                }
                else
                {
                    finalEntity = data.Entity;
                }
            }

            // Extract the Semantic Data safely
            ExplorerSemanticData semanticData = null;
            try
            {
                // 'data' is dynamic; direct access to the Semantic property (POCO from DB)
                semanticData = data.Semantic;
            }
            catch { /* Ignore if property is missing */ }

        return new ExplorerQueryModel
        {
            Id = data.Id.ToString(),
            Created = data.CreatedDate,
            Name = data.Name,
            Note = data.Note,
            Pinned = data.Pinned,
            Input = data.Input,
            Engine = (string?)data.Engine,
            Semantic = semanticData,
            Source = new ExplorerSourceModel
            {
                From = data.SourceFrom,
                Entity = finalEntity
            }
        };
        }

    }
}