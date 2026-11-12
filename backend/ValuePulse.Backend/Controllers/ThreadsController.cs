using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Shared;
using ValuePulse.Backend.API.Services.Auth;
using Thread = ValuePulse.Backend.Models.API.Threads.Thread; // For AzureBlobStorage and ContainerNames

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [Route("threads")]
    public class ThreadsController : ControllerBase
    {
        private readonly ArangoGraphService _graphService;
        private readonly AppDbContext _context;
        private readonly ILogger<ThreadsController> _logger;
        private readonly AzureBlobStorage _azureBlob;
        private readonly ICurrentUserContext _currentUser;

        public ThreadsController(ArangoGraphService graphService, AppDbContext context, ILogger<ThreadsController> logger, ICurrentUserContext currentUser)
        {
            _graphService = graphService;
            _context = context;
            _logger = logger;
            _currentUser = currentUser;
            _azureBlob = new AzureBlobStorage(ContainerNames.maincontainer);
        }

        /// <summary>
        /// Gets a paginated list of conversation threads in a light format.
        /// Filtering, sorting and pagination are pushed down into Arango (server-side).
        /// </summary>
        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<ThreadLight>>> List([FromQuery] Query? query)
        {
            var search = string.IsNullOrWhiteSpace(query?.Search) ? null : query.Search.Trim();
            var sortField = string.IsNullOrWhiteSpace(query?.Sort) ? null : query.Sort;
            // Default sort (no sort field) is Created DESC, matching the products controller default.
            var descending = string.IsNullOrEmpty(sortField) || query?.Order?.ToLower() == "descending";

            // Clamp pagination so the Arango LIMIT (offset, count) is always valid:
            // AQL rejects negative values and LIMIT x, 0 returns no rows.
            const int defaultLimit = 10;
            const int maxLimit = 100;
            var skip = Math.Max(0, query?.Skip ?? 0);
            var limit = query?.Limit ?? defaultLimit;
            if (limit <= 0) limit = defaultLimit;
            if (limit > maxLimit) limit = maxLimit;

            // Effective sort field — service defaults to "created" when null.
            var effectiveSort = string.IsNullOrEmpty(sortField) ? "created" : sortField;

            // 1. Server-side count + paged fetch (Arango)
            var totalCount = await _graphService.CountThreadsAsync(_currentUser.CompanyId, search);
            var pageDtos = await _graphService.GetThreadsPagedAsync(skip, limit, _currentUser.CompanyId, search, effectiveSort, descending);

            var meta = new MetaCollection
            {
                Total = (int)totalCount,
                Limit = limit,
                Skip = skip,
                Search = search,
                Sort = effectiveSort,
                Order = descending ? "descending" : "ascending"
            };

            if (!pageDtos.Any())
            {
                return Ok(new CollectionApiResponse<ThreadLight>
                {
                    Meta = meta,
                    Data = new List<ThreadLight>()
                });
            }

            // 2. HYDRATE OWNER INFORMATION (only for the current page)
            var ownerIds = pageDtos.Select(t => t.OwnerId).Distinct().ToList();
            var ownersDb = await _context.Users
                .Where(u => ownerIds.Contains(u.Id))
                .Include(u => u.Role)
                .Include(u => u.Company)
                .ToDictionaryAsync(u => u.Id);

            // 3. MAP to the final ThreadLight model
            var threadLights = pageDtos.Select(threadDto =>
            {
                ownersDb.TryGetValue(threadDto.OwnerId, out var ownerDb);

                int promptCount = 0;
                int answerCount = 0;
                int convCount = threadDto.ConversationCount;

                // Safely check if the light DTO exposes the Conversations list to calculate counts.
                var convProp = threadDto.GetType().GetProperty("Conversations");
                if (convProp != null && convProp.GetValue(threadDto) is IEnumerable<Conversation> convs)
                {
                    promptCount = convs.Count(c => c.Type == "prompt");
                    answerCount = convs.Count(c => c.Type == "response");
                    convCount = convs.Count();
                }

                return new ThreadLight
                {
                    Id = threadDto.Key,
                    Name = threadDto.Name,
                    Note = threadDto.Note,
                    Created = threadDto.Created,
                    Counts = new Models.API.Threads.Counts
                    {
                        Conversations = convCount,
                        Prompts = promptCount,
                        Answers = answerCount
                    },
                    Owner = ownerDb != null ? MapUserDbToLight(ownerDb) : null
                };
            }).ToList();

            return Ok(new CollectionApiResponse<ThreadLight>
            {
                Meta = meta,
                Data = threadLights
            });
        }

        /// <summary>
        /// Gets the full details of a specific thread, including all conversations.
        /// </summary>
        /// <param name="id">The unique ID (_key) of the thread.</param>
        [HttpGet("{id}")]
        public async Task<ActionResult<DocumentApiResponse<Thread>>> Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return BadRequest("Thread ID is required.");

            // 1. Fetch the specific thread vertex from ArangoDB
            var threadVertex = await _graphService.GetThreadByIdAsync(id);
            if (threadVertex == null) return NotFound();
            if (threadVertex.CompanyId != _currentUser.CompanyId)
                return Forbid();

            // 2. Hydrate Owner Information
            var ownerDb = await _context.Users
                .Include(u => u.Role)
                .Include(u => u.Company)
                .FirstOrDefaultAsync(u => u.Id == threadVertex.OwnerId);

            var ownerLight = ownerDb != null ? MapUserDbToLight(ownerDb) : null;

            // 3. Transform Conversations to correctly match frontend TS Interfaces
            var mappedConversations = new List<Conversation>();
            if (threadVertex.Conversations != null)
            {
                foreach (var conv in threadVertex.Conversations)
                {
                    if (conv.Type == "prompt")
                    {
                        var promptText = conv.Html;
                        var promptId = conv.Id;

                        // If Html is empty but Chunks exist, extract text from the chunks "data" property
                        if (string.IsNullOrEmpty(promptText) && conv.Chunks != null && conv.Chunks.Any())
                        {
                            try
                            {
                                var firstChunk = conv.Chunks.First();
                                var json = System.Text.Json.JsonSerializer.Serialize(firstChunk);
                                using var doc = System.Text.Json.JsonDocument.Parse(json);

                                if (doc.RootElement.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == System.Text.Json.JsonValueKind.String)
                                {
                                    promptText = dataElement.GetString();
                                }
                                if (string.IsNullOrEmpty(promptId) && doc.RootElement.TryGetProperty("id", out var idElement) && idElement.ValueKind == System.Text.Json.JsonValueKind.String)
                                {
                                    promptId = idElement.GetString();
                                }
                            }
                            catch
                            {
                                // Ignore JSON parsing errors and fallback to empty
                            }
                        }

                        mappedConversations.Add(new Conversation
                        {
                            Id = promptId ?? Guid.NewGuid().ToString(),
                            Type = "prompt",
                            Html = promptText ?? "",
                            Shadow = conv.Shadow,
                            Hidden = conv.Hidden,
                            Owner = ownerLight,
                            Created = conv.Created ?? threadVertex.Created,
                            // Ensure chunk arrays and modalities are excluded from JSON output for prompts
                            Modalities = null,
                            Chunks = null
                        });
                    }
                    else
                    {
                        // Add responses without modification
                        mappedConversations.Add(conv);
                    }
                }
            }

            // 4. Map to the full Thread model
            var fullThread = new Thread
            {
                Id = Guid.Parse(threadVertex.Key),
                Name = threadVertex.Name,
                Note = threadVertex.Note,
                Created = threadVertex.Created,
                Owner = ownerLight,
                Company = ownerDb?.Company != null ? new CompanyLight { Id = ownerDb.Company.Id.ToString(), Name = ownerDb.Company.Name } : null,
                Counts = new Models.API.Threads.Counts
                {
                    Conversations = threadVertex.Conversations?.Count ?? 0,
                    Prompts = threadVertex.Conversations?.Count(c => c.Type == "prompt") ?? 0,
                    Answers = threadVertex.Conversations?.Count(c => c.Type == "response") ?? 0
                },
                Conversations = mappedConversations
            };

            return Ok(new DocumentApiResponse<Thread>
            {
                Meta = new MetaDocument(),
                Data = fullThread
            });
        }

        /// <summary>
        /// Private helper to map a UserDB entity to a UserLight DTO.
        /// This logic is mirrored from UsersController to ensure consistency.
        /// </summary>
        private UserLight MapUserDbToLight(UserDB user)
        {
            return new UserLight
            {
                Id = user.Id.ToString(),
                Name = user.Name,
                Email = user.Email,
                Status = user.Status,
                Image = !string.IsNullOrEmpty(user.Image) ? _azureBlob.GetBlobUrl(user.Image, ContainerNames.maincontainer) : null,
                Role = user.Role != null ? new RoleLight { Id = user.Role.Id.ToString(), Name = user.Role.Name } : null,
                Department = user.Company?.Departments?.FirstOrDefault(dep => dep.Id == user.DepartmentId)
            };
        }
    }

    #region Data Transfer Objects for Threads

    /// <summary>
    /// Represents a thread in a list, without the full conversation history.
    /// </summary>
    public class ThreadLight
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Note { get; set; }
        public  Models.API.Threads.Counts Counts { get; set; }
        public DateTime Created { get; set; }
        public UserLight Owner { get; set; }
    }

    #endregion
}