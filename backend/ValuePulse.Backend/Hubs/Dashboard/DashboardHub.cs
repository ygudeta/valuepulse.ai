using Microsoft.AspNetCore.Authorization;
using global::Valuepulse.Backend.Agents.Pipeline;
using global::Valuepulse.Backend.Agents.Session;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.API.Hubs.Dashboard.Valuepulse.Backend.Agents.Pipeline;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.Graph.Semantic;
using Valuepulse.Backend.Agents.Agents.Sql;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;
using Microsoft.EntityFrameworkCore;

namespace ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs
{
    [Authorize]
    public class DashboardHub : Hub
    {
        private readonly DashboardOrchestrator _orchestrator;
        private readonly ISessionManager _sessionManager;
        private readonly ILogger<DashboardHub> _logger;

        // --- PIPELINE TOOLS ---
        private readonly DashboardSqlGenerationTool _sqlGenerationTool;
        private readonly ParallelSqlExecutionTool _parallelExecutionTool;
        private readonly VisualIntelligenceTool _visualIntelligenceTool;
        private readonly VisualizationTool _visualizationTool;
        private readonly ViewHydrationTool _viewHydrationTool;

        // --- NEW AGENTS & SERVICES ---
        private readonly WidgetAgent _widgetAgent;        
        private readonly IAgentResponseMapper _responseMapper;
        private readonly ArangoGraphService _arangoGraphService;
        private readonly IResourceMappingService _resourceMappingService;
        private readonly IntelligentDashChartSelectionTool _chartSelectionTool;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceAccessEvaluator _access;
        private readonly AppDbContext _db;
        private readonly IMemoryService _memory;
        private readonly global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViewService _metricViews;
        private readonly global::ValuePulse.Backend.Connectors.AI.OpenAIService _ai;

        public DashboardHub(
            DashboardOrchestrator orchestrator,
            ISessionManager sessionManager,
            ILogger<DashboardHub> logger,
            DashboardSqlGenerationTool sqlGenerationTool,
            ParallelSqlExecutionTool parallelExecutionTool,
            VisualIntelligenceTool visualIntelligenceTool,
            VisualizationTool visualizationTool,
            ViewHydrationTool viewHydrationTool,
            WidgetAgent widgetAgent,
            ArangoGraphService arangoGraphService,
            IAgentResponseMapper responseMapper,
            IResourceMappingService resourceMappingService,
            IntelligentDashChartSelectionTool chartSelectionTool,
            ICurrentUserContext currentUser,
            IResourceAccessEvaluator access,
            AppDbContext db,
            IMemoryService memory,
            global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViewService metricViews,
            global::ValuePulse.Backend.Connectors.AI.OpenAIService ai)
        {
            _ai = ai;
            _memory = memory;
            _metricViews = metricViews;
            _db = db;
            _currentUser = currentUser;
            _access = access;
            _orchestrator = orchestrator;
            _sessionManager = sessionManager;
            _logger = logger;
            _sqlGenerationTool = sqlGenerationTool;
            _parallelExecutionTool = parallelExecutionTool;
            _visualIntelligenceTool = visualIntelligenceTool;
            _visualizationTool = visualizationTool;
            _viewHydrationTool = viewHydrationTool;
            _widgetAgent = widgetAgent;             
            _responseMapper = responseMapper;
            _arangoGraphService = arangoGraphService;
            _resourceMappingService = resourceMappingService;
            _chartSelectionTool = chartSelectionTool;
        }

        /// <summary>
        /// Dashboards read data, so every source must pass the same check as querying it directly: products
        /// (and repository-backed assets) need productQuery, saved queries need queryExecute. Grants, expiry and
        /// ownership are enforced by the evaluator. Without this any signed-in user could build a board over a
        /// restricted product by sending its id.
        /// </summary>
        private async Task EnsureSourceAccessAsync(IEnumerable<SourceRequest>? sources)
        {
            if (sources == null) return;
            var denied = new List<string>();
            foreach (var source in sources)
            {
                var entity = source?.Entity?.ToString()?.Trim();
                if (string.IsNullOrEmpty(entity)) continue;
                var from = source.From?.Trim().ToLowerInvariant();

                if (from is "query" or "explorer")
                {
                    if (!long.TryParse(entity, out var explorerId) ||
                        !await _access.HasExplorerPermissionAsync(explorerId, "queryExecute", Context.User))
                    {
                        var name = long.TryParse(entity, out var eid)
                            ? await _db.Explorers.Where(e => e.Id == eid).Select(e => e.Name).FirstOrDefaultAsync()
                            : null;
                        denied.Add(name ?? $"query {entity}");
                    }
                    continue;
                }

                long? productId = null;
                if (from == "repository")
                {
                    var repoId = entity.Contains('/') ? entity.Split('/')[1] : entity;
                    productId = await _db.Products.Where(p => p.RepositoryId == repoId).Select(p => (long?)p.Id).FirstOrDefaultAsync();
                }
                else if (long.TryParse(entity, out var pid))
                {
                    productId = pid;
                }

                if (productId == null) continue; // unknown source: SessionManager loads nothing for it
                if (!await _access.HasProductPermissionAsync(productId.Value, "productQuery", Context.User))
                {
                    var name = await _db.Products.Where(p => p.Id == productId.Value).Select(p => p.Name).FirstOrDefaultAsync();
                    denied.Add(name ?? $"product {productId}");
                }
            }

            if (denied.Count > 0)
            {
                AgentActionScope.Current?.Refuse(); // the audit log says Denied, not Failed
                throw new HubException(
                    $"You don't have query access to {string.Join(", ", denied.Distinct())}. Ask the owner for access, or remove it from the dashboard sources.");
            }
        }

        /// <summary>
        /// Sent to the client when its editing session is gone (2 hours idle, or a backend restart). The client
        /// answers with <see cref="RestoreSession"/> and retries, so unsaved widgets are never lost.
        /// </summary>
        public const string SessionExpired = "SESSION_EXPIRED";

        /// <summary>Board-editing calls need the live session; without it SessionManager would build an unrelated chat context.</summary>
        private async Task RequireSessionAsync(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId) || await _memory.GetStateAsync(sessionId) is not { ActiveContext: not null })
                throw SessionExpiredError();
        }

        private static HubException SessionExpiredError() =>
            new($"{SessionExpired}: your editing session expired. Restoring it from the board on screen.");

        /// <summary>
        /// Rebuilds the editing session from the board the client holds (same payload as Save, images not needed).
        /// Sources are access-checked like any other dashboard request.
        /// </summary>
        public async Task<bool> RestoreSession(BoardGenRequest board, string sessionId)
        {
            if (board == null || string.IsNullOrWhiteSpace(sessionId)) throw new HubException("Board and session are required.");
            var vertex = BoardMapper.ToDomain(board);
            var sources = vertex.Sources?
                .Select(s => new SourceRequest
                {
                    From = s.ContainsKey("from") ? s["from"]?.ToString() : "product",
                    Entity = s.ContainsKey("entity") ? s["entity"]?.ToString() : null
                })
                .Where(x => !string.IsNullOrEmpty(x.Entity))
                .ToList();
            await EnsureSourceAccessAsync(sources);
            await Groups.AddToGroupAsync(Context.ConnectionId, sessionId);
            await _sessionManager.InitializeSessionFromExistingBoardAsync(sessionId, vertex);
            _logger.LogInformation("Restored dashboard session {SessionId} with {Count} widgets", sessionId, vertex.Widgets?.Count ?? 0);
            return true;
        }

        public override async Task OnConnectedAsync()
        {
            _logger.LogInformation("Client connected: {ConnectionId}", Context.ConnectionId);
            await base.OnConnectedAsync();
        }

        /// <summary>
        /// 4. GET SOURCE DEFINITIONS
        /// Called when user adds/removes sources in the UI. 
        /// Returns the Dimensions and Measures for the selected sources without generating a board.
        /// </summary>
        public async Task<List<DatasetReference>> GetSourceDefinitions(BoardRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId)) return new List<DatasetReference>();

            _logger.LogInformation("Loading definitions for {Count} sources in session {SessionId}", request.Sources?.Count ?? 0, request.SessionId);
            await EnsureSourceAccessAsync(request.Sources);

            // 1. Create a "Dashboard" request wrapper.
            // This ensures SessionManager runs the specific logic for 360/Assets/Explorers
            var userMessage = new UserMessageRequest
            {
                SessionId = request.SessionId,
                TenantId = _currentUser.CompanyId,
                UserId = _currentUser.UserId,
                RequestType = "Dashboard",
                Sources = request.Sources ?? new List<SourceRequest>()
            };

            // 2. Load the Context via SessionManager.
            // This creates a NEW context context state for this session,
            // overwriting previous sources with the new list provided above.
            var context = await _sessionManager.GetActiveContextForRequestAsync(userMessage, Context.ConnectionId);

            // 3. Map internal "SemanticViews" to frontend-friendly "DatasetReference", then the metric views
            //    (a table's measures with the fields of the tables it looks up)
            // the key check runs on the warehouse; a slow or unavailable warehouse must not leave the picker empty,
            // so after a few seconds offer the lookups already known (the check keeps running and fills the rest)
            // row counts (which tables are empty) run alongside the metric view check, not after it
            var counts = _metricViews.EmptyTablesAsync(context);
            var ensure = _metricViews.EnsureAsync(context);
            if (await Task.WhenAny(ensure, Task.Delay(TimeSpan.FromSeconds(8))) != ensure)
            {
                _logger.LogWarning("Metric view check still running for session {SessionId}; returning known lookups", request.SessionId);
                await _metricViews.EnsureAsync(context, probe: false);
            }
            var result = _orchestrator.GetEnrichedDatasets(context);
            result = result.Concat(global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViews.AsDatasets(context)).ToList();
            // empty tables (0 rows): flagged so the editor greys them out and never starts a widget on one
            if (await Task.WhenAny(counts, Task.Delay(TimeSpan.FromSeconds(3))) == counts && context.EmptyTables?.Count > 0)
                foreach (var d in result)
                    if (d?.Id != null && (context.EmptyTables.Contains(d.Id) || context.EmptyTables.Contains(d.Id.Replace("mv:", ""))))
                        d.Empty = true;

            //await HydrateDatasetSourcesAsync(result);

            return result;
        }

        /// <summary>
        /// 5. EXECUTE RAW SQL
        /// Executes a single raw SQL query via the parallel execution tool and returns the data model.
        /// Bypasses AI generation but keeps execution security and data formatting.
        /// </summary>
        public async Task<OutputModel> ExecuteRawSql(string query, string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId)) throw new HubException("Session ID is required.");
            if (string.IsNullOrWhiteSpace(query)) throw new HubException("Query cannot be empty.");

            _logger.LogInformation("Executing raw SQL for session {SessionId}", sessionId);

            try
            {
                // 1. Get Context (Interactive mode to preserve state)
                var userRequest = new UserMessageRequest
                {
                    SessionId = sessionId,
                    TenantId = _currentUser.CompanyId,
                    UserId = _currentUser.UserId,
                    RequestType = "Interactive"
                };
                await RequireSessionAsync(sessionId);
                var context = await _sessionManager.GetActiveContextForRequestAsync(userRequest, Context.ConnectionId);
                await EnsureSourceAccessAsync(context?.Sources);

                // 2. Construct Payload manually
                var payload = new SqlGenerationPayload
                {
                    Sql = query,
                    SuggestionTitle = "Raw Query Execution",
                    VisualPattern = "Table", // Default for raw data
                    LayoutRole = "Detail",
                    Metrics = new List<MetricInfo>(),
                    Dimensions = new List<DimensionInfo>()
                };

                // 3. Execute via Parallel Tool
                var execResults = await _parallelExecutionTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "queries", new List<SqlGenerationPayload> { payload } }
                }, context) as List<ExecutedQueryContext>;

                var resultContext = execResults?.FirstOrDefault();

                if (resultContext == null)
                    throw new HubException("Execution returned no results.");

                return resultContext.QueryResult.Output;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in ExecuteRawSql: {Message}", ex.Message);
                throw new HubException($"Execution failed: {ex.Message}");
            }
        }

        /// <summary>
        /// 1. CREATE FULL DASHBOARD
        /// </summary>
        public async Task<BoardFull> CreateDashboard(BoardRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId)) return null;
            // nothing to build from: say so plainly instead of planning against an empty model
            if (request.Sources == null || request.Sources.Count == 0)
                throw new HubException("Add a data source first (e.g. Airline 360) with \"+ Add source\", then generate the dashboard.");

            await Groups.AddToGroupAsync(Context.ConnectionId, request.SessionId);
            await EnsureSourceAccessAsync(request.Sources);

            var userMessage = new UserMessageRequest
            {
                SessionId = request.SessionId,
                TenantId = _currentUser.CompanyId,
                UserId = _currentUser.UserId,
                Message = request.UserPrompt,
                RequestType = "Dashboard",
                Sources = request.Sources
            };

            // This retrieves the context. Thanks to SessionManager update, 
            // if a Board existed in the previous state, it is now in 'context.Board'.
            var context = await _sessionManager.GetActiveContextForRequestAsync(userMessage, Context.ConnectionId);

            // The client sends the widgets it is showing. If the session doesn't know them, it was lost; generating
            // now would return a board with only the new widgets and the client would drop the rest.
            var known = context.Board?.Widgets?.Where(w => !string.IsNullOrEmpty(w.Id)).Select(w => w.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                        ?? new HashSet<string>();
            if (request.WidgetPlacements?.Any(p => !string.IsNullOrEmpty(p?.Id) && !known.Contains(p.Id)) == true)
                throw SessionExpiredError();

            ApplyWidgetLayoutPatches(context, request.WidgetPlacements, logUnknownIds: true);
            // pages added, renamed or removed in the builder since the last run
            if (request.Pages != null && context.Board != null) context.Board.Pages = request.Pages;
            if (request.Filters != null && context.Board != null) DashboardPages.ApplyClientFilters(context.Board, request.Filters);
            context.ActivePage = request.ActivePage;
            if (((request.WidgetPlacements?.Count ?? 0) > 0 || request.Pages != null || request.Filters != null) && context.Board != null)
                await _sessionManager.UpdateBoardInSessionAsync(request.SessionId, context.Board);

            // a dashboard to rebuild (Power BI, Tableau, a picture): its visuals go to the planner, and its titles and
            // field names help find the right tables
            var references = global::Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.Get(request.References, _currentUser.CompanyId, _currentUser.UserId);
            global::Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.Number(references);
            context.References = references;
            context.ReferenceSlots.Clear();
            if (request.References?.Count > 0 && references.Count == 0)
                throw new HubException("The attached dashboard file has expired. Attach it again and generate.");
            if (references.Count > 0)
            {
                var asked = string.IsNullOrWhiteSpace(userMessage.Message) ? "Rebuild the attached dashboard on this data." : userMessage.Message.Trim();
                var shows = global::Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.GroundingWords(references);
                userMessage.Message = $"{asked}\n\nRebuild the attached dashboard ({string.Join(", ", references.Select(r => r.Title ?? r.FileName))}) on this data. It shows: {shows}.";
            }

            context.Message = userMessage.Message;
            context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = userMessage.Message });

            // The Orchestrator will now append to context.Board if it exists
            var result = await _orchestrator.ProcessAsync(context);

            var finalBoard = new BoardFull();

            if (result.Success && result.Output is BoardFull board)
            {
                context.Board = board;
                context.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = "I have generated the requested dashboard." });
                finalBoard = board;
            }

            await _sessionManager.FinalizeRequestAsync(context, result, userMessage);

            // A failed run used to return an empty board, which the client merged over the one on screen.
            if (!result.Success || result.Output is not BoardFull)
                throw new HubException(result.Output as string is { Length: > 0 } reason
                    ? $"The dashboard couldn't be generated: {reason}"
                    : "The dashboard couldn't be generated. Your board was not changed.");

            // Hydrate sources on a COPY so the in-memory session keeps raw entity IDs.
            // Without this, HydrateSourcesAsync replaces the string IDs with full C# objects,
            // poisoning MergeNewSources dedup and subsequent hydration guards on the next call.
            if (finalBoard.Sources != null && finalBoard.Sources.Any())
            {
                var hydratedSources = finalBoard.Sources
                    .Select(s =>
                    {
                        var copy = new SourceRecord { From = s.From };
                        foreach (var kvp in s) copy[kvp.Key] = kvp.Value;
                        return copy;
                    })
                    .ToList();
                await HydrateSourcesAsync(hydratedSources);

                // Return a shallow copy of the board with hydrated sources for the UI,
                // leaving context.Board (in session memory) untouched with raw IDs.
                return new BoardFull
                {
                    Id = finalBoard.Id,
                    Name = finalBoard.Name,
                    Description = finalBoard.Description,
                    Status = finalBoard.Status,
                    Created = finalBoard.Created,
                    Owner = finalBoard.Owner,
                    Images = finalBoard.Images,
                    Thread = finalBoard.Thread,
                    Schedule = finalBoard.Schedule,
                    Widgets = finalBoard.Widgets,
                    Sources = hydratedSources,
                    Semantics = finalBoard.Semantics,
                    Filters = finalBoard.Filters,
                    GlobalFilterCandidates = finalBoard.GlobalFilterCandidates,
                    // everything the client shows must be on the copy: pages (tabs) and the analyst's findings
                    Pages = finalBoard.Pages,
                    Palette = finalBoard.Palette,
                    Parameters = finalBoard.Parameters,
                    Calculations = finalBoard.Calculations,
                    ValueColors = finalBoard.ValueColors,
                    Analysis = finalBoard.Analysis
                };
            }

            return finalBoard;
        }

        /// <summary>
        /// Debounced layout sync: applies widget id + grid updates and/or removes widgets from the session board.
        /// </summary>
        public async Task SyncWidgetLayouts(string sessionId, List<WidgetLayoutPatch> widgetPlacements, List<string>? removedWidgetIds = null)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new HubException("Session ID is required.");

            var hasPlacements = widgetPlacements != null && widgetPlacements.Any();
            var hasRemovals = removedWidgetIds != null && removedWidgetIds.Any();
            if (!hasPlacements && !hasRemovals)
                return;

            await Groups.AddToGroupAsync(Context.ConnectionId, sessionId);

            var userRequest = new UserMessageRequest
            {
                SessionId = sessionId,
                TenantId = _currentUser.CompanyId,
                UserId = _currentUser.UserId,
                RequestType = "Interactive"
            };
            await RequireSessionAsync(sessionId);
            var context = await _sessionManager.GetActiveContextForRequestAsync(userRequest, Context.ConnectionId);

            if (context.Board == null && hasPlacements)
                throw SessionExpiredError();

            if (hasRemovals)
                RemoveWidgetsFromSessionBoard(context, removedWidgetIds, logUnknownIds: true);
            if (hasPlacements)
                ApplyWidgetLayoutPatches(context, widgetPlacements, logUnknownIds: true);

            if (context.Board != null)
                await _sessionManager.UpdateBoardInSessionAsync(sessionId, context.Board);
        }

        /// <summary>
        /// Removes widgets from <see cref="OrchestrationContext.Board"/> and clears <see cref="OrchestrationContext.ActiveWidgetAnalyses"/> entries.
        /// </summary>
        private void RemoveWidgetsFromSessionBoard(OrchestrationContext context, IList<string> removedIds, bool logUnknownIds = false)
        {
            if (removedIds == null || removedIds.Count == 0)
                return;

            var idSet = new HashSet<string>(
                removedIds.Where(s => !string.IsNullOrWhiteSpace(s)),
                StringComparer.OrdinalIgnoreCase);

            if (context?.ActiveWidgetAnalyses != null)
            {
                foreach (var key in context.ActiveWidgetAnalyses.Keys.ToList())
                {
                    if (idSet.Contains(key))
                        context.ActiveWidgetAnalyses.Remove(key);
                }
            }

            if (context?.Board?.Widgets == null || !context.Board.Widgets.Any())
            {
                if (logUnknownIds)
                {
                    foreach (var id in idSet)
                        _logger.LogWarning("RemoveWidgetsFromSessionBoard: no board/widgets; cannot remove {WidgetId}", id);
                }
                return;
            }

            var list = context.Board.Widgets;
            foreach (var id in idSet)
            {
                var found = list.Any(w => w != null && string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase));
                if (!found && logUnknownIds)
                    _logger.LogWarning("RemoveWidgetsFromSessionBoard: unknown widget id {WidgetId}", id);
            }

            list.RemoveAll(w => w != null && !string.IsNullOrEmpty(w.Id) && idSet.Contains(w.Id));
        }

        private void ApplyWidgetLayoutPatches(OrchestrationContext context, IList<WidgetLayoutPatch> patches, bool logUnknownIds = false)
        {
            if (patches == null || patches.Count == 0)
                return;
            if (context?.Board?.Widgets == null || !context.Board.Widgets.Any())
                return;

            var map = context.Board.Widgets
                .Where(w => !string.IsNullOrEmpty(w.Id))
                .ToDictionary(w => w.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var patch in patches)
            {
                if (string.IsNullOrEmpty(patch?.Id) || patch.Grid == null)
                    continue;
                if (!map.TryGetValue(patch.Id, out var widget))
                {
                    if (logUnknownIds)
                        _logger.LogWarning("ApplyWidgetLayoutPatches: unknown widget id {WidgetId}", patch.Id);
                    continue;
                }

                widget.Grid = new GridPosition
                {
                    X = patch.Grid.X,
                    Y = patch.Grid.Y,
                    W = patch.Grid.W,
                    H = patch.Grid.H
                };
                if (patch.Page != null) widget.Page = patch.Page.Length == 0 ? null : patch.Page;
            }
        }

        /// <summary>
        /// 2. REGENERATE WIDGET
        /// </summary>
        public async Task<WidgetCommon> RegenerateWidget(WidgetGenDto request, string sessionId)
        {
            var input = BoardMapper.ToDomainWidget(request);
            _logger.LogInformation("Regenerating widget {WidgetId} ({Type})", input.Id, input.Type);

            try
            {
                var userRequest = new UserMessageRequest { SessionId = sessionId, TenantId = _currentUser.CompanyId, UserId = _currentUser.UserId };
                await RequireSessionAsync(sessionId);
                var context = await _sessionManager.GetActiveContextForRequestAsync(userRequest, Context.ConnectionId);
                await EnsureSourceAccessAsync(context?.Sources);

                // Safety check: Cannot regenerate a widget if the board container doesn't exist
                if (context?.Board == null) throw SessionExpiredError();

                if (context.SemanticViews == null || !context.SemanticViews.Any())
                    _logger.LogWarning("RegenerateWidget: SemanticViews are missing. SQL Generation may degrade.");

                // 1. Find Original to preserve ID and Position
                var originalWidget = (context.Board.Widgets as List<WidgetCommon>)?.FirstOrDefault(w => w.Id == input.Id);
                if (originalWidget == null)
                {
                    // Fallback to Create if not found
                    return await CreateWidget(request, sessionId);
                }

                // 2. Resolve Definitions
                await _metricViews.EnsureAsync(context);
                var (dims, metrics) = ResolveDefinitions(input.Metrics, context.SemanticViews, context, request.Semantic);

                // 3. Determine if this is a Manual Query Update or an AI Regeneration
                string manualSql = null;
                if (request.Update != null && request.Update.Query && !string.IsNullOrWhiteSpace(request.Query))
                {
                    _logger.LogInformation("RegenerateWidget: Using provided manual SQL.");
                    manualSql = request.Query;
                }

                // a level-of-detail field ({FIXED …}): the query is built here, not written by the model
                string? manualTemplate = null;
                if (manualSql == null && LodWidgetQuery(context, request.Semantic, dims, metrics) is { } lod) (manualSql, manualTemplate) = lod;

                // 4. Execute Pipeline
                var newComponent = await RunWidgetPipeline(context, input.Name, input.Type, dims, metrics, manualSql, request.Instruction, (input.Display ?? originalWidget.Display)?.Map?.Layer, manualTemplate);

                // 5. Convert Component to Widget
                var newWidget = await _orchestrator.CreateWidgetFromComponent(newComponent, context);

                // 6. Restore Identity and Layout from Original/Input
                newWidget.Id = originalWidget.Id;
                newWidget.Grid = input.Grid ?? originalWidget.Grid;
                // the user's display choices (labels, sort, goal...) and page survive a re-run
                newWidget.Display = input.Display ?? originalWidget.Display;
                newWidget.Page = input.Page ?? originalWidget.Page;
                await NameWidgetAsync(context, newWidget, newComponent, input.Name, input.Description, request.Instruction, dims, metrics);

                // 7. Update Board State in Memory
                var list = context.Board.Widgets as List<WidgetCommon>;
                var idx = list.FindIndex(w => w.Id == input.Id);
                if (idx != -1) list[idx] = newWidget;

                await _sessionManager.FinalizeRequestAsync(context, new OrchestrationResult { Success = true, Output = newWidget }, userRequest);

                return newWidget;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Crash in RegenerateWidget: {Message}", ex.Message);
                throw new HubException($"Processing failed: {ex.Message}");
            }
        }

        /// <summary>
        /// 3. CREATE WIDGET
        /// </summary>
        public async Task<WidgetCommon> CreateWidget(WidgetGenDto request, string sessionId)
        {
            // 1. Validate Input
            if (request == null) throw new HubException("Widget request cannot be null.");
            if (string.IsNullOrEmpty(sessionId)) throw new HubException("Session ID is required.");

            // Map DTO to Domain Model
            var input = BoardMapper.ToDomainWidget(request);
            _logger.LogInformation("Creating new widget '{Name}' ({Type})", input.Name, input.Type);

            try
            {
                // 2. Load Existing Context
                // We use "Interactive" to tell SessionManager: "Don't reload sources, just give me the current state."
                var userRequest = new UserMessageRequest
                {
                    SessionId = sessionId,
                    TenantId = _currentUser.CompanyId,
                    UserId = _currentUser.UserId,
                    RequestType = "Interactive"
                };

                await RequireSessionAsync(sessionId);
                var context = await _sessionManager.GetActiveContextForRequestAsync(userRequest, Context.ConnectionId);
                await EnsureSourceAccessAsync(context?.Sources);

                if (context == null)
                    throw new HubException("Active session not found. Please select sources first.");

                // 3. Ensure Board Container Exists (The Fix for Manual Creation)
                // If this is the very first widget created manually, context.Board will be null.
                // We initialize it here so it exists in memory for future Orchestrator calls.
                if (context.Board == null)
                {
                    context.Board = new BoardFull
                    {
                        Id = Guid.NewGuid().ToString(),
                        Name = "New Dashboard",
                        Widgets = new List<WidgetCommon>()
                    };
                }

                // 4. Resolve Metrics against Pre-loaded Semantics
                await _metricViews.EnsureAsync(context);
                var (dims, metrics) = ResolveDefinitions(input.Metrics, context.SemanticViews, context, request.Semantic);

                // 5. Execute AI/SQL Pipeline (New widgets always use AI first unless we later add manual create support)
                var lod = LodWidgetQuery(context, request.Semantic, dims, metrics);
                var newComponent = await RunWidgetPipeline(context, input.Name, input.Type, dims, metrics, manualSql: lod?.Sql, instruction: request.Instruction, mapLayer: input.Display?.Map?.Layer, manualTemplate: lod?.Template);

                // 6. Convert Pipeline Result to Widget
                var newWidget = await _orchestrator.CreateWidgetFromComponent(newComponent, context);

                // 7. Apply Frontend Overrides
                if (input.Grid != null) newWidget.Grid = input.Grid;
                newWidget.Display = input.Display;
                newWidget.Page = input.Page;
                await NameWidgetAsync(context, newWidget, newComponent, input.Name, input.Description, request.Instruction, dims, metrics);
                if (string.IsNullOrEmpty(newWidget.Id)) newWidget.Id = Guid.NewGuid().ToString();

                // 8. Add to Board and Layout
                var list = context.Board.Widgets as List<WidgetCommon>;
                if (list == null)
                {
                    list = new List<WidgetCommon>();
                    context.Board.Widgets = list;
                }

                // If frontend didn't provide a Grid position, auto-place it at the bottom
                if (newWidget.Grid == null || (newWidget.Grid.X == 0 && newWidget.Grid.Y == 0 && newWidget.Grid.H == 0))
                {
                    int maxY = list.Any() ? list.Max(w => (w.Grid?.Y ?? 0) + (w.Grid?.H ?? 0)) : 0;

                    if (newWidget.Type == "kpi")
                        newWidget.Grid = new GridPosition { X = 0, Y = maxY, W = 3, H = 3 };
                    else
                        newWidget.Grid = new GridPosition { X = 0, Y = maxY, W = 6, H = 5 };
                }

                list.Add(newWidget);

                // 9. Persist State
                await _sessionManager.FinalizeRequestAsync(context, new OrchestrationResult { Success = true, Output = newWidget }, userRequest);

                return newWidget;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create widget '{Name}': {Message}", input.Name, ex.Message);
                throw new HubException($"Failed to create widget: {ex.Message}");
            }
        }

         
        /// <summary>
        /// 6. INITIALIZE WIDGET ANALYSIS
        /// Called when the user opens the "Drill Down / Analysis" modal.
        /// instantly provides a summary, quality checks, and initial suggestions.
        /// </summary>
        public async Task<Conversation> InitializeWidgetAnalysis(string widgetId, string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId)) return CreateErrorResponse("Session ID is required.");
            if (string.IsNullOrWhiteSpace(widgetId)) return CreateErrorResponse("Widget ID is required.");

            try
            {
                
                var board = await _arangoGraphService.GetBoardByWidgetIdAsync(widgetId);
                
                // 1. Load Context (Interactive)
                var userRequest = new UserMessageRequest { SessionId = sessionId, TenantId = _currentUser.CompanyId, UserId = _currentUser.UserId, RequestType = "Interactive" };
                userRequest.Sources = board?.Sources?
                                                    .Select(s => new SourceRequest
                                                    {
                                                        From = s.TryGetValue("from", out var fromVal) ? fromVal?.ToString() : null,
                                                        Entity = s.TryGetValue("entity", out var entityVal) ? entityVal?.ToString() : null
                                                    })
                                                    .ToList();

                var context = await _sessionManager.GetActiveContextForRequestAsync(userRequest, Context.ConnectionId);
                await EnsureSourceAccessAsync(context?.Sources);
                context.Board = board; // Ensure the board is in context for the agent
                var targetWidget = (context.Board?.Widgets as List<WidgetCommon>)?.FirstOrDefault(w => w.Id == widgetId);
                if (targetWidget == null) return CreateErrorResponse("Widget not found.");

                // 2. Isolate Scope (Same as ChatWithWidget)
                var scopedContext = context.DeepCopy(shareStaticReferences: false);
                if (!string.IsNullOrEmpty(targetWidget.Semantic) && context.SemanticViews != null)
                {
                    scopedContext.SemanticViews = context.SemanticViews.Where(v => v.TableId == targetWidget.Semantic).ToList();
                }

                // 3. Run Analysis Pipeline (Initialization Mode)
                // We use the WidgetAgent to run the "Start" routine
                var analysisResult = await _widgetAgent.InitializeAnalysisAsync(scopedContext, targetWidget);

                // 4. Map to Conversation
                 
                var responseChunks = _responseMapper.MapToResponseChunks(analysisResult);
                return new Conversation
                {
                    Type = "response",
                    Chunks = responseChunks
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error initializing analysis for {WidgetId}", widgetId);
                return CreateErrorResponse($"Initialization failed: {ex.Message}");
            }
        }

        /// <summary>
        /// 7. CHAT WITH WIDGET (DRILL DOWN) - REFACTORED FOR STATEFUL CONVERSATIONS
        /// </summary>
        /// <summary>
        /// 7. CHAT WITH WIDGET (DRILL DOWN) - REFACTORED FOR STATEFUL CONVERSATIONS
        /// Scopes the AI to a specific widget's data and state, allowing for multi-turn analysis.
        /// </summary>
        public async Task<Conversation> ChatWithWidget(WidgetChatRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId)) return CreateErrorResponse("Session ID is required.");
            if (string.IsNullOrWhiteSpace(request.WidgetId)) return CreateErrorResponse("Widget ID is required.");

            try
            {
                var userRequest = new UserMessageRequest
                {
                    SessionId = request.SessionId,
                    TenantId = _currentUser.CompanyId,
                    UserId = _currentUser.UserId,
                    RequestType = "Interactive", // "Interactive" ensures we get the existing session state
                    Message = request.UserPrompt
                };

                // 1. Load the main context, which now contains our dictionary of widget analysis states.
                var mainContext = await _sessionManager.GetActiveContextForRequestAsync(userRequest, Context.ConnectionId);
                await EnsureSourceAccessAsync(mainContext?.Sources);

                if (mainContext?.Board?.Widgets == null)
                    return CreateErrorResponse("This dashboard's editing session expired. Close and reopen the widget chat to continue.");

                var targetWidget = (mainContext.Board.Widgets as List<WidgetCommon>)?.FirstOrDefault(w => w.Id == request.WidgetId);
                if (targetWidget == null)
                    return CreateErrorResponse("Widget not found.");

                // 2. Get or Create the specific state for this widget's analysis from the main context.
                if (!mainContext.ActiveWidgetAnalyses.TryGetValue(request.WidgetId, out var widgetState))
                {
                    // This is the FIRST time the user is chatting with this widget in this session.
                    _logger.LogInformation("Initializing new analysis state for Widget {WidgetId}", request.WidgetId);
                    widgetState = new WidgetAnalysisState
                    {
                        // On the very first interaction, the context is the widget's original query.
                        LastExecutedSql = targetWidget.Query
                    };
                    mainContext.ActiveWidgetAnalyses[request.WidgetId] = widgetState;
                }

                // 3. Create a temporary, scoped context for the agent to use for THIS turn.
                //    We hydrate it with the persistent state we retrieved above.
                var scopedContext = mainContext.DeepCopy(shareStaticReferences: false);

                // --- HYDRATE SCOPED CONTEXT ---
                // a) Set the SQL state from our persistent widget analysis state.
                scopedContext.SqlState = new SqlContext { LastExecutedSql = widgetState.LastExecutedSql };
                // b) Set the conversation history from our persistent state.
                //scopedContext.ConversationHistory = new List<ChatMessage>(widgetState.ConversationHistory);
                // c) Add the NEW user message for the current turn.
                scopedContext.Message = request.UserPrompt;
                scopedContext.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.UserPrompt });

                // d) Scope semantic views to the widget's source table (your existing logic).
                if (!string.IsNullOrEmpty(targetWidget.Semantic) && mainContext.SemanticViews != null)
                {
                    scopedContext.SemanticViews = mainContext.SemanticViews
                        .Where(v => v.TableId == targetWidget.Semantic)
                        .ToList();
                }

                // --- Wire Progress (your existing logic) ---
                var connectionId = Context.ConnectionId;
                scopedContext.ReportProgressAsync = async (step, status, payload) =>
                {
                    await Clients.Client(connectionId).SendAsync("ReceiveReasoningStep", step);
                };

                // 4. EXECUTE THE AGENT with the fully prepared, stateful context.
                _logger.LogInformation("Executing WidgetAgent for Widget {WidgetId} with user prompt: '{Prompt}'", request.WidgetId, request.UserPrompt);
                var agentResult = await _widgetAgent.ExecuteAsync(scopedContext);

                // 5. UPDATE AND PERSIST the state back into the main context after execution.
                if (agentResult.Success)
                {
                    // a) Save the full conversation history from this turn back to the persistent state.
                    widgetState.ConversationHistory = scopedContext.ConversationHistory;

                    // b) Check if the agent generated a new SQL query and update the state.
                    //    This is critical for the next turn to be aware of the new context.
                    if (agentResult.Output is RichAgentResult richResult && richResult.MainOutput is DataVisualizationPayload vizPayload)
                    {
                        if (!string.IsNullOrWhiteSpace(vizPayload.ExecutedSql))
                        {
                            _logger.LogInformation("Updating LastExecutedSql for Widget {WidgetId}", request.WidgetId);
                            widgetState.LastExecutedSql = vizPayload.ExecutedSql;
                        }

                        // c) Add the assistant's response to the history for the next turn.
                        var assistantMessage = richResult.Summary ?? "Here is the result I found.";
                        widgetState.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = assistantMessage });
                    }
                }

                // 6. FINALIZE THE REQUEST. This saves the updated mainContext (with the modified widgetState)
                //    back to your memory store (e.g., Redis).
                await _sessionManager.FinalizeRequestAsync(mainContext, agentResult, userRequest);

                // 7. Map the agent's output to a response for the frontend.
                if (agentResult.Success && agentResult.Output != null)
                {
                    var responseChunks = _responseMapper.MapToResponseChunks(agentResult.Output);
                    return new Conversation
                    {
                        Type = "response",
                        Chunks = responseChunks
                    };
                }
                else
                {
                    return CreateErrorResponse(agentResult.Output?.ToString() ?? "No analysis result returned.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in ChatWithWidget for {WidgetId}", request.WidgetId);
                return CreateErrorResponse($"Drill-down error: {ex.Message}");
            }
        }

        private Conversation CreateErrorResponse(string message)
        {
            return new Conversation
            {
                Type = "error",
                Chunks = new List<FormatCompoundBaseDto>
                {
                    new FormatHtmlDto { Data = $"<span style='color:red'>Error: {message}</span>" }
                }
            };
        }


        // --------------------------------------------------------------------------------
        // HELPERS
        // --------------------------------------------------------------------------------

        /// <summary>
        /// Resolves definitions and BACKFILLS missing SourceTableIds for calculated fields.
        /// </summary>
        private (List<DimensionInfo>, List<MetricInfo>) ResolveDefinitions(
            Metrics? inputMetrics,
            List<SemanticViewVertex> semanticViews,
            OrchestrationContext? context = null,
            string? semantic = null)
        {
            // Field names repeat across tables (airport_code, route_code, source_file): look in the widget's own
            // dataset first. A metric view's base table counts as its dataset.
            var home = semantic?.StartsWith(global::Valuepulse.Backend.Agents.Tools.Helpers.MetricView.Prefix) == true
                ? semantic[global::Valuepulse.Backend.Agents.Tools.Helpers.MetricView.Prefix.Length..]
                : semantic;
            if (!string.IsNullOrWhiteSpace(home) && semanticViews != null)
                semanticViews = semanticViews.OrderBy(v => v.TableId == home ? 0 : 1).ToList();
            var selectedDims = new List<DimensionInfo>();
            var selectedMetrics = new List<MetricInfo>();

            if (inputMetrics == null) return (selectedDims, selectedMetrics);

            var inputs = new List<SemanticView>();
            if (inputMetrics.X != null) inputs.AddRange(inputMetrics.X);
            if (inputMetrics.Y != null) inputs.AddRange(inputMetrics.Y);
            if (inputMetrics.Single != null) inputs.AddRange(inputMetrics.Single);

            var tableCounts = new Dictionary<string, int>();

            foreach (var item in inputs)
            {
                bool found = false;

                // a calculated field written on the board ("calc:…"): its SQL expression, checked again, on the widget's dataset
                if (item.Id?.StartsWith(global::Valuepulse.Backend.Agents.Tools.Helpers.CalcFormula.Prefix) == true && !string.IsNullOrWhiteSpace(item.Expression))
                {
                    string expr;
                    try { expr = global::Valuepulse.Backend.Agents.Tools.Helpers.CalcFormula.Recheck(item.Expression); }
                    catch (global::Valuepulse.Backend.Agents.Tools.Helpers.CalcFormula.FormulaException ex) { throw new HubException($"{item.Name}: {ex.Message}"); }
                    if (item.Flag == "measure")
                        selectedMetrics.Add(new MetricInfo { Id = item.Id, Name = item.Name, Expression = expr, SourceTableId = home ?? "", SqlAlias = CreateSlug(item.Name) });
                    else
                        selectedDims.Add(new DimensionInfo { Id = item.Id, Name = item.Name, Expression = expr, Type = item.Type, SourceTableId = home ?? "", SqlAlias = CreateSlug(item.Name) });
                    if (!string.IsNullOrEmpty(home)) IncrementTable(tableCounts, home);
                    continue;
                }

                // a field picked from a metric view ("mv:base|alias|field"): resolved with its join
                if (context != null && global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViews.Resolve(context, item.Id) is { } picked)
                {
                    if (picked.dim != null) { selectedDims.Add(picked.dim); IncrementTable(tableCounts, picked.dim.SourceTableId); continue; }
                    if (picked.metric != null) { selectedMetrics.Add(picked.metric); IncrementTable(tableCounts, picked.metric.SourceTableId); continue; }
                }

                if (semanticViews != null)
                {
                    foreach (var view in semanticViews)
                    {
                        // --- DIMENSIONS ---
                        var dimMatch = view.Dimensions?.FirstOrDefault(d =>
                            string.Equals(d.Name, item.Id, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(d.Label, item.Id, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(d.Name, item.Name, StringComparison.OrdinalIgnoreCase));

                        if (dimMatch != null)
                        {
                            string sqlExpression = !string.IsNullOrWhiteSpace(dimMatch.Expression)
                                ? dimMatch.Expression
                                : dimMatch.Name;

                            selectedDims.Add(new DimensionInfo
                            {
                                Id = dimMatch.Name,
                                Name = dimMatch.Label ?? dimMatch.Name,
                                Expression = sqlExpression,
                                Type = dimMatch.DataType,
                                SourceTableId = view.TableId,
                                SqlAlias = CreateSlug(dimMatch.Label ?? dimMatch.Name)
                            });

                            IncrementTable(tableCounts, view.TableId);
                            found = true;
                            break;
                        }

                        // --- MEASURES ---
                        var measureMatch = view.Measures?.FirstOrDefault(m =>
                            string.Equals(m.Name, item.Id, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(m.Label, item.Id, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(m.Name, item.Name, StringComparison.OrdinalIgnoreCase));

                        if (measureMatch != null)
                        {
                            string sqlExpression = !string.IsNullOrWhiteSpace(measureMatch.Expression)
                                ? measureMatch.Expression
                                : measureMatch.Name;

                            selectedMetrics.Add(new MetricInfo
                            {
                                Id = measureMatch.Name,
                                Name = measureMatch.Label ?? measureMatch.Name,
                                Expression = sqlExpression,
                                SourceTableId = view.TableId,
                                SqlAlias = CreateSlug(measureMatch.Label ?? measureMatch.Name)
                            });

                            IncrementTable(tableCounts, view.TableId);
                            found = true;
                            break;
                        }
                    }
                }

                // --- FALLBACK (Calculated Field / Not in Schema) ---
                if (!found)
                {
                    if (item.Flag == "measure" || item.Type == "numeric")
                    {
                        selectedMetrics.Add(new MetricInfo
                        {
                            Id = item.Id ?? item.Name,
                            Name = item.Name,
                            Expression = item.Name,
                            SourceTableId = "",
                            SqlAlias = CreateSlug(item.Name)
                        });
                    }
                    else
                    {
                        selectedDims.Add(new DimensionInfo
                        {
                            Id = item.Id ?? item.Name,
                            Name = item.Name,
                            Expression = item.Name,
                            Type = item.Type,
                            SourceTableId = "",
                            SqlAlias = CreateSlug(item.Name)
                        });
                    }
                }
            }

            // Backfill Table IDs for context
            string fallbackTableId = tableCounts.OrderByDescending(kvp => kvp.Value).Select(kvp => kvp.Key).FirstOrDefault() ?? "";
            foreach (var m in selectedMetrics.Where(x => string.IsNullOrEmpty(x.SourceTableId))) m.SourceTableId = fallbackTableId;
            foreach (var d in selectedDims.Where(x => string.IsNullOrEmpty(x.SourceTableId))) d.SourceTableId = fallbackTableId;

            return (selectedDims.DistinctBy(d => d.Id).ToList(), selectedMetrics.DistinctBy(m => m.Id).ToList());
        }

        private void IncrementTable(Dictionary<string, int> dict, string tableId)
        {
            if (string.IsNullOrEmpty(tableId)) return;
            if (!dict.ContainsKey(tableId)) dict[tableId] = 0;
            dict[tableId]++;
        }

        /// <summary>
        /// Centralized Pipeline execution.
        /// Now supports 'manualSql' to bypass LLM SQL Generation while keeping Intelligence/Viz steps.
        /// </summary>
        /// <summary>
        /// A business name and a one-line description for a widget built in the editor or changed through
        /// "Ask AI". Written when the name is still the "New widget …" placeholder, when the description is empty,
        /// or when an instruction changed what the widget shows; a name and description the user typed are kept.
        /// </summary>
        private async Task NameWidgetAsync(OrchestrationContext context, WidgetCommon widget, ChartComponent component,
            string? inputName, string? inputNote, string? instruction, List<DimensionInfo> dims, List<MetricInfo> metrics)
        {
            bool placeholder = string.IsNullOrWhiteSpace(inputName)
                               || System.Text.RegularExpressions.Regex.IsMatch(inputName, @"^\s*New widget\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            bool changed = !string.IsNullOrWhiteSpace(instruction);
            bool needName = placeholder || changed, needNote = string.IsNullOrWhiteSpace(inputNote) || changed;
            widget.Name = string.IsNullOrWhiteSpace(inputName) ? widget.Name : inputName;
            widget.Description = inputNote;
            if (!needName && !needNote) return;

            static string Words(string? s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", @"[_\s]+", " ").Trim();
            var measures = string.Join("; ", metrics.Select(m => Words(m.Name)));
            var breakdowns = string.Join("; ", dims.Select(d => Words(d.Name)));
            var display = widget.Type == "seatmap" ? "It is an aircraft seat map: each aircraft's cabins (First / Delta One, Premium Select, Comfort+, Main) drawn seat by seat, shaded by the value per cabin; the reader can switch aircraft."
                : widget.Type != "map" ? "" : (widget.Display?.Map?.Layer ?? "points") switch
            {
                "regions" => "It is a choropleth: each state or country is shaded by the value (darker = higher). No bubbles or points.",
                "flows" => "It is a flow map: one curved line per origin -> destination pair; thicker, darker lines carry more. No bubbles.",
                _ => widget.Display?.Map is { } map
                    ? $"Points on a map; marker size follows measure #{(map.SizeBy ?? 0) + 1}, colour follows measure #{(map.ColorBy ?? 0) + 1}."
                    : "Points on a map; marker size and colour follow the first measure.",
            };
            var changeLine = changed ? "The user just changed it: " + instruction!.Trim() : "";
            var insightLine = string.IsNullOrWhiteSpace(component.Insight) ? "" : "What the data shows: " + component.Insight;
            var keepLine = needName ? "" : "Keep this name: " + inputName;
            var prompt = $@"You name widgets on a business dashboard for executives (no technical words, no SQL or column names).
Chart type: {widget.Type}
Measures: {(measures.Length > 0 ? measures : "none")}
Broken down by: {(breakdowns.Length > 0 ? breakdowns : "none")}
{changeLine}
{insightLine}
{display}
{keepLine}
Return JSON only: {{""name"": ""..."", ""description"": ""...""}}
- name: 3 to 7 words, Title Case, says what is measured and by what (e.g. ""Passengers and Delay by Airport"").
- description: one sentence, at most 25 words, telling the reader what they see and how to read it (for a map, what bubble size and colour mean). No numbers that are not in the data above.";
            try
            {
                var raw = await _ai.GetChatCompletionAsync(prompt, new global::ValuePulse.Backend.Connectors.AI.AiModelRequestContext
                {
                    CompanyId = context.TenantId,
                    UserId = context.UserId,
                    SessionId = context.SessionId,
                    ComponentId = "widget-namer",
                    ComponentName = "Widget Namer",
                    TierKey = "tier2",
                });
                using var doc = JsonDocument.Parse(LlmJsonHelper.ExtractJsonBlock(raw));
                string? Get(string key) => doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
                var name = Get("name"); var note = Get("description");
                if (needName && !string.IsNullOrWhiteSpace(name) && name.Length <= 80) widget.Name = name;
                if (needNote && !string.IsNullOrWhiteSpace(note) && note.Length <= 300) widget.Description = note;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Widget naming skipped");
                if (placeholder)
                {
                    // fallback: what is measured, by what
                    var what = metrics.Select(m => Words(m.Name)).FirstOrDefault();
                    var by = dims.Where(d => !System.Text.RegularExpressions.Regex.IsMatch(d.Name ?? "", "(?i)lat|lon")).Select(d => Words(d.Name)).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(what)) widget.Name = by != null ? $"{what} by {by}" : what;
                }
            }
        }

        private async Task<ChartComponent> RunWidgetPipeline(
             OrchestrationContext context,
             string title,
             string chartType,
             List<DimensionInfo> dims,
             List<MetricInfo> metrics,
             string manualSql = null,
             string instruction = null,
             string? mapLayer = null,
             string? manualTemplate = null)
        {
            bool isMap = string.Equals(chartType, "map", StringComparison.OrdinalIgnoreCase);
            var layer = isMap ? (mapLayer ?? "points").ToLowerInvariant() : null;
            bool IsCoord(DimensionInfo d) => System.Text.RegularExpressions.Regex.IsMatch(d?.SqlAlias ?? d?.Id ?? "", @"(?i)(^|[_|])(lat|latitude|lon|lng|long|longitude)$");
            // 1. Infer Strategy (Visual Intent & Data Contract)
            var visualPattern = InferPatternFromChartType(chartType);
            var dataContract = BuildDataContract(visualPattern, dims, metrics);

            List<SqlGenerationPayload> sqlPayloads;
            string? sqlBrief = null; // the instruction for the SQL writer: never shown as the widget's caption

            // 2. Resolve board-level filters for this widget
            var filterCandidates = ResolveFiltersForWidget(context, dims, metrics);

            // 3. Determine SQL Source
            if (!string.IsNullOrWhiteSpace(manualSql))
            {
                sqlPayloads = new List<SqlGenerationPayload>
                {
                    new SqlGenerationPayload
                    {
                        SuggestionTitle = title,
                        Sql = manualSql,
                        // board filter tokens kept for later filtering (a level-of-detail query is written with them)
                        SqlTemplate = manualTemplate ?? manualSql,
                        Description = "Manual Query Execution",
                        LayoutRole = (chartType == "kpi" || chartType == "gauge") ? "Hero" : "Driver",
                        VisualPattern = visualPattern,
                        DataContract = dataContract,
                        Metrics = metrics,
                        Dimensions = dims
                    }
                };
            }
            else
            {
                var promptBuilder = $"Generate a '{chartType}' widget titled '{title}'. ";
                if (metrics.Any()) promptBuilder += $"Calculate metrics: {string.Join(", ", metrics.Select(m => m.Name))}. ";
                if (dims.Any()) promptBuilder += $"Group by: {string.Join(", ", dims.Select(d => d.Name))}. ";
                // the business user's own words for this widget ("make it monthly", "top 10 airports only")
                if (!string.IsNullOrWhiteSpace(instruction))
                    promptBuilder += $"The user asked for this change: \"{instruction.Trim()}\". Apply it to the query. ";
                promptBuilder += "Ensure SQL is optimized for the requested Visual Pattern.";
                sqlBrief = promptBuilder;

                var suggestion = new DashboardSuggestion
                {
                    Title = title,
                    Description = promptBuilder,
                    Prompt = promptBuilder,
                    VisualPattern = visualPattern,
                    DataContract = dataContract,
                    LayoutRole = (chartType == "kpi" || chartType == "gauge") ? "Hero" : "Driver",
                    Dimensions = dims,
                    Metrics = metrics,
                    AnalysisType = "Custom",
                    GlobalFilterCandidates = filterCandidates
                };

                // a map always gets its coordinates (through the location's lookup when it has one); with none
                // anywhere in reach it is drawn as a ranking instead of a map of guessed points
                if (string.Equals(chartType, "seatmap", StringComparison.OrdinalIgnoreCase) || (isMap && layer is "regions" or "flows"))
                {
                    await _metricViews.EnsureAsync(context);
                    var brief = global::Valuepulse.Backend.Agents.Tools.Helpers.GeoWidgets.Prepare(suggestion, context, chartType.ToLowerInvariant(), layer);
                    suggestion.Prompt += brief; suggestion.Description += brief; sqlBrief = suggestion.Prompt;
                    dims = suggestion.Dimensions;
                    if (layer == "flows") suggestion.VisualPattern = "Geospatial";
                }
                else if (isMap)
                {
                    await _metricViews.EnsureAsync(context);
                    DashboardAgent.EnforceMapCoordinates(new List<DashboardSuggestion> { suggestion }, context);
                    if (suggestion.VisualPattern == "Ranking") chartType = "bar";
                    dims = suggestion.Dimensions;
                }

                sqlPayloads = await _sqlGenerationTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "suggestions", new List<DashboardSuggestion> { suggestion } }
                }, context) as List<SqlGenerationPayload>;
            }

            // 4. Execution
            var execResults = await _parallelExecutionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "queries", sqlPayloads }
            }, context) as List<ExecutedQueryContext>;

            // 5. Stamp user's explicit chart type + pattern onto results
            foreach (var res in execResults)
            {
                res.QueryResult.RecommendedChartType = chartType.ToLowerInvariant();
                res.VisualPattern = visualPattern;
                res.DataContract = dataContract;
            }

            // 6. Deterministic Chart Selection (replaces LLM-based VisualIntelligenceTool)
            var intelligentContexts = await _chartSelectionTool.ExecuteWithContextAsync(execResults, context)
                                          as List<ExecutedQueryContext> ?? execResults;

            // 7. View Hydration (KPI, Map, Chart, Table are all handled natively)
            await context.ReportProgressAsync("Mapping Data Views", "working", null);
            var hydratedComponents = await _viewHydrationTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "query_contexts", intelligentContexts },
            }, context) as List<ChartComponent>;

            var result = hydratedComponents.FirstOrDefault();
            if (result == null)
            {
                // say why: the database's own message when the query failed (a field that isn't on the table, a type error)
                var failed = execResults?.Select(r => r?.QueryResult).FirstOrDefault(q => q != null && !q.Success && !string.IsNullOrWhiteSpace(q.ErrorMessage));
                if (failed != null)
                    throw new InvalidOperationException("The widget's query failed: " + (failed.ErrorMessage.Length > 300 ? failed.ErrorMessage[..300] + "…" : failed.ErrorMessage));
                throw new InvalidOperationException("Pipeline produced no visualization.");
            }
            // the caption falls back to the suggestion's description, which here is the SQL instruction
            if (sqlBrief != null && (result.Insight == sqlBrief || result.Insight?.StartsWith("Generate a '") == true)) result.Insight = null;
            // the manual path's internal label is not a finding
            if (result.Insight == "Manual Query Execution") result.Insight = null;
            if (sqlBrief != null && (result.Description == sqlBrief || result.Description?.StartsWith("Generate a '") == true)) result.Description = null;

            var sourceContext = intelligentContexts.FirstOrDefault(c => c.QueryResult.Title == result.Title)
                    ?? intelligentContexts.First();

            if (sourceContext.Directive != null)
            {
                result.InternalConfig = MapDirectiveToConfig(sourceContext.Directive);
            }

            return result;
        }

        /// <summary>
        /// Resolves which board-level global filters apply to this widget by matching
        /// the filter's SemanticTarget.TableName against the widget's source tables.
        /// </summary>
        /// <summary>
        /// The widget query when one of its fields holds a level of detail ({FIXED …}): written deterministically
        /// (CalcFormula.LodQuery) on the widget's table, with the board's filters on that table as tokens. Fields from
        /// other tables (metric-view joins) can't be combined with a level of detail yet.
        /// </summary>
        private (string Sql, string Template)? LodWidgetQuery(OrchestrationContext context, string? semantic, List<DimensionInfo> dims, List<MetricInfo> metrics)
        {
            if (!dims.Any(d => CalcFormula.HasLod(d.Expression)) && !metrics.Any(m => CalcFormula.HasLod(m.Expression))) return null;
            var home = semantic?.StartsWith(MetricView.Prefix) == true ? semantic[MetricView.Prefix.Length..] : semantic;
            var table = context.ScopedMetadata?.FirstOrDefault(t => t.TableVertex != null && (t.TableVertex.Id == home || t.TableVertex.Key == home || "Table/" + t.TableVertex.Key == home))
                        ?? throw new HubException("Choose the dataset of the FIXED field for this widget.");
            bool Same(string? id) => string.IsNullOrEmpty(id) || id == home || id == table.TableVertex.Id || id == table.TableVertex.Key || id == "Table/" + table.TableVertex.Key;
            if (dims.Any(d => d.Join != null || !Same(d.SourceTableId)) || metrics.Any(m => !Same(m.SourceTableId)))
                throw new HubException("A FIXED field can be combined only with fields of its own table for now; remove the fields from other tables.");
            var dialect = global::ValuePulse.Backend.Connectors.SqLGlot.SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection?.PlatformName ?? "databricks") ?? "databricks";
            var from = SqlIdentifierHelper.BuildQuotedFullName(table.TableVertex, dialect);
            string Expr(string? expression, string name) => string.IsNullOrWhiteSpace(expression) ? SqlIdentifierHelper.FormatColumnIdentifier(name, dialect) : expression!;
            var fields = dims.Select(d => new CalcFormula.LodField(d.SqlAlias, Expr(d.Expression, d.Name), false,
                    System.Text.RegularExpressions.Regex.IsMatch(d.Type ?? "", "date|time", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                .Concat(metrics.Select(m => new CalcFormula.LodField(m.SqlAlias, Expr(m.Expression, m.Name), true, false))).ToList();
            // the board's filters on this table, as the same tokens the other widgets use
            var filters = ResolveFiltersForWidget(context, dims, metrics)
                .Where(f => f.SemanticTarget != null && (Same(f.SemanticTarget.TableId) || string.Equals(f.SemanticTarget.TableName, table.TableVertex.FullName, StringComparison.OrdinalIgnoreCase)))
                .Where(f => !(f.SemanticTarget.ColumnName ?? "").Contains("OVER", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var clauses = filters.Select(f =>
            {
                var col = f.SemanticTarget.ColumnName ?? "";
                var colRef = col.Contains('(') || col.Contains(' ') ? col : SqlIdentifierHelper.FormatColumnIdentifier(col, dialect);
                return $"({{{{{f.Id}_ACTIVE}}}} = 0 OR {colRef} IN ({{{{{f.Id}_VALUES}}}}))";
            }).ToList();
            var template = CalcFormula.LodQuery(from, fields, clauses, dialect);
            var sql = TokenReplacementService.HydrateTokens(template, filters, new Dictionary<string, List<string>>());
            _logger.LogInformation("LOD widget query: {Sql}", sql);
            return (sql, template);
        }

        private List<GlobalFilterDefinition> ResolveFiltersForWidget(
            OrchestrationContext context,
            List<DimensionInfo> dims,
            List<MetricInfo> metrics)
        {
            var candidates = context?.Board?.GlobalFilterCandidates;
            if (candidates == null || !candidates.Any()) return new List<GlobalFilterDefinition>();

            var widgetTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var sourceTableId in dims.Select(d => d.SourceTableId).Concat(metrics.Select(m => m.SourceTableId)).Where(id => !string.IsNullOrEmpty(id)))
            {
                var meta = context.ScopedMetadata?.FirstOrDefault(t =>
                    t.TableVertex.Key == sourceTableId ||
                    t.TableVertex.Id == sourceTableId ||
                    string.Equals(t.TableVertex.FullName, sourceTableId, StringComparison.OrdinalIgnoreCase));

                if (meta != null) widgetTableNames.Add(meta.TableVertex.FullName);

                if (context.VirtualQueryDefinitions != null && context.VirtualQueryDefinitions.ContainsKey(sourceTableId))
                    widgetTableNames.Add(sourceTableId);
            }

            if (!widgetTableNames.Any()) return candidates.ToList();

            return candidates
                .Where(gf => gf.SemanticTarget != null &&
                             !string.IsNullOrEmpty(gf.SemanticTarget.TableName) &&
                             widgetTableNames.Contains(gf.SemanticTarget.TableName))
                .ToList();
        }

        private string InferPatternFromChartType(string type)
        {
            return type.ToLowerInvariant() switch
            {
                "scatter" or "bubble" => "Correlation",
                "sankey" => "Flow",
                "sunburst" or "treemap" => "Hierarchy",
                "map" => "Geospatial",
                "line" or "area" => "Trend",
                "pie" or "donut" or "waterfall" or "seatmap" => "Composition",
                "histogram" or "boxplot" => "Distribution",
                "candlestick" => "Financial",
                "kpi" or "gauge" => "Scalar",
                _ => "Ranking"
            };
        }

        private VisualDataContract BuildDataContract(string pattern, List<DimensionInfo> dims, List<MetricInfo> metrics)
        {
            var contract = new VisualDataContract();

            switch (pattern)
            {
                case "Correlation":
                    contract.EntityDimension = dims.FirstOrDefault();
                    if (metrics.Count > 0) contract.XAxisMetric = metrics[0];
                    if (metrics.Count > 1) contract.YAxisMetric = metrics[1];
                    if (metrics.Count > 2) contract.SizeMetric = metrics[2];
                    break;

                case "Flow":
                    if (dims.Count > 0) contract.SourceDimension = dims[0];
                    if (dims.Count > 1) contract.TargetDimension = dims[1];
                    if (metrics.Count > 0) contract.WeightMetric = metrics[0];
                    break;

                case "Hierarchy":
                    contract.HierarchyDimensions = dims;
                    break;
            }
            return contract;
        }

        private string CreateSlug(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "col_" + Guid.NewGuid().ToString().Substring(0, 8);
            var slug = System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');
            return string.IsNullOrEmpty(slug) ? "col_" + Guid.NewGuid().ToString().Substring(0, 8) : slug;
        }

        private WidgetConfig MapDirectiveToConfig(VisualDirective directive)
        {
            return new WidgetConfig
            {
                ChartType = directive.ChartType,
                ColorSentiment = directive.ColorSentiment,
                FeatureFlags = directive.FeatureFlags ?? new List<string>(),
                FormatRules = directive.FormatRules ?? new Dictionary<string, string>(),
                AxisMapping = new ConfigAxisMapping
                {
                    X = directive.AxisMapping?.XAxisColumn,
                    Y = directive.AxisMapping?.YAxisColumns ?? new List<string>(),
                    Series = directive.AxisMapping?.SeriesColumn,
                    Size = directive.AxisMapping?.SizeColumn
                }
            };
        }


        //helper for source hydration
        /// <summary>
        /// Iterates over a list of SourceRecords and replaces raw Entity IDs with hydrated objects (ProductLight, etc.)
        /// </summary>
        private async Task HydrateSourcesAsync(IEnumerable<SourceRecord> sources)
        {
            if (sources == null) return;

            foreach (var source in sources)
            {
                // Check if "entity" exists and hasn't been hydrated yet (is still a primitive/string)
                if (source.TryGetValue("from", out var fromObj) &&
     source.TryGetValue("entity", out var entityObj) &&
     (entityObj is JsonElement || entityObj is string || entityObj is long || entityObj is int))
                {
                    var from = fromObj?.ToString();
                    var entityId = entityObj?.ToString();

                    // Call the service to get the full Product/Query object
                    var hydratedEntity = await _resourceMappingService.HydrateSourceEntityAsync(from, entityId);

                    // Replace the raw JsonElement with the full C# object
                    source["entity"] = hydratedEntity;
                }
            }
        }
    }

     
}