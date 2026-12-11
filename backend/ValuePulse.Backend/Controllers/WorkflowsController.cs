using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.API.Workflow;
using ValuePulse.Backend.Repository.Graph;
using System.Collections.Generic;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers
{
    [Route("workflows")]
    [ApiController]
    public class WorkflowsController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoService;
        private readonly RepositoryService _repositoryService;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IResourceAccessEvaluator _resourceAccess;
        private readonly IEffectivePermissionsService _effectivePermissions;
        private readonly DataAccessRequests _dataAccess;

        public WorkflowsController(ArangoGraphService arangoService, AppDbContext context, RepositoryService repositoryService, ICurrentUserContext currentUser, IResourceGrantService grantService, IResourceGrantEmbedService grantEmbed, IResourceAccessEvaluator resourceAccess, IEffectivePermissionsService effectivePermissions, DataAccessRequests dataAccess)
        {
            _dataAccess = dataAccess;
            _arangoService = arangoService;
            _context = context;
            _repositoryService = repositoryService;
            _currentUser = currentUser;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _resourceAccess = resourceAccess;
            _effectivePermissions = effectivePermissions;
        }

        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<WorkflowLight>>> List([FromQuery] Query? query, [FromQuery(Name = "")] WorkflowFilter? filter)
        {
            // 1. Base Query with all required Includes for Mappers
            IQueryable<WorkflowDB> dbQuery = _context.Workflows
                .Include(w => w.Owner).ThenInclude(u => u.Role)
                .Include(w => w.Product).ThenInclude(p => p.Connection)
                .Include(w => w.Product).ThenInclude(p => p.Company)
                .Where(w => w.CompanyId == _currentUser.CompanyId)
                .AsQueryable();
            // access requests carry people's reasons: only their requester and approvers see them

            // 2. Global Search (on Initiative)
            if (!string.IsNullOrEmpty(query?.Search))
            {
                dbQuery = dbQuery.Where(w => w.Initiative.ToLower().Contains(query.Search.ToLower()));
            }

            // 3. Multi-Value Filtering
            if (filter?.Status?.Any() == true)
            {
                var statusList = filter.Status.Select(s => s.ToLower()).ToList();
                dbQuery = dbQuery.Where(w => statusList.Contains(w.Status.ToLower()));
            }

            var productIds = filter?.Product ?? filter?.ProductId;
            if (productIds?.Any() == true)
            {
                dbQuery = dbQuery.Where(w => productIds.Contains(w.ProductId));
            }

            var ownerIds = filter?.Owner ?? filter?.OwnerId;
            if (ownerIds?.Any() == true)
            {
                dbQuery = dbQuery.Where(w => ownerIds.Contains(w.OwnerId));
            }

            // 4. Dynamic Sorting
            if (!string.IsNullOrEmpty(query?.Sort))
            {
                var sortField = query.Sort.ToLower();
                var isDesc = query.Order?.ToLower() == "descending";

                // Map API sort keys to DB paths
                dbQuery = sortField switch
                {
                    "initiative" => isDesc ? dbQuery.OrderByDescending(w => w.Initiative) : dbQuery.OrderBy(w => w.Initiative),
                    "created" => isDesc ? dbQuery.OrderByDescending(w => w.CreatedDate) : dbQuery.OrderBy(w => w.CreatedDate),
                    "status" => isDesc ? dbQuery.OrderByDescending(w => w.Status) : dbQuery.OrderBy(w => w.Status),
                    "product" => isDesc ? dbQuery.OrderByDescending(w => w.Product.Name) : dbQuery.OrderBy(w => w.Product.Name),
                    "applicant" => isDesc ? dbQuery.OrderByDescending(w => w.Owner.Name) : dbQuery.OrderBy(w => w.Owner.Name),
                    _ => dbQuery.OrderByDescending(w => w.CreatedDate) // Default
                };
            }
            else
            {
                dbQuery = dbQuery.OrderByDescending(w => w.CreatedDate);
            }

            // 5. Pagination
            var totalCount = await dbQuery.CountAsync();
            var skip = query?.Skip ?? 0;
            var limit = query?.Limit ?? 10;

            var workflowDbList = await dbQuery.Skip(skip).Take(limit).ToListAsync();

            // 6. Mapping
            var mappingTasks = workflowDbList.Select(w => MapWorkflowDbToLight(w));
            var workflowLightList = await Task.WhenAll(mappingTasks);
            // others' access requests only for those who can decide them (their product's owner, or an access approver)
            var visible = await _dataAccess.VisibleAsync(User, workflowDbList.Where(w => w.Type == "access").ToList(), HttpContext.RequestAborted);
            workflowLightList = workflowLightList.Where(w => !workflowDbList.Any(d => d.Type == "access" && d.Id.ToString() == w.Id && !visible.Contains(d.Id))).ToArray();

            var workflowPerms = await _effectivePermissions.GetEffectiveForManyAsync(
                ResourceGrantKinds.Workflow, workflowLightList.Select(w => w.Id).ToList(), User);
            foreach (var light in workflowLightList)
            {
                if (workflowPerms.TryGetValue(light.Id, out var perms))
                    light.Permissions = perms.ToList();
            }

            return Ok(new CollectionApiResponse<WorkflowLight>
            {
                Meta = new MetaCollection { Total = totalCount, Limit = limit, Skip = skip },
                Data = workflowLightList.ToList()
            });
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<DocumentApiResponse<WorkflowFull>>> Get(long id)
        {
            var workflowDb = await _context.Workflows
                .Include(w => w.Owner).ThenInclude(u => u.Role) 
                .Include(w => w.Product).ThenInclude(p => p.Connection)
                .Include(w => w.Product).ThenInclude(p => p.Company) 
                .FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == _currentUser.CompanyId);

            if (workflowDb == null) return NotFound();

            if (!await _resourceAccess.HasWorkflowPermissionAsync(id, "workflowDetailsRead", User))
                return Forbid();

            var workflowFull = await MapWorkflowDbToFull(workflowDb);
            workflowFull.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.Workflow, id.ToString(), User)).ToList();
            workflowFull.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.Workflow, id.ToString(), User)).ToList();

            return Ok(new DocumentApiResponse<object> { Meta = new MetaDocument(), Data = workflowFull });
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<WorkflowFull>>> Create([FromBody] WorkflowCreatePayload payload)
        {
            var workflowDb = new WorkflowDB
            {
                Status = "pending",
                ProductId = Convert.ToInt64(payload.Product),
                Initiative = payload.Initiative,
                Justification = payload.Justification,
                Efficacy = payload.Efficacy,
                OwnerId = _currentUser.UserId,
                CompanyId = _currentUser.CompanyId,
                Roi = payload.Roi,       // Uses the NotMapped helper
                Saving = payload.Saving, // Uses the NotMapped helper
                Escalated = 0
            };

            _context.Workflows.Add(workflowDb);
            await _context.SaveChangesAsync();

            // Re-fetch with all includes to ensure Mapper has data for Department and Connection
            var createdWorkflowDb = await _context.Workflows
                .Include(w => w.Owner)
                .Include(w => w.Product).ThenInclude(p => p.Company) 
                .Include(w => w.Product).ThenInclude(p => p.Connection)
                .FirstAsync(w => w.Id == workflowDb.Id);

            var responseData = await MapWorkflowDbToFull(createdWorkflowDb);

            return CreatedAtAction(nameof(Get), new { id = workflowDb.Id }, new DocumentApiResponse<object> { Data = responseData });
        }

        [HttpPut("{id}/approve")]
        public async Task<IActionResult> Approve(long id, [FromBody] WorkflowApprovalPayload payload)
        {
            var workflowDb = await _context.Workflows.FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == _currentUser.CompanyId);
            if (workflowDb == null) return NotFound();
            // an access request: approving it gives the access (the same path as Access › Access requests)
            if (workflowDb.Type == "access")
                try { await _dataAccess.ApproveAsync(User, id, payload.Expiry, payload.Note, HttpContext.RequestAborted); return NoContent(); }
                catch (DataAccessException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
            if (!await _resourceAccess.HasWorkflowPermissionAsync(id, "workflowApprove", User))
                return Forbid();
            if (workflowDb.Status != "pending") return BadRequest("Workflow is not in a pending state.");

            var actor = await _context.Users.AsNoTracking().FirstAsync(u => u.Id == _currentUser.UserId);

            workflowDb.Status = "approved";
            workflowDb.Approval = new WorkflowApprovalOperation
            {
                Created = DateTime.UtcNow,
                Note = payload.Note,
                Expiry = payload.Expiry,
                Owner = new UserLight { Id = actor.Id.ToString(), Name = actor.Name }
            };

            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpPut("{id}/reject")]
        public async Task<IActionResult> Reject(long id, [FromBody] WorkflowRejectionPayload payload)
        {
            var workflowDb = await _context.Workflows.FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == _currentUser.CompanyId);
            if (workflowDb == null) return NotFound();
            if (workflowDb.Type == "access")
                try { await _dataAccess.RejectAsync(User, id, payload.Note, HttpContext.RequestAborted); return NoContent(); }
                catch (DataAccessException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
            if (!await _resourceAccess.HasWorkflowPermissionAsync(id, "workflowReject", User))
                return Forbid();
            if (workflowDb.Status != "pending") return BadRequest("Workflow is not in a pending state.");

            var actor = await _context.Users.AsNoTracking().FirstAsync(u => u.Id == _currentUser.UserId);

            workflowDb.Status = "rejected";
            workflowDb.Rejection = new WorkflowOperation
            {
                Created = DateTime.UtcNow,
                Note = payload.Note,
                Owner = new UserLight { Id = actor.Id.ToString(), Name = actor.Name }
            };

            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] WorkflowDeletePayload payload)
        {
            var workflowIds = payload.Workflows.Select(w => Convert.ToInt64(w)).ToList();
            var workflowsToDelete = await _context.Workflows.Where(w => workflowIds.Contains(w.Id) && w.CompanyId == _currentUser.CompanyId).ToListAsync();

            if (workflowsToDelete.Count != workflowIds.Count)
            {
                return NotFound("One or more workflows could not be found.");
            }

            _context.Workflows.RemoveRange(workflowsToDelete);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        private async Task<WorkflowLight> MapWorkflowDbToLight(WorkflowDB workflow)
        {
            // Resolve Product Department from Company collection
            var productDept = workflow.Product.Company?.Departments?
                .FirstOrDefault(d => d.Id.ToString() == workflow.Product.Department);

            RepositoryBase repository = null;
            if (string.Equals(workflow.Product.Kit, "asset", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(workflow.Product.RepositoryId))
            {
                repository = await _repositoryService.GetRepositoryLightAsync("Table/" + workflow.Product.RepositoryId);
                if (repository != null) repository.Definitions = null;
            }

            var productLight = new ProductAssetLight
            {
                Id = workflow.Product.Id.ToString(),
                Status = workflow.Product.Status,
                Name = workflow.Product.Name,
                Kit = workflow.Product.Kit,
                Note = workflow.Product.Note,
                Department = productDept,
                Certification = workflow.Product.Certification ?? new Certification { Status = "pending" },
                Connection = workflow.Product.Connection != null ? new ConnectionLight
                {
                    Id = workflow.Product.Connection.Id,
                    Name = workflow.Product.Connection.Name,
                    Platform = GetPlatformProfile(workflow.Product.Connection.PlatformName)
                } : null,
                Repository = repository
            };
            ProductLightMappingHelper.ApplyTableVisuals(productLight, repository);

            return new WorkflowLight
            {
                Type = workflow.Type ?? "product",
                AccessLevel = workflow.AccessLevel,
                RequestedDays = workflow.RequestedDays,
                GrantId = workflow.GrantId,
                Id = workflow.Id.ToString(),
                Status = workflow.Status,
                Created = DateTime.SpecifyKind(workflow.CreatedDate, DateTimeKind.Utc),
                Expected = "roi", // Literal as per JSON sample
                Initiative = workflow.Initiative,
                Justification = workflow.Justification,
                // ROI in Light view is the descriptive string (Mapping to Efficacy or a summary)
                Roi = workflow.Efficacy ?? $"ROI estimated for {workflow.Initiative}",
                Efficacy = workflow.Efficacy,
                Escalated = workflow.Escalated,
                Owner = new UserLight
                {
                    Id = workflow.Owner.Id.ToString(),
                    Name = workflow.Owner.Name,
                    Email = workflow.Owner.Email,
                    Status = workflow.Owner.Status,
                    Role = workflow.Owner.Role != null ? new RoleLight { Id = workflow.Owner.Role.Id.ToString(), Name = workflow.Owner.Role.Name } : null,
                    //Department = workflow.Owner.Department
                },
                Product = productLight
            };
        }

        private async Task<WorkflowFull> MapWorkflowDbToFull(WorkflowDB workflow)
        {
            var light = await MapWorkflowDbToLight(workflow);
            return new WorkflowFull
            {
                Id = light.Id,
                Status = light.Status,
                Created = light.Created,
                Expected = light.Expected,
                Initiative = light.Initiative,
                Justification = light.Justification,
                Efficacy = light.Efficacy,
                Escalated = light.Escalated,
                Owner = light.Owner,
                Product = light.Product,
                Type = light.Type,
                AccessLevel = light.AccessLevel,
                RequestedDays = light.RequestedDays,
                GrantId = light.GrantId,
                // In Full view, ROI and Saving are structured objects
                Roi = workflow.Roi,
                Saving = workflow.Saving,
                Approval = workflow.Approval,
                Rejection = workflow.Rejection
            };
        }

        private UserLight MapUserToDetailedLight(UserDB user)
        {
            if (user == null) return null;
            return new UserLight
            {
                Id = user.Id.ToString(),
                Name = user.Name,
                Email = user.Email,
                Status = user.Status,
                Role = user.Role != null ? new RoleLight { Id = user.Role.Id.ToString(), Name = user.Role.Name } : null,
                //Department = user.Department // Resolved via Include(w => w.Owner).ThenInclude(u => u.Department)
            };
        }

        private async Task<ProductBaseLight> MapProductDbToDetailedLight(ProductDB product)
        {
            if (product == null) return null;

            // Resolve Department by matching the string ID against the Company's Department list
            var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
            var certification = product.Certification ?? new Certification { Status = "pending" };

            RepositoryBase repository = null;
            if (!string.IsNullOrEmpty(product.RepositoryId))
            {
                repository = await _repositoryService.GetRepositoryLightAsync("Table/" + product.RepositoryId);
                if (repository != null)
                {
                    repository.Definitions = null;
                }
            }

            var connection = product.Connection != null ? new ConnectionLight
            {
                Id = product.Connection.Id,
                Name = product.Connection.Name,
                Platform = GetPlatformProfile(product.Connection.PlatformName)
            } : null;

            var detailed = new ProductAssetLight
            {
                Id = product.Id.ToString(),
                Name = product.Name,
                Note = product.Note,
                Status = product.Status,
                Kit = product.Kit,
                Certification = certification,
                Department = department,
                Connection = connection,
                Repository = repository
            };
            ProductLightMappingHelper.ApplyTableVisuals(detailed, repository);
            return detailed;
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
        private async Task<ProductBaseLight> MapProductDbToLight(ProductDB product)
        {
            if (product == null) return null;

            var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
            var certification = product.Certification ?? new Certification { Status = "pending" };

            if (product.Kit == "asset")
            {
                 
                RepositoryBase repository = null;
                if (!string.IsNullOrEmpty(product.RepositoryId))
                {
                    repository = await _repositoryService.GetRepositoryLightAsync("Table/" + product.RepositoryId);
                    repository.Definitions = null;
                }

                var wfAssetLight = new ProductAssetLight
                {
                    Id = product.Id.ToString(),
                    Name = product.Name,
                    Note = product.Note,
                    Status = product.Status,
                    Kit = product.Kit,
                    Certification = certification,
                    Department = department,
                    Connection = product.Connection != null ? new ConnectionLight { Id = product.Connection.Id, Name = product.Connection.Name } : null,
                    Repository = repository
                };
                ProductLightMappingHelper.ApplyTableVisuals(wfAssetLight, repository);
                return wfAssetLight;
            }

            List<ProductAssetLight> assetProducts = new List<ProductAssetLight>();
            if (product.Assets?.Any() == true)
            {
                var assetDbList = await _context.Products.Where(p => product.Assets.Contains(p.Id)).ToListAsync();
                var assetMappingTasks = assetDbList.Select(async p => (ProductAssetLight)await MapProductDbToLight(p));
                assetProducts = (await Task.WhenAll(assetMappingTasks)).ToList();
            }

            return new ProductThreeSixtyLight
            {
                Id = product.Id.ToString(),
                Name = product.Name,
                Note = product.Note,
                Status = product.Status,
                Kit = product.Kit,
                Certification = certification,
                Department = department,
                Assets = assetProducts
            };
        }

        [HttpGet("{id:long}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListWorkflowGrants(long id) =>
            await ResourceGrantHttpResponses.List(_grantService, ResourceGrantKinds.Workflow, id.ToString(), User);

        [HttpPost("{id:long}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateWorkflowGrant(long id, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Create(_grantService, ResourceGrantKinds.Workflow, id.ToString(), payload, User, nameof(ListWorkflowGrants), new { id });

        [HttpPut("{id:long}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateWorkflowGrant(long id, Guid grantId, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Update(_grantService, ResourceGrantKinds.Workflow, id.ToString(), grantId, payload, User);

        [HttpDelete("{id:long}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteWorkflowGrant(long id, Guid grantId) =>
            await ResourceGrantHttpResponses.Delete(_grantService, ResourceGrantKinds.Workflow, id.ToString(), grantId, User);
    }
}