using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Session;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Dimension = ValuePulse.Backend.Models.Graph.Semantic.Dimension;
using Measure = ValuePulse.Backend.Models.Graph.Semantic.Measure;

namespace Valuepulse.Backend.Agents.Pipeline
{
    public class SessionManager : ISessionManager
    {
        private readonly IMemoryService _memoryService;
        private readonly AppDbContext _dbContext;
        private readonly ArangoGraphService _arangoGraphService;

        public SessionManager(IMemoryService memoryService, AppDbContext dbContext, ArangoGraphService arangoGraphService)
        {
            _memoryService = memoryService;
            _dbContext = dbContext;
            _arangoGraphService = arangoGraphService;
        }

        /// <summary>
        /// Certified KPIs of each view's table become business metrics on the view ("certified KPI"): PulseIQ's SQL context
        /// always keeps them and research plans prefer them. In-memory only; views are not saved.
        /// </summary>
        /// <summary>Experiments only (ContextLift): false = do not attach certified KPIs.</summary>
        public static bool AttachCertifiedKpis { get; set; } = true;

        private async Task AttachCertifiedKpisAsync(List<SemanticViewVertex> views)
        {
            if (!AttachCertifiedKpis) return;
            foreach (var view in views ?? new())
            {
                var key = (view.TableId ?? "").Split('/').Last();
                if (string.IsNullOrWhiteSpace(key)) continue;
                List<ValuePulse.Backend.Models.Graph.KPIVertex> kpis;
                try
                {
                    kpis = await _arangoGraphService.QueryAsync<ValuePulse.Backend.Models.Graph.KPIVertex>(
                        "FOR t IN Table FILTER t._key == @k FOR kpi IN OUTBOUND t HasKpi FILTER kpi.certified == true RETURN kpi",
                        new Dictionary<string, object> { ["k"] = key });
                }
                catch { continue; }
                view.Measures ??= new();
                foreach (var kpi in kpis.Where(k => !string.IsNullOrWhiteSpace(k.Expression)))
                {
                    var name = System.Text.RegularExpressions.Regex.Replace((kpi.Title ?? "kpi").ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
                    var same = view.Measures.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
                        || string.Equals((m.Expression ?? "").Replace(" ", ""), kpi.Expression.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
                    if (same != null) { same.BusinessSource = "certified KPI"; same.Label ??= kpi.Title; continue; }
                    view.Measures.Add(new Measure
                    {
                        Name = name, Label = kpi.Title, Description = kpi.Description, Expression = kpi.Expression,
                        BusinessSource = "certified KPI", IsValid = true, Synonyms = new List<string>(),
                    });
                }
            }
        }

        public async Task<OrchestrationContext> GetActiveContextForRequestAsync(UserMessageRequest request, string connectionId)
        {
            var sessionState = await _memoryService.GetStateAsync(request.SessionId);

            if (sessionState?.ActiveContext != null && request.RequestType == "Dashboard")
            {
                // Only fast-lane if the sources haven't changed. If they have, fall through
                // to the Dashboard initialization block so the context is rebuilt with the new sources.
                if (!SourcesHaveChanged(request.Sources, sessionState.ActiveContext.Sources))
                {
                    var existingContext = sessionState.ActiveContext;
                    existingContext.ConnectionId = connectionId;
                    ApplyCaller(existingContext, request);
                    return existingContext;
                }
            }

            OrchestrationContext contextToProcess;

            if (sessionState == null || request.RequestType == "Dashboard")
            {
                // ==================================================================================
                // 1. DASHBOARD INITIALIZATION (Mixed Sources)
                // ==================================================================================
                if (request.RequestType == "Dashboard")
                {
                    var semanticViews = new List<SemanticViewVertex>();
                    var metaDatas = new List<TableEmbeddingDto>();
                    var datasets = new List<DatasetReference>();
                    var virtualDefs = new Dictionary<string, string>();
                    var virtualToPhysical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    ConnectionDB activeConnection = null;

                    // Iterate over the sources provided in the CURRENT request
                    if (request.Sources != null)
                    {
                        foreach (var source in request.Sources)
                        {
                            // ----------------------------------------------------------------------
                            // SCENARIO A: VIRTUAL SOURCE (Explorer Query)
                            // ----------------------------------------------------------------------
                            if (source.From == "query" && long.TryParse(source.Entity.ToString(), out var explorerId))
                            {
                                var explorer = await _dbContext.Explorers.FirstOrDefaultAsync(e => e.Id == explorerId);
                                if (explorer != null)
                                {
                                    // Resolve Connection and virtualToPhysical mapping for the explorer's backing source
                                    if (!string.IsNullOrEmpty(explorer.SourceEntity))
                                    {
                                        var explorerSourceFrom = explorer.SourceFrom?.ToLower();

                                        if (explorerSourceFrom == "product" &&
                                            long.TryParse(explorer.SourceEntity, out var sourceProdId))
                                        {
                                            var sourceProd = await _dbContext.Products
                                                .Include(p => p.Connection)
                                                .FirstOrDefaultAsync(p => p.Id == sourceProdId);

                                            if (sourceProd != null)
                                            {
                                                if (sourceProd.Kit?.Equals("360", StringComparison.OrdinalIgnoreCase) == true
                                                    && sourceProd.Assets != null && sourceProd.Assets.Any())
                                                {
                                                    // 360: walk child assets to get connection and first valid repository mapping
                                                    string virtualId360 = $"cte_source_{explorer.Id}";
                                                    foreach (var childAssetId in sourceProd.Assets)
                                                    {
                                                        var childAsset = await _dbContext.Products
                                                            .Include(p => p.Connection)
                                                            .FirstOrDefaultAsync(p => p.Id == childAssetId);
                                                        if (childAsset == null) continue;

                                                        if (activeConnection == null && childAsset.Connection != null)
                                                            activeConnection = childAsset.Connection;

                                                        if (!virtualToPhysical.ContainsKey(virtualId360) &&
                                                            !string.IsNullOrEmpty(childAsset.RepositoryId))
                                                            virtualToPhysical[virtualId360] = childAsset.RepositoryId;
                                                    }
                                                }
                                                else
                                                {
                                                    // Regular asset product
                                                    if (activeConnection == null)
                                                        activeConnection = sourceProd.Connection;

                                                    string virtualIdAsset = $"cte_source_{explorer.Id}";
                                                    if (!string.IsNullOrEmpty(sourceProd.RepositoryId))
                                                        virtualToPhysical[virtualIdAsset] = sourceProd.RepositoryId;
                                                }
                                            }
                                        }
                                        else if (explorerSourceFrom == "repository")
                                        {
                                            var dbVertex = await _arangoGraphService.GetDatabaseByTableIdAsync("Table/" + explorer.SourceEntity);
                                            if (dbVertex != null && long.TryParse(dbVertex.ConnectionId, out var repoConnId))
                                                activeConnection = await _dbContext.Connections.FindAsync(repoConnId);

                                            string virtualIdRepo = $"cte_source_{explorer.Id}";
                                            virtualToPhysical[virtualIdRepo] = explorer.SourceEntity;
                                        }
                                    }

                                    string virtualId = $"cte_source_{explorer.Id}";

                                    datasets.Add(new DatasetReference
                                    {
                                        Id = virtualId,
                                        Name = explorer.Name,
                                        Type = "virtual",
                                        Source = new SourceRecord { ["from"] = source.From, ["entity"] = source.Entity }
                                    });
                                    virtualDefs[virtualId] = explorer.Input;

                                    if (explorer.Semantic != null)
                                    {
                                        semanticViews.Add(new SemanticViewVertex
                                        {
                                            TableId = virtualId,
                                            Dimensions = explorer.Semantic.Dimensions.Select(d => new Dimension { Name = d.Name, Label = d.Label, DataType = d.DataType, Expression = d.Expression, Description = d.Description }).ToList(),
                                            Measures = explorer.Semantic.Measures.Select(m => new Measure { Name = m.Name, Label = m.Label, DataType = m.DataType, Expression = m.Expression, IsValid = true, Description = m.Description }).ToList(),
                                            TableColumns = explorer.Semantic.Columns?.Select(c => new Dimension
                                            {
                                                Name = c.Name,
                                                Label = c.Label ?? c.Name,
                                                DataType = c.DataType,
                                                Expression = c.Name,
                                                Description = c.Description
                                            }).ToList() ?? new List<Dimension>(),
                                            Provenance = new Provenance
                                            {
                                                SourceTable = virtualId,
                                            }
                                        });
                                    }
                                }
                            }
                            // ----------------------------------------------------------------------
                            // SCENARIO B: PHYSICAL SOURCE (Product or Repository in Source List)
                            // ----------------------------------------------------------------------
                            else
                            {
                                ProductDB? product = null;
                                string entityStr = source.Entity?.ToString();

                                // Check Source Type: Repository vs Product
                                if (source.From?.ToLower() == "repository" && !string.IsNullOrEmpty(entityStr))
                                {
                                    // Clean the ID (handle 'Table/123' format if present)
                                    var cleanRepoId = entityStr.Contains("/") ? entityStr.Split('/')[1] : entityStr;

                                    product = await _dbContext.Products
                                        .Include(p => p.Connection)
                                        .FirstOrDefaultAsync(p => p.RepositoryId == cleanRepoId && (request.TenantId <= 0 || p.CompanyId == request.TenantId));
                                }
                                else if (long.TryParse(entityStr, out var productId))
                                {
                                    product = await _dbContext.Products
                                        .Include(p => p.Connection)
                                        .FirstOrDefaultAsync(p => p.Id == productId && (request.TenantId <= 0 || p.CompanyId == request.TenantId));
                                }

                                // a table outside any data product (an Explorer chart added to a dashboard): its own
                                // connection and columns, as the Explorer session loads them
                                if (product == null && source.From?.ToLower() == "repository" && !string.IsNullOrEmpty(entityStr))
                                {
                                    var cleanRepoId = entityStr.Contains("/") ? entityStr.Split('/')[1] : entityStr;
                                    var hierarchy = await _arangoGraphService.GetTableHierarchyByIdAsync("Table/" + cleanRepoId);
                                    if (hierarchy?.Database?.ConnectionId != null && long.TryParse(hierarchy.Database.ConnectionId, out var tableConnectionId))
                                    {
                                        activeConnection ??= await _dbContext.Connections.FindAsync(tableConnectionId);
                                        if (hierarchy.Schema?.Id != null)
                                        {
                                            var schemaTables = await _arangoGraphService.GetTablesWithFullContextByAnyIdAsync(hierarchy.Schema.Id.Split('/')[1], "Schema");
                                            var own = schemaTables.Where(t => t.TableVertex?.Key == cleanRepoId).ToList();
                                            metaDatas.AddRange(own);
                                            var views = await _arangoGraphService.GetSemanticViewsForTablesAsync(own.Select(t => t.TableVertex.Id).ToList());
                                            semanticViews.AddRange(views.SelectMany(kv => kv.Value));
                                        }
                                        datasets.Add(new DatasetReference
                                        {
                                            Id = cleanRepoId,
                                            Name = hierarchy.Table?.FullName ?? cleanRepoId,
                                            Type = "physical",
                                            Source = new SourceRecord { ["from"] = "repository", ["entity"] = cleanRepoId }
                                        });
                                    }
                                }

                                if (product != null)
                                {
                                    if (activeConnection == null) activeConnection = product.Connection;

                                    if (product.Kit == "asset")
                                    {
                                        await LoadPhysicalAssetAsync(product, semanticViews, metaDatas, datasets, source);
                                    }
                                    else if (product.Assets != null && product.Assets.Any())
                                    {
                                        foreach (var assetId in product.Assets)
                                        {
                                            var assetProduct = await _dbContext.Products
                                                .Include(p => p.Connection)
                                                .FirstOrDefaultAsync(p => p.Id == assetId);

                                            if (activeConnection == null && assetProduct != null)
                                                activeConnection = assetProduct.Connection;

                                            if (assetProduct != null)
                                            {
                                                await LoadPhysicalAssetAsync(assetProduct, semanticViews, metaDatas, datasets, source);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }

                    var primaryProduct = await _dbContext.Products
                        .FirstOrDefaultAsync(p => p.Id == request.ProductId && (request.TenantId <= 0 || p.CompanyId == request.TenantId)); // never another company's product

                    bool is360Product = primaryProduct != null &&
                                        string.Equals(primaryProduct.Kit, "360", StringComparison.OrdinalIgnoreCase);

                    var dashboardOntologyConcepts = is360Product && primaryProduct != null
                        ? await _arangoGraphService.GetOntologyConceptsByProductIdAsync(primaryProduct.Id.ToString())
                        : new List<OntologyConceptVertex>();

                    await AttachCertifiedKpisAsync(semanticViews);
                    contextToProcess = new OrchestrationContext
                    {
                        SessionId = request.SessionId,
                        TenantId = request.TenantId,
                        UserId = request.UserId,
                        VectorCollectionName = "metadata_collection",
                        SemanticViews = semanticViews,
                        ScopedMetadata = WithoutRemoved(metaDatas),
                        Datasets = datasets,
                        VirtualQueryDefinitions = virtualDefs,
                        VirtualToPhysicalTableMap = virtualToPhysical,
                        Connection = activeConnection,
                        Sources = request.Sources,
                        OntologyConcepts = dashboardOntologyConcepts,
                        Is360Product = is360Product
                    };

                    if (sessionState != null && sessionState.ActiveContext != null && sessionState.ActiveContext.Board != null)
                    {
                        contextToProcess.Board = sessionState.ActiveContext.Board;
                    }

                    var newSessionState = new UserSessionState { ActiveContext = contextToProcess };

                    if (sessionState != null && sessionState.Snapshots != null)
                        newSessionState.Snapshots = sessionState.Snapshots;

                    await _memoryService.SaveStateAsync(request.SessionId, newSessionState);
                }
                else
                {
                    // ==================================================================================
                    // 2. CHAT INITIALIZATION (Single Product Focus)
                    // ==================================================================================
                    ProductDB? product = null;
                    SourceRequest syntheticSource = null;

                    // --- PRIORITY 1: RepositoryId -> Full schema context via InitializeRepoContextAsync ---
                    if (!string.IsNullOrWhiteSpace(request.RepositoryId))
                    {
                        var cleanRepoId = request.RepositoryId.Contains("/")
                            ? request.RepositoryId.Split('/')[1]
                            : request.RepositoryId;

                        var repoSource = new SourceRequest { From = "repository", Entity = cleanRepoId };
                        return await InitializeRepoContextAsync(
                            request.SessionId, cleanRepoId, null, connectionId, repoSource);
                    }

                    // --- PRIORITY 2: ProductId (Direct Property) ---
                    if (product == null && request.ProductId > 0)
                    {
                        product = await _dbContext.Products
                            .Include(p => p.Connection)
                            .FirstOrDefaultAsync(p => p.Id == request.ProductId && (request.TenantId <= 0 || p.CompanyId == request.TenantId)); // never another company's product

                        if (product != null)
                        {
                            syntheticSource = new SourceRequest { From = "product", Entity = request.ProductId.ToString() };
                        }
                    }

                    // --- PRIORITY 3: Sources (Fallback List) ---
                    if (product == null && request.Sources != null)
                    {
                        var primarySource = request.Sources.FirstOrDefault();
                        if (primarySource != null)
                        {
                            string entityStr = primarySource.Entity?.ToString();

                            if (primarySource.From?.ToLower() == "repository" && !string.IsNullOrEmpty(entityStr))
                            {
                                var cleanRepoId = entityStr.Contains("/") ? entityStr.Split('/')[1] : entityStr;
                                product = await _dbContext.Products
                                    .Include(p => p.Connection)
                                    .FirstOrDefaultAsync(p => p.RepositoryId == cleanRepoId && (request.TenantId <= 0 || p.CompanyId == request.TenantId));
                            }
                            else if (long.TryParse(entityStr, out var pid))
                            {
                                product = await _dbContext.Products
                                    .Include(p => p.Connection)
                                    .FirstOrDefaultAsync(p => p.Id == pid && (request.TenantId <= 0 || p.CompanyId == request.TenantId));
                            }

                            if (product != null)
                            {
                                syntheticSource = primarySource;
                            }
                        }
                    }

                    if (product == null) throw new Exception("Invalid Product or Repository ID provided in request.");

                    bool is360ChatProduct = string.Equals(product.Kit, "360", StringComparison.OrdinalIgnoreCase);

                    // Init Context Data
                    var semanticViews = new List<SemanticViewVertex>();
                    var metaDatas = new List<TableEmbeddingDto>();
                    var datasets = new List<DatasetReference>();

                    ConnectionDB activeConnection = product.Connection;

                    if (product.Kit == "asset")
                    {
                        await LoadPhysicalAssetAsync(product, semanticViews, metaDatas, datasets, syntheticSource);
                    }
                    else // 360 Bundle
                    {
                        if (product.Assets != null && product.Assets.Any())
                        {
                            foreach (var assetId in product.Assets)
                            {
                                var assetProduct = await _dbContext.Products
                                    .Include(p => p.Connection)
                                    .FirstOrDefaultAsync(p => p.Id == assetId);

                                if (assetProduct != null)
                                {
                                    if (activeConnection == null && assetProduct.Connection != null)
                                        activeConnection = assetProduct.Connection;

                                    await LoadPhysicalAssetAsync(assetProduct, semanticViews, metaDatas, datasets, syntheticSource);
                                }
                            }
                        }
                    }

                    var ontologyConcepts = product != null && is360ChatProduct
                        ? await _arangoGraphService.GetOntologyConceptsByProductIdAsync(product.Id.ToString())
                        : new List<OntologyConceptVertex>();

                    await AttachCertifiedKpisAsync(semanticViews);
                    contextToProcess = new OrchestrationContext
                    {

                        SessionId = request.SessionId,
                        TenantId = request.TenantId,
                        UserId = request.UserId,
                        VectorCollectionName = "metadata_collection",
                        Connection = activeConnection,
                        SemanticViews = semanticViews,
                        ScopedMetadata = WithoutRemoved(metaDatas),
                        Datasets = datasets,
                        OntologyConcepts = ontologyConcepts,
                        Is360Product = is360ChatProduct,
                        Board = null
                    };

                    var newSessionState = new UserSessionState { ActiveContext = contextToProcess };
                    await _memoryService.SaveStateAsync(request.SessionId, newSessionState);
                }
            }
            // ==================================================================================
            // 3. BRANCHING / TIMELINE LOGIC
            // ==================================================================================
            else if (!string.IsNullOrEmpty(request.ParentContextId) && sessionState.Snapshots.TryGetValue(request.ParentContextId, out var snapshotContext))
            {
                contextToProcess = snapshotContext.DeepCopy(shareStaticReferences: true);
                contextToProcess.IsBranch = true;
                contextToProcess.BranchSourceMessageId = request.ParentContextId;
                contextToProcess.MainTimelineHistory = sessionState.ActiveContext.ConversationHistory;
                contextToProcess.CurrentPlan.Clear();
            }
            else
            {
                contextToProcess = sessionState.ActiveContext.DeepCopy(shareStaticReferences: true);
                contextToProcess.IsBranch = false;
                contextToProcess.MainTimelineHistory = new List<ChatMessage>();
                contextToProcess.CurrentPlan.Clear();
                contextToProcess.CurrentStepIndex = 0;
                contextToProcess.StepResults.Clear();
            }

            contextToProcess.ConnectionId = connectionId;
            ApplyCaller(contextToProcess, request);
            return contextToProcess;
        }

        /// <summary>
        /// The caller's company and user always win over whatever the cached context was built with: a context
        /// rebuilt by a background job or the board GET has no tenant, and AI model settings, usage logging and the
        /// tenant filter on metadata search all key off it.
        /// </summary>
        private static void ApplyCaller(OrchestrationContext context, UserMessageRequest request)
        {
            if (request.TenantId > 0) context.TenantId = request.TenantId;
            if (request.UserId is > 0) context.UserId = request.UserId;
        }

        public async Task<OrchestrationContext> InitializeRepoContextAsync(string sessionId, string repoId, string? currentSql, string connectionId, SourceRequest source)
        {
            // 1. Try to load existing session state to leverage cache/snapshots
            var existingState = await _memoryService.GetStateAsync(sessionId);

            if (existingState?.ActiveContext != null)
            {
                // Only fast-lane if the source hasn't changed. If it has, fall through
                // to rebuild the context with the new source.
                var existingSources = existingState.ActiveContext.Sources;
                bool sourceChanged = existingSources == null
                    || existingSources.Count != 1
                    || !string.Equals(existingSources[0].From, source.From, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(existingSources[0].Entity?.ToString(), source.Entity?.ToString(), StringComparison.OrdinalIgnoreCase);

                if (!sourceChanged)
                {
                    var ctx = existingState.ActiveContext;
                    ctx.ConnectionId = connectionId;

                    if (!string.IsNullOrEmpty(currentSql))
                    {
                        ctx.SqlState.LastExecutedSql = currentSql;
                    }

                    return ctx;
                }
            }

            // ==========================================================
            // 2. No Session Found -> Build New Context based on Source
            // ==========================================================

            // Initialize collections
            var metadata = new List<TableEmbeddingDto>();
            var semanticViews = new List<SemanticViewVertex>();
            var datasets = new List<DatasetReference>();
            ConnectionDB connection = null;

            string cleanRepoId = repoId.Contains("/") ? repoId.Split('/')[1] : repoId;

            // ----------------------------------------------------------------------
            // SCENARIO A: REPOSITORY (Load All Tables in Schema)
            // ----------------------------------------------------------------------
            if (source.From?.ToLower() == "repository")
            {
                // 1. Identify the Hierarchy (Table -> Schema -> Database)
                // We need the Schema ID to fetch all sibling tables.
                var hierarchy = await _arangoGraphService.GetTableHierarchyByIdAsync("Table/" + cleanRepoId);

                if (hierarchy?.Schema == null || hierarchy.Database == null)
                    throw new Exception($"Could not resolve hierarchy for repository ID: {cleanRepoId}");

                // 2. Resolve Connection
                connection = await _dbContext.Connections.FindAsync(long.Parse(hierarchy.Database.ConnectionId));

                // 3. Load FULL Schema Context
                // This fetches metadata for ALL tables belonging to the found schema
                var schemaKey = hierarchy.Schema.Id.Split('/')[1];
                var schemaTables = await _arangoGraphService.GetTablesWithFullContextByAnyIdAsync(schemaKey, "Schema");
                metadata.AddRange(schemaTables);

                // 4. Load Semantics for ALL tables in the schema (Batch optimized)
                var tableIds = schemaTables.Select(t => t.TableVertex.Id).ToList();
                var viewsDict = await _arangoGraphService.GetSemanticViewsForTablesAsync(tableIds);
                semanticViews.AddRange(viewsDict.SelectMany(kv => kv.Value));

                // 5. Setup the Primary Dataset (The specific table the user clicked on)
                // Even though we loaded the whole schema, we focus the 'Dataset' list on the active table
                // so the Agent knows which one is the primary focus.
                var focusTable = schemaTables.FirstOrDefault(t => t.TableVertex.Key == cleanRepoId)?.TableVertex
                                 ?? hierarchy.Table;

                datasets.Add(new DatasetReference
                {
                    Id = cleanRepoId,
                    Name = focusTable?.FullName ?? "Unknown Table",
                    Type = "physical",
                    Source = new SourceRecord { ["from"] = "repository", ["entity"] = cleanRepoId }
                });
            }
            // ----------------------------------------------------------------------
            // SCENARIO B: PRODUCT (Asset or 360 Bundle)
            // ----------------------------------------------------------------------
            else if (source.From?.ToLower() == "product" && long.TryParse(source.Entity, out var productId))
            {
                var product = await _dbContext.Products
                    .Include(p => p.Connection)
                    .FirstOrDefaultAsync(p => p.Id == productId);

                if (product == null) throw new Exception($"Product {productId} not found.");

                connection = product.Connection;

                // Sub-Scenario: 360 Bundle (Load Multiple Assets)
                if (product.Kit?.ToLower() == "360" && product.Assets != null && product.Assets.Any())
                {
                    foreach (var assetId in product.Assets)
                    {
                        var assetProduct = await _dbContext.Products
                            .Include(p => p.Connection)
                            .FirstOrDefaultAsync(p => p.Id == assetId);
                        connection = assetProduct.Connection;

                        if (assetProduct != null)
                        {
                            // Use helper to load specific asset metadata/semantics
                            await LoadPhysicalAssetAsync(assetProduct, semanticViews, metadata, datasets, source);
                        }
                    }
                }
                // Sub-Scenario: Single Asset
                else
                {
                    await LoadPhysicalAssetAsync(product, semanticViews, metadata, datasets, source);
                }
            }
            else
            {
                // Fallback or Invalid Source
                throw new ArgumentException("Invalid source definition or entity ID provided.");
            }

            // ==========================================================
            // 3. Load Ontology Concepts (Phase 4)
            // ==========================================================
            var ontologyConcepts = new List<OntologyConceptVertex>();
            bool is360Product = false;
            if (source.From?.ToLower() == "product" && long.TryParse(source.Entity, out var productIdForOntology))
            {
                var ontologyProduct = await _dbContext.Products
                    .FirstOrDefaultAsync(p => p.Id == productIdForOntology);
                is360Product = ontologyProduct != null &&
                               string.Equals(ontologyProduct.Kit, "360", StringComparison.OrdinalIgnoreCase);
                if (is360Product)
                {
                    ontologyConcepts = await _arangoGraphService.GetOntologyConceptsByProductIdAsync(productIdForOntology.ToString());
                }
            }

            // ==========================================================
            // 4. Finalize Context
            // ==========================================================
            await AttachCertifiedKpisAsync(semanticViews);
            var context = new OrchestrationContext
            {
                SessionId = sessionId,
                ConnectionId = connectionId,
                Connection = connection,
                ScopedMetadata = WithoutRemoved(metadata),
                SemanticViews = semanticViews,
                Datasets = datasets,
                OntologyConcepts = ontologyConcepts,
                Is360Product = is360Product,
                ConversationHistory = new List<ChatMessage>(),
                SqlState = new SqlContext()
            };

            if (!string.IsNullOrEmpty(currentSql))
            {
                context.SqlState.LastExecutedSql = currentSql;
            }

            // Save initial state
            await _memoryService.SaveStateAsync(sessionId, new UserSessionState { ActiveContext = context });

            return context;
        }
        /// <summary>
        /// Helper to load a single physical asset's Metadata, Semantics, and KPIs.
        /// Used by both "Asset" type products and children of "360" products.
        /// </summary>
        private async Task LoadPhysicalAssetAsync(
            ProductDB product,
            List<SemanticViewVertex> semanticViews,
            List<TableEmbeddingDto> metaDatas,
            List<DatasetReference> datasets,
           SourceRequest originalSource)
        {
            if (string.IsNullOrEmpty(product.RepositoryId)) return;

            string repoId = product.RepositoryId;
            string fullTableId = "Table/" + repoId;

            // 1. Register Dataset (The Friendly Name)
            datasets.Add(new DatasetReference
            {
                Id = repoId,
                Name = product.Name,
                Type = "physical",
                Source = new SourceRecord { ["from"] = originalSource.From, ["entity"] = originalSource.Entity }
            });

            // 2. Load Raw Metadata (Columns, Profiles)
            var repoType = fullTableId.Split('/')[0];
            var rawMetadata = await _arangoGraphService.GetTablesWithFullContextByAnyIdAsync(repoId, repoType);
            metaDatas.AddRange(rawMetadata.ToList());

            // 3. Load Semantic Views
            var views = await _arangoGraphService.GetSemanticViewsByTableIdAsync(fullTableId);

            // 4. Load & Attach KPIs (Golden Queries)
            var kpis = await _arangoGraphService.GetTopKpisByAnyIdAsync(repoId, "Table");
            var goldenQueries = kpis.Select(k => new GoldenQuery
            {
                Intent = k.Title,
                Sql = k.Sql,
                IsVerified = true
            }).ToList();

            var targetView = views.FirstOrDefault();
            if (targetView != null)
            {
                if (targetView.SampleQueries == null) targetView.SampleQueries = new List<GoldenQuery>();
                targetView.SampleQueries.AddRange(goldenQueries);

                // Add to the master list
                semanticViews.Add(targetView);
            }
        }

        public async Task FinalizeRequestAsync(OrchestrationContext context, OrchestrationResult result, UserMessageRequest request)
        {
            var sessionState = await _memoryService.GetStateAsync(context.SessionId);
            if (sessionState == null)
            {
                sessionState = new UserSessionState { ActiveContext = context };
            }

            bool needsSnapshot = false;
            string messageId = Guid.NewGuid().ToString();

            if (result.Output is Conversation conversation)
            {
                needsSnapshot = conversation.Chunks?.Any(c =>
                    c is FormatTabsDto || c is FormatChartDto || c is FormatTableDto) == true;
            }

            if (result.Output is BoardFull)
            {
                needsSnapshot = true;
            }

            if (needsSnapshot)
            {
                var snapshot = context.DeepCopy(shareStaticReferences: true);
                sessionState.Snapshots[messageId] = snapshot;
            }

            if (string.IsNullOrEmpty(request.ParentContextId))
            {
                sessionState.ActiveContext = context;
            }

            await _memoryService.SaveStateAsync(context.SessionId, sessionState);
        }

        
        public async Task InitializeSessionFromExistingBoardAsync(string sessionId, BoardFull board)
        {
            // 1. Convert Board Sources to SourceRequests
            var sourceRequests = board.Sources?
                .Select(s => new SourceRequest
                {
                    From = s.ContainsKey("from") ? s["from"]?.ToString() : "product",
                    Entity = s.ContainsKey("entity") ? s["entity"]?.ToString() : null
                })
                .Where(x => !string.IsNullOrEmpty(x.Entity))
                .ToList() ?? new List<SourceRequest>();

            // 2. Create Request Wrapper
            var mockRequest = new UserMessageRequest
            {
                SessionId = sessionId,
                RequestType = "Dashboard", // Triggers the metadata loading logic
                Sources = sourceRequests
            };

            // 3. Load Context (Metadata, Connections, etc.)
            // We pass a dummy connection ID since we aren't in a Hub context here
            var context = await GetActiveContextForRequestAsync(mockRequest, "system-prewarm");

            // 4. Inject the Board
            context.Board = board;

            // 5. Save State
            var state = new UserSessionState { ActiveContext = context };
            await _memoryService.SaveStateAsync(sessionId, state);
        }

        public async Task UpdateBoardInSessionAsync(string sessionId, BoardFull board)
        {
            // 1. Retrieve the existing state for the session
            var sessionState = await _memoryService.GetStateAsync(sessionId);

            // 2. Validate that a session actually exists
            if (sessionState == null || sessionState.ActiveContext == null)
            {
                throw new Exception($"Cannot update board: No active session context found for session ID {sessionId}.");
            }

            // 3. Update the board object in the context
            sessionState.ActiveContext.Board = board;

            // 4. Save the updated state back to memory/cache
            await _memoryService.SaveStateAsync(sessionId, sessionState);
        }

        /// <summary>
        /// Returns true if the incoming request sources differ from the sources that were used
        /// to build the current cached context. A mismatch means the context must be rebuilt.
        /// Comparison is order-independent: {From, Entity} pairs are normalised and compared as sets.
        /// </summary>
        private static bool SourcesHaveChanged(List<SourceRequest> requestSources, List<SourceRequest> contextSources)
        {
            // Treat null and empty as equivalent — no sources on either side means no change.
            bool requestEmpty = requestSources == null || requestSources.Count == 0;
            bool contextEmpty = contextSources == null || contextSources.Count == 0;

            if (requestEmpty && contextEmpty) return false;
            if (requestEmpty != contextEmpty) return true;
            if (requestSources.Count != contextSources.Count) return true;

            // Build normalised key sets and compare (order-independent).
            static string Key(SourceRequest s) =>
                $"{s.From?.Trim().ToLowerInvariant()}:{s.Entity?.ToString().Trim().ToLowerInvariant()}";

            var requestSet = new HashSet<string>(requestSources.Select(Key));
            var contextSet = new HashSet<string>(contextSources.Select(Key));

            return !requestSet.SetEquals(contextSet);
        }


        public Task CacheInitialKpisAsync(string connectionId, IEnumerable<CachedKpi> kpis)
    => _memoryService.CacheInitialKpisAsync(connectionId, kpis);

        public Task<CachedKpi?> GetCachedKpiAsync(string connectionId, string title)
            => _memoryService.GetCachedKpiAsync(connectionId, title);

        /// <summary>Tables the nightly refresh no longer finds in the source are left out of the agent's context.</summary>
        private static List<TableEmbeddingDto> WithoutRemoved(List<TableEmbeddingDto> tables) =>
            tables.Where(t => t.TableVertex?.RemovedAt == null).ToList();
    }
}