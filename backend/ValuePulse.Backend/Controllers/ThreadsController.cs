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
using ValuePulse.Backend.API.Services.ResourceGrants;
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

        private readonly AccessEventLog? _audit;

        public ThreadsController(ArangoGraphService graphService, AppDbContext context, ILogger<ThreadsController> logger, ICurrentUserContext currentUser, AccessEventLog? audit = null)
        {
            _audit = audit;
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
        public async Task<ActionResult<CollectionApiResponse<ThreadLight>>> List([FromQuery] Query? query, [FromQuery] bool mine = false, [FromQuery] bool shared = false, [FromQuery] bool pinned = false, [FromQuery] bool? work = null)
        {
            // work: true = Work threads (PulseIQ made a file), false = chats only, omitted = both
            // mine: the PulseIQ sidebar (the signed-in user's own chats, most recent activity first); shared: chats shared with them
            long? ownerId = mine ? _currentUser.UserId : null;
            long? sharedWith = shared ? _currentUser.UserId : null;
            // everyone's threads: the admin list (Operations › Threads permission)
            if (!mine && !shared && !JwtScopeClaims.HasScope(User, "threads", "threadsList")) ownerId = _currentUser.UserId;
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
            var totalCount = await _graphService.CountThreadsAsync(_currentUser.CompanyId, search, ownerId, sharedWith, work);
            var pageDtos = await _graphService.GetThreadsPagedAsync(skip, limit, _currentUser.CompanyId, search, effectiveSort, descending, ownerId, sharedWith, pinned, work);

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
                    Updated = threadDto.Updated ?? threadDto.Created,
                    Shared = threadDto.Shared,
                    Pinned = threadDto.Pinned,
                    Counts = new Models.API.Threads.Counts
                    {
                        Conversations = convCount,
                        Prompts = promptCount,
                        Answers = answerCount
                    },
                    Owner = ownerDb != null ? MapUserDbToLight(ownerDb) : null,
                    Work = threadDto.IsWork
                        ? new ThreadWork { Kind = threadDto.WorkKind, ProductId = threadDto.WorkProductId, Product = string.IsNullOrWhiteSpace(threadDto.WorkProduct) ? null : threadDto.WorkProduct }
                        : null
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
            // the owner, people it was shared with, anyone in the company when shared by link, and thread admins
            if (threadVertex.CompanyId != _currentUser.CompanyId)
                return Forbid();
            if (!threadVertex.CanView(_currentUser.UserId, _currentUser.CompanyId) && !JwtScopeClaims.HasScope(User, "threads", "threadsList"))
                return StatusCode(403, new { message = threadVertex.LinkShared && !threadVertex.LinkActive
                    ? "This link has expired. Ask the owner to share the chat again."
                    : "This chat wasn't shared with you. Ask its owner to share it." });
            // the owner sees who opened what they shared
            if (threadVertex.OwnerId != _currentUser.UserId && threadVertex.CanView(_currentUser.UserId, _currentUser.CompanyId))
            {
                try
                {
                    threadVertex.Views ??= new List<ThreadView>();
                    var v = threadVertex.Views.FirstOrDefault(x => x.UserId == _currentUser.UserId);
                    if (v == null) threadVertex.Views.Add(new ThreadView { UserId = _currentUser.UserId, At = DateTime.UtcNow, Count = 1 });
                    else { v.At = DateTime.UtcNow; v.Count++; }
                    await _graphService.UpdateVertexAsync("Threads", id, threadVertex);
                }
                catch { /* a view that isn't recorded never blocks reading */ }
            }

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
                        // answers name their thread, as when first given, so feedback on a reopened chat stays linked to it
                        conv.ThreadId = threadVertex.Key;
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
                Conversations = mappedConversations,
                Mine = threadVertex.OwnerId == _currentUser.UserId,
                LinkShared = threadVertex.LinkShared,
                SharedCount = threadVertex.SharedWith?.Count ?? 0,
            };

            return Ok(new DocumentApiResponse<Thread>
            {
                Meta = new MetaDocument(),
                Data = fullThread
            });
        }

        /// <summary>Who a thread is shared with (its owner only).</summary>
        [HttpGet("{id}/share")]
        public async Task<IActionResult> GetShare(string id)
        {
            var thread = await _graphService.GetThreadByIdAsync(id);
            if (thread == null) return NotFound();
            if (thread.CompanyId != _currentUser.CompanyId || thread.OwnerId != _currentUser.UserId) return Forbid();
            var ids = thread.SharedWith ?? new List<long>();
            var views = thread.Views ?? new List<ThreadView>();
            var all = ids.Concat(views.Select(v => v.UserId)).Append(thread.OwnerId).Distinct().ToList();
            var users = await _context.Users.AsNoTracking().Where(u => all.Contains(u.Id)).ToListAsync();
            object Person(long uid)
            {
                var u = users.FirstOrDefault(x => x.Id == uid);
                var v = views.FirstOrDefault(x => x.UserId == uid);
                return new
                {
                    id = uid, name = u?.Name ?? "Someone", email = u?.Email,
                    image = !string.IsNullOrEmpty(u?.Image) ? _azureBlob.GetBlobUrl(u.Image, ContainerNames.maincontainer) : null,
                    viewedAt = v?.At, views = v?.Count ?? 0,
                };
            }
            return Ok(new
            {
                link = thread.LinkShared,
                linkExpires = thread.LinkExpires,
                linkActive = thread.LinkActive,
                owner = Person(thread.OwnerId),
                people = ids.Select(Person).ToList(),
                // people who opened it through the link (not added by name)
                viaLink = views.Where(v => !ids.Contains(v.UserId)).OrderByDescending(v => v.At).Select(v => Person(v.UserId)).ToList(),
                questions = thread.Conversations?.Count(c => c.Type == "prompt") ?? 0,
            });
        }

        /// <summary>Shares a thread (view only) with people in the company, and/or with anyone in the company who has the link.</summary>
        [HttpPut("{id}/share")]
        public async Task<IActionResult> SetShare(string id, [FromBody] ThreadShare body)
        {
            var thread = await _graphService.GetThreadByIdAsync(id);
            if (thread == null) return NotFound();
            if (thread.CompanyId != _currentUser.CompanyId || thread.OwnerId != _currentUser.UserId) return Forbid();
            var wanted = (body?.People ?? new List<long>()).Where(u => u != _currentUser.UserId).Distinct().ToList();
            // only people of the same company
            var valid = await _context.Users.AsNoTracking().Where(u => wanted.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId).Select(u => u.Id).ToListAsync();
            thread.SharedWith = valid;
            thread.LinkShared = body?.Link ?? false;
            // a link that expires: 1-90 days from now; 0 or null = never
            if (body?.LinkDays is int days && days > 0) thread.LinkExpires = DateTime.UtcNow.AddDays(Math.Min(days, 90));
            else if (body?.LinkDays != null) thread.LinkExpires = null;
            await _graphService.UpdateVertexAsync("Threads", id, thread);
            return Ok(new { link = thread.LinkShared, people = valid.Count });
        }

        private const int MaxNoteLength = 4000;

        /// <summary>Renames, describes or pins a thread (its owner only). Omitted fields stay as they are.</summary>
        [HttpPatch("{id}")]
        public async Task<IActionResult> Rename(string id, [FromBody] ThreadRename body)
        {
            var name = body?.Name?.Trim();
            var note = body?.Note?.Trim(); // "" clears the description
            if (name?.Length == 0 || (name == null && note == null && body?.Pinned == null))
                return BadRequest(new { message = "A name is required." });
            if (note?.Length > MaxNoteLength)
                return BadRequest(new { message = $"The description can have at most {MaxNoteLength} characters." });
            var thread = await _graphService.GetThreadByIdAsync(id);
            if (thread == null) return NotFound();
            if (thread.CompanyId != _currentUser.CompanyId || thread.OwnerId != _currentUser.UserId) return Forbid();
            if (name != null) thread.Name = name.Length > 120 ? name[..120] : name;
            if (note != null) thread.Note = note;
            if (body?.Pinned is bool pin) thread.Pinned = pin;
            await _graphService.UpdateVertexAsync("Threads", id, thread);
            return NoContent();
        }

        /// <summary>Deletes a thread (its owner only).</summary>
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(string id)
        {
            const string action = "threads.Delete";
            var thread = await _graphService.GetThreadByIdAsync(id);
            var mine = thread != null && thread.CompanyId == _currentUser.CompanyId && thread.OwnerId == _currentUser.UserId;
            if (!mine)
            {
                await RecordDeleteAsync(new[] { id }, action, "denied");
                return thread == null ? NotFound() : Forbid();
            }
            try { await _graphService.DeleteDocumentAsync("Threads", id); }
            catch
            {
                await RecordDeleteAsync(new[] { id }, action, "failed");
                throw;
            }
            await RecordDeleteAsync(new[] { id }, action, "delete");
            return NoContent();
        }

        /// <summary>
        /// Deletes several threads (their owner only). Every id is checked before anything is removed: one unknown or
        /// foreign thread and nothing is deleted.
        /// </summary>
        [HttpDelete]
        public async Task<IActionResult> DeleteMany([FromBody] ThreadDelete body)
        {
            var ids = body?.Threads?.Distinct().ToList();
            if (ids == null || ids.Count == 0 || ids.Any(string.IsNullOrWhiteSpace))
                return BadRequest(new { message = "Choose at least one thread." });
            // the agent audit names each thread; ids only, a title can repeat the question. A refusal marks each one.
            foreach (var id in ids) AgentActionScope.Current?.Target(id, null);
            const string action = "threads.DeleteMany";
            foreach (var id in ids)
            {
                var thread = await _graphService.GetThreadByIdAsync(id);
                if (thread == null || thread.CompanyId != _currentUser.CompanyId || thread.OwnerId != _currentUser.UserId)
                {
                    // nothing is deleted, so every chosen thread was refused
                    await RecordDeleteAsync(ids, action, "denied");
                    return thread == null ? NotFound() : Forbid();
                }
            }
            try { await _graphService.DeleteDocumentsAsync("Threads", ids); }
            catch
            {
                await RecordDeleteAsync(ids, action, "failed");
                throw;
            }
            await RecordDeleteAsync(ids, action, "delete");
            return NoContent();
        }

        /// <summary>
        /// A person's delete in the audit log: one row per thread, ids only (a title can repeat the question).
        /// <paramref name="outcome"/> is "delete" (allowed), "denied" or "failed". An agent's delete is left to the
        /// agent audit, which already writes one row per thread. Never changes how the delete itself ends.
        /// </summary>
        private async Task RecordDeleteAsync(IReadOnlyCollection<string> ids, string action, string outcome)
        {
            if (_audit == null || AgentActionScope.Current != null) return;
            try
            {
                foreach (var id in ids)
                    await _audit.WriteAsync(_currentUser.CompanyId, "pulseiq", id, _currentUser.UserId, action, outcome == "delete", outcome, collapse: false);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not record {Action} in the audit log", action); }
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
        public DateTime Updated { get; set; }
        public bool Shared { get; set; }
        public bool Pinned { get; set; }
        public UserLight Owner { get; set; }
        /// <summary>Work threads: the file PulseIQ made (kind) and the data product it came from (the sidebar folder).</summary>
        public ThreadWork? Work { get; set; }
    }

    public class ThreadWork
    {
        public string? Kind { get; set; }
        public string? ProductId { get; set; }
        public string? Product { get; set; }
    }

    public class ThreadShare
    {
        public bool Link { get; set; }
        public List<long>? People { get; set; }
        /// <summary>link lifetime in days (0 = never expires; omitted = unchanged)</summary>
        public int? LinkDays { get; set; }
    }

    public class ThreadRename
    {
        /// <summary>optional: a pin-only update has no name</summary>
        public string? Name { get; set; }
        /// <summary>the description; omitted = unchanged</summary>
        public string? Note { get; set; }
        public bool? Pinned { get; set; }
    }

    public class ThreadDelete
    {
        public List<string>? Threads { get; set; }
    }

    #endregion
}