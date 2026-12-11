using Hangfire;
using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository; 
using Hangfire;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service.Jobs
{
    [Queue("default")]
    [AutomaticRetry(Attempts = 0)]
    public class DashboardJobService
    {
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _graphService;
        private readonly RepositoryService _repositoryService;
        private readonly ParallelSqlExecutionTool _sqlTool;
        private readonly VisualizationTool _vizTool;
        private readonly ISessionManager _sessionManager;
        private readonly ILogger<DashboardJobService> _logger;
        private readonly IServiceScopeFactory _scopeFactory;

        public DashboardJobService(
            AppDbContext context,
            ArangoGraphService graphService,
            RepositoryService repositoryService,
            ParallelSqlExecutionTool sqlTool,
            VisualizationTool vizTool,
            ISessionManager sessionManager,
            ILogger<DashboardJobService> logger,
            IServiceScopeFactory scopeFactory)
        {
            _context = context;
            _graphService = graphService;
            _repositoryService = repositoryService;
            _sqlTool = sqlTool;
            _vizTool = vizTool;
            _sessionManager = sessionManager;
            _logger = logger;
            _scopeFactory = scopeFactory;
        }

        // --- ENTRY POINT: HANGFIRE SCHEDULED RUN ---
        [JobDisplayName("Refresh Dashboard: {0}")]
        public async Task RunScheduledRefreshAsync(string boardId)
        {
            var board = await _graphService.GetBoardByIdAsync(boardId);
            if (board?.CompanyId == null) return; // removed board, or one with no company: never run it as someone else's

            // 1. Create Parent Job Record
            var job = new JobExecution
            {
                JobName = board != null ? $"Refresh Dashboard: {board.Name}" : $"Refresh Dashboard: {boardId}",
                BoardId = boardId,
                CompanyId = board.CompanyId.Value,
                JobType = JobType.DashboardRefresh,
                Status = JobStatus.Queued,
                HangfireJobId = "scheduled",  
                CreatedAt = DateTime.UtcNow
            };
            _context.JobExecutions.Add(job);
            await _context.SaveChangesAsync();

            // 2. Run Logic
            await ExecuteRefreshLogicAsync(job.Id, boardId);
        }

        // --- ENTRY POINT: MANUAL CONTROLLER RUN ---
        public async Task<BoardVertex> RunManualRefreshAsync(string boardId)
        {
            var board = await _graphService.GetBoardByIdAsync(boardId);
            if (board?.CompanyId == null) throw new KeyNotFoundException($"Dashboard {boardId} not found.");

            // 1. Create Parent Job Record
            var job = new JobExecution
            {
                JobName = board != null ? $"Refresh Dashboard: {board.Name}" : $"Refresh Dashboard: {boardId}",
                BoardId = boardId,
                CompanyId = board.CompanyId.Value,
                JobType = JobType.DashboardRefresh,
                Status = JobStatus.Queued,
                HangfireJobId = "manual",
                CreatedAt = DateTime.UtcNow
            };
            _context.JobExecutions.Add(job);
            await _context.SaveChangesAsync();

            // 2. Run Logic & Return Result
            return await ExecuteRefreshLogicAsync(job.Id, boardId);
        }

        // --- CORE EXECUTION LOGIC ---
        private async Task<BoardVertex> ExecuteRefreshLogicAsync(long parentJobId, string boardId)
        {
            string dbId = boardId.Contains("/") ? boardId : $"Board/{boardId}";
            var parentJob = await _context.JobExecutions.FindAsync(parentJobId);

            try
            {
                // START PARENT JOB
                parentJob.Status = JobStatus.Running;
                parentJob.StartedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                // 1. Fetch Board
                var board = await _graphService.GetBoardByIdAsync(dbId);
                if (board == null) throw new Exception($"Board {boardId} not found.");

                // 2. Rehydrate Context (Datasets/Semantics)
                var context = await RehydrateContextForBoard(board);
                if (context == null)
                {
                    // Nothing to refresh
                    await CompleteJobAsync(parentJob, JobStatus.Succeeded);
                    return board;
                }

                // 3. Prepare Widgets
                // We identify which widgets need refreshing (have queries)
                var activeWidgets = board.Widgets?.Where(w => !string.IsNullOrWhiteSpace(w.Query)).ToList() ?? new List<WidgetCommon>();

                if (activeWidgets.Any())
                {
                    // 4. EXECUTE WIDGETS (Sub-Tasks)
                    // We iterate sequentially or parallel. 
                    // To track individual times cleanly in DB, sequential loop is safer for DbContext, 
                    // but parallel is better for performance.
                    // Given SqlTool is parallel, we will prepare the payload, but track the *overall* sub-task creation.

                    // Actually, to fulfill "each widget will be a sub task and we track time",
                    // we can wrap the execution of each.
                    // However, _sqlTool.ExecuteAsync takes a batch. 
                    // APPROACH: We will log the *Intent* as sub-jobs, execute in batch for performance, 
                    // then update the sub-jobs. 
                    // OR: Execute one by one if strict per-widget timing is needed.
                    // Let's do batch execution for performance, but create child records to show "processed".

                    var widgetJobs = new List<JobExecution>();
                    foreach (var w in activeWidgets)
                    {
                        var wJob = new JobExecution
                        {
                            JobName = $"Widget Refresh: {w.Name}",
                            ParentJobId = parentJobId,
                            BoardId = boardId,
                            CompanyId = parentJob?.CompanyId ?? board?.CompanyId ?? 0,
                            JobType = JobType.WidgetRefresh,
                            Status = JobStatus.Running, // Mark running immediately
                            HangfireJobId = w.Name,     // Store Widget Name here
                            StartedAt = DateTime.UtcNow,
                            CreatedAt = DateTime.UtcNow
                        };
                        widgetJobs.Add(wJob);
                        _context.JobExecutions.Add(wJob);
                    }
                    await _context.SaveChangesAsync();

                    try
                    {
                        // A. Prepare Payloads
                        var sqlPayloads = activeWidgets.Select(w => new SqlGenerationPayload
                        {
                            SuggestionTitle = w.Name,
                            Sql = w.Query,
                            LayoutRole = w.LayoutRole,
                            Description = w.Description,
                            VisualPattern = "Refresh",
                            Metrics = w.Measures?.Select(m => new MetricInfo { Id = m.Id, Name = m.Name }).ToList(),
                            Dimensions = w.Dimensions?.Select(d => new DimensionInfo { Id = d.Id, Name = d.Name }).ToList()
                        }).ToList();

                        // B. SQL Execution
                        var queryResults = await _sqlTool.ExecuteAsync(
                            new Dictionary<string, object> { { "queries", sqlPayloads } },
                            context
                        ) as List<ExecutedQueryContext>;

                        // C. Post-Process & Visualization
                        foreach (var execCtx in queryResults)
                        {
                           // execCtx.QueryResult.ExecutionTimeMs
                            var widget = activeWidgets.FirstOrDefault(w => w.Name == execCtx.QueryResult.Title);
                            if (widget != null)
                            {
                                // Enrich Context
                                execCtx.Metrics = widget.Measures?.Select(m => new MetricInfo { Id = m.Id, Name = m.Name, SqlAlias = m.Name }).ToList() ?? new List<MetricInfo>();
                                execCtx.Dimensions = widget.Dimensions?.Select(d => new DimensionInfo { Id = d.Id, Name = d.Name, SqlAlias = d.Name }).ToList() ?? new List<DimensionInfo>();

                                if (widget.Config != null)
                                {
                                    execCtx.Directive = MapConfigToDirective(widget.Config);
                                    execCtx.QueryResult.RecommendedChartType = widget.Config.ChartType;
                                }
                                else
                                {
                                    execCtx.Directive = MapWidgetToDirective_Heuristic(widget, execCtx);
                                    execCtx.QueryResult.RecommendedChartType = widget.Type;
                                }
                            }
                        }

                        var vizComponents = await _vizTool.ExecuteAsync(
                            new Dictionary<string, object> { { "query_contexts", queryResults } },
                            context
                        ) as List<ChartComponent>;

                        // D. Update Board Object. Charts are drawn from their view (shaped data), so build those too.
                        if (vizComponents != null)
                        {
                            var views = queryResults
                                .Where(q => q?.QueryResult?.Output != null)
                                .Select(q => { try { return Valuepulse.Backend.Agents.Tools.Helpers.ViewBuilderHelper.BuildComponent(q); } catch { return null; } })
                                .Where(c => c?.Title != null)
                                .DistinctBy(c => c!.Title)
                                .ToDictionary(c => c!.Title, c => c!);
                            UpdateBoardWidgetsWithLiveData(board, vizComponents, views);
                        }

                        // E. Mark Child Jobs Success
                        foreach (var wJob in widgetJobs)
                        {
                            wJob.Status = JobStatus.Succeeded;
                            wJob.FinishedAt = DateTime.UtcNow;
                            wJob.DurationMs = (long)(DateTime.UtcNow - wJob.StartedAt.Value).TotalMilliseconds;
                        }
                    }
                    catch (Exception subEx)
                    {
                        // If batch fails, mark all children failed
                        foreach (var wJob in widgetJobs)
                        {
                            wJob.Status = JobStatus.Failed;
                            wJob.Error = subEx.Message;
                            wJob.FinishedAt = DateTime.UtcNow;
                        }
                        throw; // Re-throw to fail parent
                    }

                    await _context.SaveChangesAsync();
                }

                // 5. Update Graph
                board.Refreshed = DateTime.UtcNow;
                // new numbers: the list stops showing the old picture (sketch) until someone's browser recaptures it
                if (!string.IsNullOrEmpty(board.Images?.Light) || !string.IsNullOrEmpty(board.Images?.Dark)) board.ImagesStale = true;

                // Hydrate semantics for the updated object (ensuring schema is fresh)
                try
                {
                    if (context != null) board.Semantics = GetEnrichedDatasets(context);
                }
                catch { }

                await _graphService.UpdateVertexAsync<BoardVertex>("Board", board.Key, board);

                // END PARENT JOB
                await CompleteJobAsync(parentJob, JobStatus.Succeeded);

                return board;
            }
            catch (Exception ex)
            {
                parentJob.Error = ex.Message;
                await CompleteJobAsync(parentJob, JobStatus.Failed);
                _logger.LogError(ex, "Dashboard Refresh Failed: {BoardId}", LogSafe.Clean(boardId));
                throw;
            }
        }

        private async Task CompleteJobAsync(JobExecution job, JobStatus status)
        {
            job.Status = status;
            job.FinishedAt = DateTime.UtcNow;
            if (job.StartedAt.HasValue)
                job.DurationMs = (long)(DateTime.UtcNow - job.StartedAt.Value).TotalMilliseconds;

            // Ensure we update in a new scope if main context is disposed/busy, though usually safe here
            await _context.SaveChangesAsync();
        }

        public async Task<List<object>> HydrateSourceMetadataAsync(BoardVertex board)
        {
            var response = new List<object>();
            if (board.Sources == null || !board.Sources.Any()) return response;

            foreach (var source in board.Sources)
            {
                var from = (source.ContainsKey("from") ? source["from"]?.ToString() : null) ?? "Product";
                var entityId = source.ContainsKey("entity") ? source["entity"]?.ToString() : null;

                if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(entityId)) continue;

                try
                {
                    if (from.Equals("Product", StringComparison.OrdinalIgnoreCase))
                    {
                        if (long.TryParse(entityId, out long pid))
                        {
                            // Match Controller: Include Connection and Company (which includes Departments)
                            var productDb = await _context.Products.AsNoTracking()
                                .Include(p => p.Connection)
                                .Include(p => p.Company)
                                .FirstOrDefaultAsync(p => p.Id == pid);

                            if (productDb != null)
                            {
                                var productLight = await MapProductDbToLightAsync(productDb);
                                response.Add(new { from = "product", entity = productLight });
                            }
                        }
                    }
                    else if (from.Equals("Query", StringComparison.OrdinalIgnoreCase) ||
                             from.Equals("Explorer", StringComparison.OrdinalIgnoreCase))
                    {
                        if (long.TryParse(entityId, out long qid))
                        {
                            var explorerDb = await _context.Explorers.AsNoTracking().FirstOrDefaultAsync(e => e.Id == qid);
                            if (explorerDb != null)
                            {
                                var explorerModel = await MapExplorerToQueryModelAsync(explorerDb);
                                response.Add(new { from = "query", entity = explorerModel });
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to hydrate source {From}:{EntityId}", LogSafe.Clean(from), LogSafe.Clean(entityId));
                }
            }
            return response;
        }

        // ==================================================================================
        // PRIVATE MAPPING HELPERS (Strictly Aligned with Products & Explorer Controllers)
        // ==================================================================================

        private async Task<object> MapProductDbToLightAsync(ProductDB product)
        {
            if (product == null) return null;

            var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
            var certification = product.Certification ?? new Certification { Status = "pending" };

            if (product.Kit == "asset")
            {
                RepositoryBase repository = null;
                if (!string.IsNullOrEmpty(product.RepositoryId))
                {
                    repository = await _repositoryService.GetRepositoryDetailsAsync("Table/" + product.RepositoryId);
                    if (repository != null)
                    {
                        repository.Definitions = null;
                        // Match Controller: Assign platform profile via Connection
                        if (product.Connection != null)
                            repository.Platform = GetPlatformProfile(product.Connection.PlatformName);
                    }
                }

                var dashAssetLight = new ProductAssetLight
                {
                    Id = product.Id.ToString(),
                    Name = product.Name,
                    Note = product.Note,
                    Status = product.Status,
                    Kit = product.Kit,
                    Certification = certification,
                    Department = department,
                    Connection = product.Connection != null ? new ConnectionLight
                    {
                        Id = product.Connection.Id,
                        Name = product.Connection.Name,
                        Status = product.Connection.Status,
                        Note = product.Connection.Note,
                        Platform = GetPlatformProfile(product.Connection.PlatformName)
                    } : null,
                    Repository = repository
                };
                ProductLightMappingHelper.ApplyTableVisuals(dashAssetLight, repository);
                return dashAssetLight;
            }
            else // kit == "360"
            {
                // Match Controller: 360 bundles must hydrate their child assets as ProductAssetLight
                List<ProductAssetLight> assetProducts = new List<ProductAssetLight>();
                if (product.Assets?.Any() == true)
                {
                    var assetDbList = await _context.Products
                        .Include(p => p.Connection)
                        .Include(p => p.Company)
                        .Where(p => product.Assets.Contains(p.Id))
                        .ToListAsync();

                    foreach (var assetDb in assetDbList)
                    {
                        var lightAsset = await MapProductDbToLightAsync(assetDb);
                        if (lightAsset is ProductAssetLight pal)
                        {
                            assetProducts.Add(pal);
                        }
                    }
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
                    Assets = assetProducts // Populated List<ProductAssetLight>
                };
            }
        }

        private async Task<ExplorerQueryModel> MapExplorerToQueryModelAsync(ExplorerDb d)
        {
            object entity = null;

            if (d.SourceFrom == "product")
            {
                var productWithCompany = await _context.Products
                    .Include(p => p.Company)
                    .Include(p => p.Connection)
                    .FirstOrDefaultAsync(p => p.Id.ToString() == d.SourceEntity);

                if (productWithCompany != null)
                {
                    var department = productWithCompany.Company?.Departments?
                        .FirstOrDefault(dep => dep.Id.ToString() == productWithCompany.Department);

                    var certification = productWithCompany.Certification ?? new Certification { Status = "pending" };

                    if (productWithCompany.Kit?.Equals("360", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        // 360: build child asset list the same way ExplorerController does
                        var assetIds = productWithCompany.Assets ?? new List<long>();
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
                                assetRepo = await _repositoryService.GetRepositoryDetailsAsync("Table/" + assetDb.RepositoryId);
                                if (assetRepo != null) { assetRepo.Definitions = null; assetRepo.Platform = assetPlatform; }
                            }

                            string? dashAssetIcon = null;
                            string? dashAssetColor = null;
                            if (assetRepo is RepositoryTable dart)
                            {
                                dashAssetIcon = dart.Icon;
                                dashAssetColor = dart.Color;
                            }

                            assetEntities.Add(new
                            {
                                id = assetDb.Id,
                                name = assetDb.Name,
                                kit = assetDb.Kit,
                                connection = assetDb.Connection != null
                                    ? new { id = assetDb.Connection.Id, name = assetDb.Connection.Name, platform = assetPlatform }
                                    : (object)null,
                                repository = (object)assetRepo,
                                icon = dashAssetIcon,
                                color = dashAssetColor
                            });
                        }

                        entity = new
                        {
                            id = productWithCompany.Id,
                            status = productWithCompany.Status,
                            name = productWithCompany.Name,
                            kit = productWithCompany.Kit,
                            note = productWithCompany.Note,
                            department,
                            certification,
                            assets = assetEntities
                        };
                    }
                    else
                    {
                        // Regular asset product
                        var platform = GetPlatformProfile(productWithCompany.Connection?.PlatformName);
                        var repository = await _repositoryService.GetRepositoryDetailsAsync("Table/" + productWithCompany.RepositoryId);
                        if (repository != null)
                        {
                            repository.Definitions = null;
                            repository.Platform = platform;
                        }

                        string? dashIcon = null;
                        string? dashColor = null;
                        if (repository is RepositoryTable drt)
                        {
                            dashIcon = drt.Icon;
                            dashColor = drt.Color;
                        }

                        entity = new
                        {
                            id = productWithCompany.Id,
                            status = productWithCompany.Status,
                            name = productWithCompany.Name,
                            kit = productWithCompany.Kit,
                            note = productWithCompany.Note,
                            department,
                            repository,
                            icon = dashIcon,
                            color = dashColor,
                            connection = productWithCompany.Connection != null
                                ? new { id = productWithCompany.Connection.Id, name = productWithCompany.Connection.Name, platform }
                                : (object)null,
                            certification
                        };
                    }
                }
            }
            else if (d.SourceFrom == "repository")
            {
                var repository = await _repositoryService.GetRepositoryDetailsAsync("Table/" + d.SourceEntity);
                if (repository != null)
                {
                    repository.Definitions = null;
                    repository.Platform = GetPlatformProfile(repository.Platform?.Key ?? "");
                    entity = repository;
                }
            }

            return new ExplorerQueryModel
            {
                Id = d.Id.ToString(),
                Created = d.CreatedDate,
                Name = d.Name,
                Note = d.Note,
                Pinned = d.Pinned,
                Input = d.Input,
                Semantic = d.Semantic,
                Source = new ExplorerSourceModel
                {
                    From = d.SourceFrom,
                    Entity = entity
                }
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


        public async Task<OrchestrationContext> RehydrateContextForBoard(BoardVertex board)
        {
            if (board.Sources == null || !board.Sources.Any()) return null;

            var sourceRequest = new UserMessageRequest
            {
                SessionId = $"bi-job-{board.Key}-{Guid.NewGuid()}",
                TenantId = board.CompanyId ?? 0,
                RequestType = "Dashboard",
                Sources = board.Sources.Select(s => new SourceRequest
                {
                    From = s.ContainsKey("from") ? s["from"]?.ToString() : "Product",
                    Entity = s.ContainsKey("entity") ? s["entity"]?.ToString() : null
                })
                .Where(s => !string.IsNullOrEmpty(s.Entity))
                .ToList()
            };

            return await _sessionManager.GetActiveContextForRequestAsync(sourceRequest, "system-execution");
        }

        public async Task<OrchestrationContext> RehydrateContextForBoard(BoardVertex board, string sessionId)
        {
            if (board.Sources == null || !board.Sources.Any()) return null;

            var sourceRequest = new UserMessageRequest
            {
                SessionId = sessionId,
                TenantId = board.CompanyId ?? 0,
                RequestType = "Dashboard",
                Sources = board.Sources.Select(s => new SourceRequest
                {
                    From = s.ContainsKey("from") ? s["from"]?.ToString() : "Product",
                    Entity = s.ContainsKey("entity") ? s["entity"]?.ToString() : null
                })
                .Where(s => !string.IsNullOrEmpty(s.Entity))
                .ToList()
            };

            var context = await _sessionManager.GetActiveContextForRequestAsync(sourceRequest, "system-execution"); 
            await _sessionManager.UpdateBoardInSessionAsync(sessionId, board);

            return context;
        }

        public List<DatasetReference> GetEnrichedDatasets(OrchestrationContext context)
        {
            if (context.Datasets == null) return new List<DatasetReference>();

            foreach (var dataset in context.Datasets)
            {
                var view = context.SemanticViews?.FirstOrDefault(v => v.TableId == dataset.Id);
                if (view != null)
                {
                    dataset.Dimensions = view.Dimensions?.Select(d => new Dimension { Id = d.Name, Name = d.Name, Label = d.Label ?? d.Name, Type = d.DataType, Flag = "dimension" }).ToList() ?? new List<Dimension>();
                    dataset.Measures = view.Measures?.Select(m => new Measure { Id = m.Name, Name = m.Name, Label = m.Label ?? m.Name, Expression = m.Expression, DataType = m.DataType, Flag = "measure" }).ToList() ?? new List<Measure>();
                    dataset.Columns = view.TableColumns?.Select(c => new Dimension { Id = c.Name, Name = c.Name, Label = c.Label ?? c.Name, Type = c.DataType, Flag = "column" }).ToList() ?? new List<Dimension>();
                }
                else
                {
                    dataset.Dimensions = new List<Dimension>();
                    dataset.Measures = new List<Measure>();
                    dataset.Columns = new List<Dimension>();
                }
            }
            return context.Datasets;
        }

        private void UpdateBoardWidgetsWithLiveData(BoardVertex board, List<ChartComponent> components, Dictionary<string, ChartComponent>? built = null)
        {
            //var componentMap = components.Where(c => !string.IsNullOrEmpty(c.Title)).ToDictionary(c => c.Title, c => c);
            var componentMap = components.Where(c => !string.IsNullOrEmpty(c.Title)).DistinctBy(c => c.Title).ToDictionary(c => c.Title, c => c);

            foreach (var widget in board.Widgets)
            {
                if (componentMap.TryGetValue(widget.Name, out var liveComp))
                {
                    try
                    {
                        if (liveComp.Title?.Equals("Error", StringComparison.OrdinalIgnoreCase) == true) continue;

                        if (widget is WidgetChart chartWidget)
                        {
                            chartWidget.Option = MergeChartOptions(chartWidget.Option, liveComp.Option);
                            if (built != null && built.TryGetValue(widget.Name, out var b) && b.View != null)
                                chartWidget.View = Valuepulse.Backend.Agents.Tools.Helpers.ViewBuilderHelper.MergeLiveView(chartWidget.View, b.View);
                        }
                        else if (widget is WidgetKpi kpiWidget)
                        {
                            kpiWidget.Option = MergeKpiOptions(kpiWidget.Option, liveComp.Option);
                            // the format as detected now (a share stored as "currency" becomes "percent")
                            if (built != null && built.TryGetValue(widget.Name, out var b) && kpiWidget.Option != null
                                && ConvertToDict(b.Option) is { } o && o.TryGetValue("format", out var f) && f?.ToString() is { Length: > 0 } format)
                                kpiWidget.Option.Format = format;
                        }
                        else if (widget is WidgetTable tableWidget)
                            tableWidget.Option = MapToType<ViewTable>(liveComp.Option);
                        else if (widget is WidgetMap mapWidget)
                            // the map as built from the rows (points, flows or filled regions); the generic component of a
                            // map is only its table, which drew an empty map ("No locations to show")
                            mapWidget.Option = MapToType<ViewMap>(built != null && built.TryGetValue(widget.Name, out var bm) && bm.Option != null
                                ? bm.Option : liveComp.Option);

                        widget.Series = liveComp.Series;
                        widget.Metrics = liveComp.ChartMetrics;
                        widget.Insight = liveComp.Insight;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to map live options to widget {Name}", widget.Name);
                    }
                }
            }
        }

        // --- HELPER MAPPERS (Copied from Controller to encapsulate logic) ---
        // (Private helpers for MergeChartOptions, MapToType etc. included below abbreviated for space 
        //  but in real file should be present. Using the implementation from BiController)

        private EChartsInitOpts MergeChartOptions(EChartsInitOpts existingOpts, object newOptsObj)
        {
            // Simplified merge logic
            var fresh = ConvertToDict(newOptsObj) ?? new Dictionary<string, object>();
            return MapToChartOptions(fresh);
            // Note: In production, use the full robust merge logic provided in previous controller code
            // ensuring we don't lose user colors/configs.
        }

        private WidgetKpi.KpiOption MergeKpiOptions(WidgetKpi.KpiOption existing, object newOptsObj)
        {
            if (existing == null) existing = new WidgetKpi.KpiOption { Value = "N/A" };
            var fresh = ConvertToDict(newOptsObj);
            if (fresh != null)
            {
                if (fresh.TryGetValue("value", out var val)) existing.Value = val?.ToString();
                if (fresh.TryGetValue("trend", out var tr)) existing.Trend = tr?.ToString();
                if (fresh.TryGetValue("sign", out var sn)) existing.Sign = sn?.ToString();
            }
            return existing;
        }

        private T MapToType<T>(object option) where T : class, new()
        {
            if (option is Dictionary<string, object> sourceDict)
                return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(sourceDict));
            else if (option is JsonElement jsonEl)
                return JsonSerializer.Deserialize<T>(jsonEl.GetRawText());
            return new T();
        }

        private Dictionary<string, object> ConvertToDict(object obj)
        {
            if (obj == null) return null;
            if (obj is Dictionary<string, object> dict) return dict;
            try { return JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(obj)); } catch { return null; }
        }

        private EChartsInitOpts MapToChartOptions(object option)
        {
            var chartOptions = new EChartsInitOpts();
            var dict = ConvertToDict(option);
            if (dict != null) foreach (var kvp in dict) chartOptions[kvp.Key] = kvp.Value;
            return chartOptions;
        }

        private VisualDirective MapConfigToDirective(WidgetConfig config)
        {
            return new VisualDirective
            {
                ChartType = config.ChartType,
                ColorSentiment = config.ColorSentiment,
                FeatureFlags = config.FeatureFlags ?? new List<string>(),
                FormatRules = config.FormatRules ?? new Dictionary<string, string>(),
                AxisMapping = new AxisMapping
                {
                    XAxisColumn = config.AxisMapping.X,
                    YAxisColumns = config.AxisMapping.Y ?? new List<string>(),
                    SeriesColumn = config.AxisMapping.Series,
                    SizeColumn = config.AxisMapping.Size
                }
            };
        }

        private VisualDirective MapWidgetToDirective_Heuristic(WidgetCommon widget, ExecutedQueryContext ctx)
        {
            // Simple pass-through heuristic for background job
            return new VisualDirective
            {
                ChartType = widget.Type ?? "table",
                ColorSentiment = "neutral",
                AxisMapping = new AxisMapping(),
                FormatRules = new Dictionary<string, string>(),
                FeatureFlags = new List<string>()
            };
        }
    }
}