using Microsoft.Extensions.Logging;
using ValuePulse.Backend.API.Service;
using static ValuePulse.Backend.Repository.Graph.ArangoGraphService;
using System.Text.Json;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Repository;
using System.Data;
using Google.Protobuf.WellKnownTypes;
using static ValuePulse.Backend.Repository.Graph.ArangoGraphService;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ChartComponent = ValuePulse.Backend.Models.API.Repository.DataQuality.ChartComponent;
using Org.BouncyCastle.Asn1.X9;
using Option = ValuePulse.Backend.Models.API.Repository.DataQuality.Option;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Services.DataQuality;
using ValuePulse.Backend.Models.Logging;


namespace ValuePulse.Backend.Services
{
    public class RepositoryService : IRepositoryService
    {
        private readonly ArangoGraphService _arangoService;
        private readonly ILogger<RepositoryService> _logger;
        private readonly AppDbContext _context;
        private readonly DatabricksRepository _databricksRepository;
        private readonly PostgresRepository _postgresRepository;
        private readonly MySQLRepository _mysqlRepository;
        private readonly OracleRepository _oracleRepository;
        private readonly SQLServerRepository _sqlServerRepository;
        private readonly SnowflakeRepository _snowflakeRepository;
        private readonly BigQueryRepository _bigQueryRepository;
        private readonly ColumnClassifierAgent _columnClassifierAgent;
        private readonly DQRuleSuggesterAgent _ruleSuggesterAgent;
        private readonly OpenAiConnector _openAIService;
        private readonly GlossaryGeneratorAgent _glossaryGeneratorAgent;
        private readonly DataQualityService _dataQualityService;
        private readonly DialectProviderFactory _dialectFactory;
        private readonly Microsoft.AspNetCore.Http.IHttpContextAccessor? _http;

        /// <summary>
        /// The query log is what catalog usage counts come from: for a query a person runs on a table, say which table
        /// and who (an id, never shown as a name) when the caller left them out. Background reads (samples, profiling)
        /// don't call this, so they never count as use.
        /// </summary>
        public QueryRequestModel Attribute(QueryRequestModel request, string tableKey)
        {
            if (request == null) return request!;
            if (string.IsNullOrEmpty(request.TableId)) request.TableId = tableKey;
            if (string.IsNullOrEmpty(request.UserId))
                request.UserId = _http?.HttpContext?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            return request;
        }


        public PlatformProfile PlatformProfile { get; set; }

        public RepositoryService(
            ArangoGraphService arangoService,
            ILogger<RepositoryService> logger,
            AppDbContext context,
            DatabricksRepository databricksRepository,
            PostgresRepository postgresRepository,
            MySQLRepository mysqlRepository,
            OracleRepository oracleRepository,
            SQLServerRepository sqlServerRepository,
            SnowflakeRepository snowflakeRepository,
            BigQueryRepository bigQueryRepository,
            ColumnClassifierAgent columnClassifierAgent,
            DQRuleSuggesterAgent ruleSuggesterAgent,
            OpenAiConnector openAIService,
            GlossaryGeneratorAgent glossaryGeneratorAgent,
            DataQualityService dataQualityService,
            DialectProviderFactory dialectFactory,
            Microsoft.AspNetCore.Http.IHttpContextAccessor? http = null)
        {
            _http = http;
            _arangoService = arangoService;
            _logger = logger;
            _context = context;
            _databricksRepository = databricksRepository;
            _postgresRepository = postgresRepository;
            _mysqlRepository = mysqlRepository;
            _oracleRepository = oracleRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
            _columnClassifierAgent = columnClassifierAgent;
            _ruleSuggesterAgent = ruleSuggesterAgent;
            _openAIService = openAIService;
            _glossaryGeneratorAgent = glossaryGeneratorAgent;
            _dataQualityService = dataQualityService;
            _dialectFactory = dialectFactory;
        }

        #region Public Service Methods

        private const int RepositoryCatalogMaxLimit = 200;

        /// <summary>
        /// Paged catalog of <c>Table</c> vertices from Arango (search and filters run in AQL).
        /// </summary>
        public async Task<CollectionApiResponse<RepositoryBase>> GetRepositoryCatalogAsync(
            Query? query,
            RepositoryFilter? filter,
            bool deep,
            IReadOnlyCollection<string> connectionIds)
        {
            var skip = query?.Skip ?? 0;
            if (skip < 0) skip = 0;

            var limit = query?.Limit ?? 10;
            if (limit < 1) limit = 10;
            if (limit > RepositoryCatalogMaxLimit) limit = RepositoryCatalogMaxLimit;

            var sortKey = query?.Sort?.Trim();
            var sortField = string.Equals(sortKey, "name", StringComparison.OrdinalIgnoreCase) ? "name" : "created";

            bool descending;
            if (string.IsNullOrWhiteSpace(query?.Order))
            {
                descending = sortField == "created";
            }
            else
            {
                descending = string.Equals(query.Order, "descending", StringComparison.OrdinalIgnoreCase);
            }

            var keys = filter?.RepoIds;
            var search = query?.Search;

            var countTask = _arangoService.CountTableVerticesForCatalogAsync(keys, search, connectionIds);
            var pageTask = _arangoService.GetTableVerticesForCatalogAsync(skip, limit, keys, search, sortField, descending, connectionIds);
            await Task.WhenAll(countTask, pageTask);

            var total = await countTask;
            var vertices = await pageTask;

            var data = new List<RepositoryBase>();
            foreach (var tv in vertices)
            {
                RepositoryBase row;
                if (deep)
                {
                    var dto = await _arangoService.GetTableWithColumnsByIdAsync($"Table/{tv.Key}");
                    row = dto?.Table != null ? MapTableDtoToRepo(dto) : MapTableVertexToRepo(tv);
                }
                else
                {
                    row = MapTableVertexToRepo(tv);
                }

                row.AdditionalData = null;
                data.Add(row);
            }

            return new CollectionApiResponse<RepositoryBase>
            {
                Meta = new MetaCollection
                {
                    Total = total > int.MaxValue ? int.MaxValue : (int)total,
                    Limit = limit,
                    Skip = skip,
                    Sort = string.IsNullOrWhiteSpace(sortKey) ? sortField : sortKey,
                    Order = string.IsNullOrWhiteSpace(query?.Order)
                        ? (descending ? "descending" : "ascending")
                        : query!.Order,
                    Search = query?.Search
                },
                Data = data
            };
        }

        public async Task<IEnumerable<RepositoryBase>> GetRepositoryListAsync(
           string from,
           string entityId,
           int? deep,
           bool items,
           bool definitions)
        {
            switch (from.ToLowerInvariant())
            {
                case "connection":
                    {
                        var dbsWithSchemas = await _arangoService.GetMetadataByConnectionIdNew(entityId);

                        // Oracle/Postgres have an implicit database instance -> flatten to
                        // Schema -> Table, matching the product-driven path
                        // (see MapHierarchyAndTableDtoToRepo).
                        var connection = await _context.Connections.FindAsync(long.Parse(entityId));
                        if (ShouldFlattenDatabase(connection?.PlatformName))
                        {
                            return dbsWithSchemas
                                .Where(db => db.Schemas != null)
                                .SelectMany(db => db.Schemas.Select(s => MapSchemaDtoToRepo(s, null)))
                                .ToList();
                        }

                        return dbsWithSchemas.Select(MapDatabaseDtoToRepo).ToList();
                    }

                case "schema":
                    {
                        var tables = await _arangoService.GetTablesForSchema(entityId);
                        return tables.Select(MapTableVertexToRepo).ToList();
                    }

                case "product":
                    {
                        if (!long.TryParse(entityId, out var parsedId))
                            throw new ArgumentException($"Invalid Product ID: {entityId}");

                        var product = await _context.Products
                            .Include(p => p.Connection)
                            .FirstOrDefaultAsync(p => p.Id == parsedId);
                        if (product == null)
                            return new List<RepositoryBase>();

                        // CASE 1: Single Asset (Standard)
                        if (product.Kit == "asset" && !string.IsNullOrEmpty(product.RepositoryId))
                        {
                            var tableId = $"Table/{product.RepositoryId}";
                            var result = await BuildRepositoryStructureAsync(tableId, product.Connection?.PlatformName);
                            return MergeRepositoryItems(result);
                        }

                        // CASE 2: 360 Bundle (Load all child assets)
                        if (product.Assets != null && product.Assets.Any())
                        {
                            var childProducts = await _context.Products
                                .Where(p => product.Assets.Contains(p.Id))
                                .Include(p => p.Connection)
                                .ToListAsync();

                            var tasks = childProducts
                                .Where(p => !string.IsNullOrEmpty(p.RepositoryId))
                                .Select(p => BuildRepositoryStructureAsync($"Table/{p.RepositoryId}", p.Connection?.PlatformName))
                                .ToArray();

                            if (!tasks.Any())
                                return new List<RepositoryBase>();

                            var results = await Task.WhenAll(tasks);
                            var allRoots = results.SelectMany(x => x).ToList();

                            return MergeRepositoryItems(allRoots);
                        }

                        return new List<RepositoryBase>();
                    }

                case "repository":
                    {
                        var tableId = $"Table/{entityId}";
                        return await BuildRepositoryStructureAsync(tableId);
                    }

                default:
                    throw new NotSupportedException($"The 'from' value '{from}' is not supported for listing.");
            }
        }

        private async Task<List<RepositoryBase>> BuildRepositoryStructureAsync(string tableId, string? platformName = null)
        {
            var hierarchyTask = _arangoService.GetTableHierarchyByIdAsync(tableId);
            var tableWithColumnsTask = _arangoService.GetTableWithColumnsByIdAsync(tableId);

            await Task.WhenAll(hierarchyTask, tableWithColumnsTask);

            var hierarchy = hierarchyTask.Result;
            var tableWithColumns = tableWithColumnsTask.Result;

            if (hierarchy?.Database == null || hierarchy.Schema == null || tableWithColumns?.Table == null)
            {
                _logger.LogWarning("Could not retrieve the full hierarchy for table ID {TableId}", LogSafe.Clean(tableId));
                return new List<RepositoryBase>();
            }

            var repositoryStructure = MapHierarchyAndTableDtoToRepo(hierarchy, tableWithColumns, platformName);
            return new List<RepositoryBase> { repositoryStructure };
        }


        public async Task<RepositoryBase?> GetRepositoryDetailsAsync(string entityId)
        {
            if (string.IsNullOrWhiteSpace(entityId) || !entityId.Contains('/')) return null;
            var collectionName = entityId.Split('/')[0];
            switch (collectionName)
            {
                case "Table":
                    var tableDto = await _arangoService.GetTableWithColumnsByIdAsync(entityId);
                    if (tableDto?.Table == null) return null;

                    var tableRepo = MapTableVertexToRepo(tableDto.Table) as RepositoryTable;
                    tableRepo.Note = tableDto.Table.Summary;

                    tableRepo.Definitions = await _dataQualityService.BuildDefinitionsWithRulesAsync(tableDto);
                    //tableRepo.Figure = new Figure { Label = FigureType.Columns, Value = tableRepo.Definitions.Count };
                    return tableRepo;

                case "Schema":
                    var schemaVertex = await _arangoService.GetVertexByIdAsync<SchemaVertex>(entityId);
                    if (schemaVertex == null) return null;
                    var schemaRepo = MapSchemaVertexToRepo(schemaVertex) as RepositorySchema;
                    schemaRepo.Items = (await _arangoService.GetTablesForSchema(entityId)).Select(MapTableVertexToRepo).ToList();
                    return schemaRepo;

                case "Database":
                    var dbVertex = await _arangoService.GetVertexByIdAsync<DatabaseVertex>(entityId);
                    if (dbVertex == null) return null;
                    var dbRepo = MapDatabaseVertexToRepo(dbVertex) as RepositoryDatabase;
                    dbRepo.Items = (await _arangoService.GetSchemasForDatabase(entityId)).Select(schema => MapSchemaVertexToRepo(schema, dbRepo.Path)).ToList();
                    return dbRepo;
                default:
                    return null;
            }
        }

        public async Task<RepositoryBase?> GetRepositoryLightAsync(string entityId)
        {
            if (string.IsNullOrWhiteSpace(entityId) || !entityId.Contains('/')) return null;
            var collectionName = entityId.Split('/')[0];
            switch (collectionName)
            {
                case "Table":
                    var tableDto = await _arangoService.GetTableWithColumnsByIdAsync(entityId);
                    if (tableDto?.Table == null) return null;

                    var tableRepo = MapTableVertexToRepo(tableDto.Table) as RepositoryTable;
                    tableRepo.Note = tableDto.Table.Summary;

                    return tableRepo;

                case "Schema":
                    var schemaVertex = await _arangoService.GetVertexByIdAsync<SchemaVertex>(entityId);
                    if (schemaVertex == null) return null;
                    var schemaRepo = MapSchemaVertexToRepo(schemaVertex) as RepositorySchema;
                    schemaRepo.Items = (await _arangoService.GetTablesForSchema(entityId)).Select(MapTableVertexToRepo).ToList();
                    return schemaRepo;

                case "Database":
                    var dbVertex = await _arangoService.GetVertexByIdAsync<DatabaseVertex>(entityId);
                    if (dbVertex == null) return null;
                    var dbRepo = MapDatabaseVertexToRepo(dbVertex) as RepositoryDatabase;
                    dbRepo.Items = (await _arangoService.GetSchemasForDatabase(entityId)).Select(schema => MapSchemaVertexToRepo(schema, dbRepo.Path)).ToList();
                    return dbRepo;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Up to <paramref name="limit"/> rows of a table (identifier quoted for its platform), or null when they can't be
        /// read. Used as evidence: classification, rule suggestions and glossaries look at real values.
        /// </summary>
        public async Task<QueryResultTable?> GetSampleRowsAsync(string tableId, int limit = 100)
        {
            try
            {
                var context = (await _arangoService.GetTablesWithFullContextByAnyIdAsync(tableId, "Table")).FirstOrDefault();
                if (context?.TableVertex == null) return null;
                var unifiedTable = UnifiedConverter.FromVertices(context.TableVertex, context.ColumnsWithProfiles.Select(c => c.Column).ToList());
                string? platformName = null;
                var dataBaseVertex = await _arangoService.GetDatabaseByTableIdAsync(tableId);
                if (dataBaseVertex?.ConnectionId != null)
                    platformName = (await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId)))?.PlatformName;
                var name = platformName != null ? _dialectFactory.GetProvider(platformName).GetQualifiedTableName(unifiedTable) : context.TableVertex.FullName;
                var result = await ExecuteQueryAsync(tableId.Split('/').Last(), new QueryRequestModel { Input = $"SELECT * FROM {name} LIMIT {Math.Clamp(limit, 1, 1000)}" });
                return result?.Output;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read sample rows for {TableId}", LogSafe.Clean(tableId));
                return null;
            }
        }

        /// <summary>Per-column evidence from sampled rows (keyed by column name).</summary>
        public static Dictionary<string, ColumnSample>? SamplesByColumn(QueryResultTable? rows)
        {
            if (rows?.Columns == null || rows.Columns.Count == 0) return null;
            var map = new Dictionary<string, ColumnSample>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows.Columns.Count; i++)
            {
                var idx = i;
                map[rows.Columns[i].Name] = ColumnEvidence.Analyze(rows.Rows.Select(r => idx < r.Count ? r[idx] : null));
            }
            return map;
        }

        public async Task<RepositoryBase?> GenerateAiSuggestionsAsync(string tableId)
        {
            _logger.LogInformation("Starting AI suggestion generation for table: {TableId}", LogSafe.Clean(tableId));

            var context = (await _arangoService.GetTablesWithFullContextByAnyIdAsync(tableId, "Table")).FirstOrDefault();
            if (context?.TableVertex == null || context.ColumnVertices == null)
            {
                _logger.LogWarning("Could not find table or column data for {TableId}.", LogSafe.Clean(tableId));
                return null;
            }
            context.ColumnVertices = context.ColumnsWithProfiles.Select(c => c.Column).ToList();
            var unifiedTable = UnifiedConverter.FromVertices(context.TableVertex, context.ColumnsWithProfiles.Select(c => c.Column).ToList());

            QueryResultTable sampleData = null;
            try
            {
                var selectQuery = $"SELECT * FROM {context.TableVertex.FullName} LIMIT 10";
                var queryRequestModel = new QueryRequestModel { Input = selectQuery };

                var tableKey = tableId.Split('/')[1];
                var queryResult = await ExecuteQueryAsync(tableKey, queryRequestModel);

                if (queryResult?.Output != null && queryResult.Output.Rows.Any())
                {
                    sampleData = queryResult.Output;
                    _logger.LogInformation("Successfully fetched {RowCount} sample rows for AI suggestion.", sampleData.Rows.Count);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not fetch sample data for table {TableId}. Proceeding with metadata-only suggestions.", LogSafe.Clean(tableId));
            }

            var evidenceRows = await GetSampleRowsAsync(tableId, 100);
            var classifiedColumnsTask = _columnClassifierAgent.ClassifyAsync(unifiedTable.Name, unifiedTable.Columns, SamplesByColumn(evidenceRows ?? sampleData));

            var suggestedRulesTask = _ruleSuggesterAgent.SuggestRulesAsync(unifiedTable, sampleData);

            var tableDescriptionTask = _openAIService.GenerateTableDescriptionStructuredAsync(unifiedTable);

            await Task.WhenAll(classifiedColumnsTask, suggestedRulesTask, tableDescriptionTask);

            unifiedTable.Columns = await classifiedColumnsTask;
            var suggestedRules = await suggestedRulesTask;
            var tableDescription = await tableDescriptionTask;
            var tableSummary = tableDescription.Summary ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(tableDescription.FriendlyName))
                context.TableVertex.FriendlyName = tableDescription.FriendlyName;

            var previewRepositoryTable = MapEnrichedDataToRepositoryTable(context.TableVertex, unifiedTable, tableSummary, suggestedRules);

            _logger.LogInformation("Successfully generated AI suggestions for table: {TableId}", LogSafe.Clean(tableId));
            return previewRepositoryTable;
        }

        #endregion

        #region Other Service Methods
        public async Task<Lineage?> GetRepositoryLineageAsync(string entityId, string? filter = null)
        {
            var repoId = "Table/" + entityId;

            // Normalize filter
            bool includeSources = !string.Equals(filter, "targets", StringComparison.OrdinalIgnoreCase);
            bool includeTargets = !string.Equals(filter, "sources", StringComparison.OrdinalIgnoreCase);

            // 1. Fetch Base Table
            var baseTableDto = await _arangoService.GetTableWithColumnsByIdAsync(repoId);
            if (baseTableDto?.Table == null)
            {
                // A table outside the extracted catalog (external node, id = its full name): nothing more to expand
                if (!entityId.Contains('.')) return null;
                return new Lineage
                {
                    Base = new RepositoryTable
                    {
                        Id = entityId,
                        Name = entityId.Split('.').Last(),
                        Path = entityId,
                        Type = RepositoryType.Table,
                        Note = "External Table"
                    }
                };
            }

            // 2. Fetch Lineage Graph Data
            var lineageVertex = await _arangoService.GetTableLineagesByTableIdAsync(repoId);

           

            var sources = new List<RepositoryBase>();
            var targets = new List<RepositoryBase>();

            if (lineageVertex?.TableLineageResponse != null)
            {
                var resp = lineageVertex.TableLineageResponse;

                // A. Process Sources (Upstreams)
                // Only process if filter allows sources
                if (includeSources && resp.Upstreams != null)
                {
                    foreach (var item in resp.Upstreams)
                    {
                        var repoItem = await MapLineageTableReferenceToRepo(item);
                        if (repoItem != null) sources.Add(repoItem);
                    }
                }

                // B. Process Targets (Downstreams)
                // Only process if filter allows targets
                if (includeTargets && resp.Downstreams != null)
                {
                    foreach (var item in resp.Downstreams)
                    {
                        var repoItem = await MapLineageTableReferenceToRepo(item);
                        if (repoItem != null) targets.Add(repoItem);
                    }
                }
            }

            static string Full(ValuePulse.Backend.Models.Graph.DTO.ColumnInfo? c) =>
                string.Join(".", new[] { c?.TableInfo?.CatalogName, c?.TableInfo?.SchemaName, c?.TableInfo?.Name }.Where(x => !string.IsNullOrEmpty(x)));
            var columns = (lineageVertex?.TableLineageResponse?.ColumnLineage ?? new())
                .Where(e => e.SourceColumn != null && e.TargetColumn != null
                            && ((e.Direction == "upstream" && includeSources) || (e.Direction == "downstream" && includeTargets)))
                .Select(e => new ColumnFlow
                {
                    Direction = e.Direction ?? "",
                    SourceTable = Full(e.SourceColumn),
                    SourceColumn = e.SourceColumn.Name ?? "",
                    TargetTable = Full(e.TargetColumn),
                    TargetColumn = e.TargetColumn.Name ?? "",
                    EntityType = e.EntityType,
                    LastSeen = e.LastSeen,
                })
                .ToList();

            // Column links into each downstream table are stored on that table (its "upstream" entries), not on this one:
            // read them so base → target columns draw too (warehouses that only report each table's own inputs,
            // e.g. Snowflake/BigQuery lineage built from the statements that created each table)
            if (includeTargets && targets.Count > 0)
            {
                static string Tail(string full) => string.Join(".", full.Split('.').TakeLast(2)).ToLowerInvariant();
                // the mapped path is the table's full name as every other lineage node shows it
                var baseTail = Tail((MapTableDtoToRepo(baseTableDto) as RepositoryTable)?.Path ?? baseTableDto.Table.FullName ?? baseTableDto.Table.Name);
                var have = columns.Select(c => (c.SourceTable.ToLowerInvariant(), c.SourceColumn.ToLowerInvariant(), c.TargetTable.ToLowerInvariant(), c.TargetColumn.ToLowerInvariant())).ToHashSet();
                foreach (var t in targets.Where(t => !string.IsNullOrEmpty(t.Id)).Take(40))
                {
                    var tv = await _arangoService.GetTableLineagesByTableIdAsync("Table/" + t.Id);
                    foreach (var e in tv?.TableLineageResponse?.ColumnLineage ?? new())
                    {
                        if (e.SourceColumn == null || e.TargetColumn == null || e.Direction != "upstream") continue;
                        if (Tail(Full(e.SourceColumn)) != baseTail) continue;
                        var flow = new ColumnFlow
                        {
                            Direction = "downstream",
                            SourceTable = Full(e.SourceColumn), SourceColumn = e.SourceColumn.Name ?? "",
                            TargetTable = Full(e.TargetColumn), TargetColumn = e.TargetColumn.Name ?? "",
                            EntityType = e.EntityType, LastSeen = e.LastSeen,
                        };
                        if (have.Add((flow.SourceTable.ToLowerInvariant(), flow.SourceColumn.ToLowerInvariant(), flow.TargetTable.ToLowerInvariant(), flow.TargetColumn.ToLowerInvariant())))
                            columns.Add(flow);
                    }
                }
            }

            return new Lineage
            {
                Base = MapTableDtoToRepo(baseTableDto) as RepositoryTable,
                Sources = sources,
                Targets = targets,
                Columns = columns,
                RefreshedAt = lineageVertex?.RefreshedAt,
                Unavailable = lineageVertex?.TableLineageResponse?.LineageUnavailable == true ? true : null
            };
        }

        /// <summary>
        /// Adds what ValuePulse itself wrote (Explorer saves, DecisionIQ published plans, WorkIQ workbooks) to a table's
        /// lineage: the producer (a DecisionIQ run, an Explorer query) and its source tables upstream, the objects written
        /// from this table downstream, and their column flows. Kept outside the platform lineage, so it is never lost on refresh.
        /// </summary>
        public async Task MergePublishedLineageAsync(Lineage lineage, ValuePulse.Backend.API.Services.Data.PublishedLineageService published, long companyId, string? filter = null)
        {
            var basePath = lineage.Base?.Path;
            if (string.IsNullOrWhiteSpace(basePath)) return;
            bool includeSources = !string.Equals(filter, "targets", StringComparison.OrdinalIgnoreCase);
            bool includeTargets = !string.Equals(filter, "sources", StringComparison.OrdinalIgnoreCase);
            var (into, from) = await published.ForAsync(companyId, basePath);
            if (into.Count == 0 && from.Count == 0) return;
            lineage.Sources ??= new List<RepositoryBase>();
            lineage.Targets ??= new List<RepositoryBase>();
            lineage.Columns ??= new List<ColumnFlow>();
            static string Key(string? x) => (x ?? "").Replace("`", "").Replace("\"", "").Trim().ToLowerInvariant();
            var paths = new Dictionary<string, string>(); // full name (lower) → the node's path, so column flows match nodes

            async Task<RepositoryBase> TableNode(string fullName, string? note, IEnumerable<string>? columns = null)
            {
                var vertex = await _arangoService.GetTableByFullNameAsync(fullName);
                if (vertex != null)
                {
                    var dto = await _arangoService.GetTableWithColumnsByIdAsync(vertex.Id);
                    if (MapTableDtoToRepo(dto) is RepositoryTable t) return t;
                }
                // not catalogued yet: its columns from the recorded flows, so column wires can draw
                var defs = (columns ?? Enumerable.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(c => MapColumnVertexToDefinition(new ColumnVertex { Name = c })).ToList();
                return new RepositoryTable
                {
                    Id = fullName, Name = fullName.Split('.').Last(), Path = fullName, Type = RepositoryType.Table,
                    Note = note ?? "Not in the catalog yet", Definitions = defs, Figure = new Figure { Label = FigureType.Columns, Value = defs.Count },
                };
            }
            // an uncatalogued base (opened from such a node): its columns from what was written into it
            if (lineage.Base is RepositoryTable bt && (bt.Definitions == null || bt.Definitions.Count == 0) && into.Count > 0)
            {
                bt.Definitions = into.SelectMany(d => d.Columns.Select(c => c.TargetColumn)).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(c => MapColumnVertexToDefinition(new ColumnVertex { Name = c })).ToList();
                bt.Note = $"Written by {into[0].ProducerName} · not in the catalog yet";
            }
            string PathOf(string fullName) => paths.TryGetValue(Key(fullName), out var p) ? p : fullName;
            string Entity(ValuePulse.Backend.API.Services.Data.PublishedLineageDoc d, bool derived) =>
                d.ProducerKind == "decisioniq" ? (derived ? "DECISIONIQ_SOLVER" : "DECISIONIQ") : d.ProducerKind == "explorer" ? (derived ? "EXPLORER_EXPRESSION" : "EXPLORER_SAVE") : d.ProducerKind.ToUpperInvariant();

            if (includeSources)
                foreach (var d in into)
                {
                    if (!lineage.Sources.Any(x => x.Id == "vp:" + d.Key))
                        lineage.Sources.Add(new RepositoryJob
                        {
                            Id = "vp:" + d.Key, Name = d.ProducerName, Path = d.ProducerUrl ?? d.ProducerId, JobId = "vp:" + d.Key, Url = d.ProducerUrl ?? "",
                            Note = $"{d.Detail}{(string.IsNullOrEmpty(d.By) ? "" : $" · by {d.By}")} · {d.At:yyyy-MM-dd HH:mm} UTC", Type = RepositoryType.Job,
                            Figure = new Figure { Label = FigureType.Tables, Value = d.Sources.Count },
                        });
                    foreach (var src in d.Sources)
                    {
                        if (paths.ContainsKey(Key(src))) continue;
                        var existing = lineage.Sources.FirstOrDefault(x => Key(x.Path) == Key(src));
                        var node = existing ?? await TableNode(src, null);
                        if (existing == null) lineage.Sources.Add(node);
                        paths[Key(src)] = node.Path ?? src;
                    }
                    foreach (var c in d.Columns)
                        lineage.Columns.Add(new ColumnFlow
                        {
                            Direction = "upstream", SourceTable = PathOf(c.SourceTable), SourceColumn = c.SourceColumn, TargetTable = basePath,
                            TargetColumn = c.TargetColumn, EntityType = Entity(d, c.Derived), LastSeen = d.At.ToString("o"),
                        });
                }
            if (includeTargets)
                foreach (var d in from)
                {
                    RepositoryBase node;
                    if (d.TargetKind == "file")
                        node = new RepositoryFile
                        {
                            Id = d.TargetUrl ?? d.Target, Name = d.Target.Split('/').Last(), Path = d.TargetUrl ?? d.Target,
                            Note = $"{d.ProducerName} · {d.Detail}", Figure = new Figure { Label = FigureType.Size, Value = 0 },
                        };
                    else node = await TableNode(d.Target, $"Written by {d.ProducerName}", d.Columns.Select(c => c.TargetColumn));
                    if (!lineage.Targets.Any(x => Key(x.Path) == Key(node.Path))) lineage.Targets.Add(node);
                    foreach (var c in d.Columns.Where(c => Key(c.SourceTable) == Key(basePath)))
                        lineage.Columns.Add(new ColumnFlow
                        {
                            Direction = "downstream", SourceTable = basePath, SourceColumn = c.SourceColumn, TargetTable = node.Path ?? d.Target,
                            TargetColumn = c.TargetColumn, EntityType = Entity(d, c.Derived), LastSeen = d.At.ToString("o"),
                        });
                }
        }

        public async Task<Lineage> GetLineageByJobIdAsync(string jobId, string? filter = null)
        {
            // Normalize filter
            bool includeSources = !string.Equals(filter, "targets", StringComparison.OrdinalIgnoreCase);
            bool includeTargets = !string.Equals(filter, "sources", StringComparison.OrdinalIgnoreCase);

            // 1. Create a "Fake" Base Node for the Job
            var baseJob = new RepositoryJob
            {
                Id = jobId,
                Name = $"Job {jobId}",
                Path = jobId,
                Type = RepositoryType.Job,
                JobId = jobId,
                Figure = new Figure { Label = FigureType.Size, Value = 1 }
            };

            var sources = new List<RepositoryBase>();
            var targets = new List<RepositoryBase>();

            // 2. Find Inputs (Tables where this Job is a DOWNSTREAM)
            // Query: Find tables where 'Downstreams' contains this JobId
            if (includeSources)
            {
                var inputTables = await _arangoService.GetTablesWhereJobIsDownstreamAsync(jobId);
                if (inputTables != null)
                    sources = inputTables.Select(MapTableVertexToRepo).ToList<RepositoryBase>();
            }

            // 3. Find Outputs (Tables where this Job is an UPSTREAM)
            // Query: Find tables where 'Upstreams' contains this JobId
            if (includeTargets)
            {
                var outputTables = await _arangoService.GetTablesWhereJobIsUpstreamAsync(jobId);
                if (outputTables != null)
                    targets = outputTables.Select(MapTableVertexToRepo).ToList<RepositoryBase>();
            }

            return new Lineage
            {
                Base = baseJob,
                Sources = sources,
                Targets = targets
            };
        }

        public async Task<Lineage> GetRepositoryDeepLineageAsync(string id, int depth)
        {
            var baseEntity = await GetRepositoryDetailsAsync(id);
            if (baseEntity == null)
            {
                return null;
            }

            var sourcesTask = _arangoService.TraverseDeepLineageAsync(baseEntity.Id, TraversalDirection.Inbound, depth);
            var targetsTask = _arangoService.TraverseDeepLineageAsync(baseEntity.Id, TraversalDirection.Outbound, depth);

            await Task.WhenAll(sourcesTask, targetsTask);

            var lineage = new Lineage
            {
                Base = baseEntity,
                Sources = (await sourcesTask).ToList(),
                Targets = (await targetsTask).ToList()
            };

            return lineage;
        }

        /// <summary>
        /// Runs a query and writes the result to <paramref name="response"/> as an Arrow stream (Explorer's canvas grid,
        /// DuckDB-WASM). PostgreSQL streams up to <paramref name="maxRows"/> rows as they are read; other platforms return
        /// their usual (capped) result as Arrow, marked with the X-VP-Capped header.
        /// </summary>
        public async Task StreamQueryAsync(string entityId, string input, int maxRows, Microsoft.AspNetCore.Http.HttpResponse response, CancellationToken ct)
        {
            var dataBaseVertex = await _arangoService.GetDatabaseByTableIdAsync("Table/" + entityId);
            if (dataBaseVertex?.ConnectionId == null) throw new KeyNotFoundException($"Could not find a valid database or connection associated with entity '{entityId}'.");
            var connectionDb = await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId))
                ?? throw new KeyNotFoundException($"Connection with ID '{dataBaseVertex.ConnectionId}' not found.");
            await StreamOnConnectionAsync(connectionDb, input, maxRows, response, ct, req => ExecuteQueryAsync(entityId, Attribute(req, entityId)), entityId);
        }

        /// <summary>A query on a connection as an Arrow stream (the same path as a table's: the driver's reader, BigQuery's Storage
        /// Read API or Databricks' cloud fetch). <paramref name="fallback"/> runs it the slow way on platforms that don't stream;
        /// without one those platforms throw <see cref="NotSupportedException"/> (a dashboard widget then keeps its server data).</summary>
        public async Task StreamOnConnectionAsync(ValuePulse.Backend.Models.DB.ConnectionDB connectionDb, string input, int maxRows, Microsoft.AspNetCore.Http.HttpResponse response, CancellationToken ct,
            Func<QueryRequestModel, Task<RepositoryQueryResponse>>? fallback = null, string? tableKey = null)
        {
            var request = new QueryRequestModel { Input = input, Limit = maxRows };
            if (tableKey != null) Attribute(request, tableKey);
            var platform = connectionDb.PlatformName?.ToLowerInvariant();
            // the client writes SQL over this result (a dashboard widget of the chart): it needs the dialect
            response.Headers["X-VP-Platform"] = platform ?? "";
            if (platform is "postgresql" or "mysql" or "mariadb" or "clickhouse" or "mssql" or "oracledb" or "snowflake")
            {
                // relational sources: rows stream straight from the driver's reader
                var q = platform switch
                {
                    "postgresql" => await _postgresRepository.OpenStreamAsync(connectionDb, request, maxRows, ct),
                    "mysql" or "mariadb" or "clickhouse" => await _mysqlRepository.OpenStreamAsync(connectionDb, request, maxRows, ct),
                    "mssql" => await _sqlServerRepository.OpenStreamAsync(connectionDb, request, maxRows, ct),
                    "snowflake" => await _snowflakeRepository.OpenStreamAsync(connectionDb, request, maxRows, ct),
                    _ => await _oracleRepository.OpenStreamAsync(connectionDb, request, maxRows, ct),
                };
                var rows = 0;
                try
                {
                    response.ContentType = ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType;
                    response.Headers["X-VP-Max-Rows"] = maxRows.ToString();
                    response.Headers["Cache-Control"] = "no-store";
                    rows = await ValuePulse.Backend.API.Services.Data.ArrowResults.WriteAsync(q.Reader, response.Body, maxRows, ct);
                    await q.CompleteAsync(rows, true);
                }
                catch (Exception ex) { await q.CompleteAsync(rows, false, ex.Message); throw; }
                return;
            }
            if (platform == "bigquery")
            {
                // Arrow from BigQuery's Storage Read API, passed through as it arrives
                response.ContentType = ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType;
                response.Headers["X-VP-Max-Rows"] = maxRows.ToString();
                response.Headers["Cache-Control"] = "no-store";
                await _bigQueryRepository.StreamArrowAsync(connectionDb, request, maxRows, response.Body, ct);
                return;
            }
            if (string.Equals(connectionDb.PlatformName, "databricks", StringComparison.OrdinalIgnoreCase))
            {
                // Arrow from the warehouse (cloud fetch), re-framed as one stream: batches pass through untouched
                Apache.Arrow.Ipc.ArrowStreamWriter? writer = null;
                try
                {
                    await _databricksRepository.StreamArrowAsync(connectionDb, request, maxRows, async (chunk, token) =>
                    {
                        using var reader = new Apache.Arrow.Ipc.ArrowStreamReader(chunk);
                        Apache.Arrow.RecordBatch? batch;
                        while ((batch = await reader.ReadNextRecordBatchAsync(token)) != null)
                        {
                            using (batch)
                            {
                                if (writer == null)
                                {
                                    response.ContentType = ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType;
                                    response.Headers["X-VP-Max-Rows"] = maxRows.ToString();
                                    response.Headers["Cache-Control"] = "no-store";
                                    writer = new Apache.Arrow.Ipc.ArrowStreamWriter(response.Body, batch.Schema, leaveOpen: true);
                                }
                                await writer.WriteRecordBatchAsync(batch, token);
                            }
                        }
                        await response.Body.FlushAsync(token);
                    }, ct);
                    if (writer == null)
                    {
                        // no rows: the column names still matter to the grid → fall back for an empty, typed result
                        var empty = fallback != null ? await fallback(new QueryRequestModel { Input = input, Limit = 1 }) : null;
                        response.ContentType = ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType;
                        await ValuePulse.Backend.API.Services.Data.ArrowResults.WriteAsync(
                            empty?.Output?.Columns?.Select(c => (c.Name ?? "", c.Type ?? "")).ToList() ?? new(), new List<IList<object?>>(), response.Body, ct);
                    }
                    else await writer.WriteEndAsync(ct);
                }
                finally { writer?.Dispose(); }
                return;
            }
            // not streamed yet on this platform: the connector's own (capped) result, converted
            if (fallback == null) throw new NotSupportedException($"Streaming isn't available for {connectionDb.PlatformName} yet.");
            var result = await fallback(request);
            var cols = result.Output?.Columns?.Select(c => (c.Name ?? "", c.Type ?? "")).ToList() ?? new();
            var data = result.Output?.Rows?.Select(r => (IList<object?>)r.Cast<object?>().ToList()).ToList() ?? new();
            response.ContentType = ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType;
            response.Headers["X-VP-Capped"] = "1";
            response.Headers["Cache-Control"] = "no-store";
            await ValuePulse.Backend.API.Services.Data.ArrowResults.WriteAsync(cols, data, response.Body, ct);
        }

        public async Task<RepositoryQueryResponse> ExecuteQueryAsync(string entityId, QueryRequestModel payload)
        {
            try
            {
                _logger.LogInformation("Executing query for repository entity: {EntityId}", LogSafe.Clean(entityId));
                var repoId = "Table/" + entityId;

                var dataBaseVertex = await _arangoService.GetDatabaseByTableIdAsync(repoId);
                if (dataBaseVertex?.ConnectionId == null)
                {
                    throw new KeyNotFoundException($"Could not find a valid database or connection associated with entity '{entityId}'.");
                }

                var connectionDb = await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId));
                if (connectionDb == null)
                {
                    throw new KeyNotFoundException($"Connection with ID '{dataBaseVertex.ConnectionId}' not found in the database.");
                }

                QueryModel result;
                var cancellationToken = new CancellationToken();

                switch (connectionDb.PlatformName?.ToLower())
                {
                    case "databricks":
                        result = await _databricksRepository.ExecuteQuery(connectionDb, payload, cancellationToken);
                        break;
                    case "postgresql":
                        result = await _postgresRepository.ExecutePostgresQueryAsync(connectionDb, payload, cancellationToken);
                        break;
                    case "mysql":
                    case "mariadb":
                    case "clickhouse":
                        result = await _mysqlRepository.ExecuteMySqlQueryAsync(connectionDb, payload, cancellationToken);
                        break;
                    case "oracledb":
                        result = await _oracleRepository.ExecuteOracleQueryAsync(connectionDb, payload, cancellationToken);
                        break;
                    case "mssql":
                        result = await _sqlServerRepository.ExecuteSqlServerQueryAsync(connectionDb, payload, cancellationToken);
                        break;
                    case "snowflake":
                        result = await _snowflakeRepository.ExecuteQuery(connectionDb, payload, cancellationToken);
                        break;
                    case "bigquery":
                        result = await _bigQueryRepository.ExecuteQuery(connectionDb, payload, cancellationToken);
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported platform for querying: {connectionDb.PlatformName}");
                }

                if (result == null || !result.Success)
                {
                    var errorMessage = result?.ErrorMessage ?? "The query execution failed with an unknown error.";
                    _logger.LogError("Query execution failed for entity {EntityId}: {Error}", LogSafe.Clean(entityId), errorMessage);
                    throw new InvalidOperationException(errorMessage);
                }

                _logger.LogInformation("Successfully executed query in {ExecutionTime}ms.", result.ExecutionTimeMs);
                return MapQueryModelToResponse(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An unhandled exception occurred during query execution for entity {EntityId}", LogSafe.Clean(entityId));
                throw;
            }
        }

        /// <summary>
        /// Wiki data blocks: the first <paramref name="limit"/> + 1 rows of a catalog table (one extra, so the caller can tell the
        /// result was cut). Null when the table is no longer in the catalog. The caller has already checked the viewer's access.
        /// </summary>
        public async Task<bool> TableExistsAsync(string tableKey) =>
            (await _arangoService.GetTablesWithFullContextByAnyIdAsync("Table/" + tableKey, "Table")).FirstOrDefault()?.TableVertex != null;

        /// <summary>
        /// The plain statement that reads a whole catalog table (identifiers quoted for its platform), written by the server.
        /// Null when the table is not in the catalog. Linked spreadsheets run this and never SQL a client wrote.
        /// </summary>
        public async Task<(string Sql, string Name)?> BuildSelectAllAsync(string tableKey)
        {
            var tableId = "Table/" + tableKey;
            var context = (await _arangoService.GetTablesWithFullContextByAnyIdAsync(tableId, "Table")).FirstOrDefault();
            if (context?.TableVertex == null) return null;
            var table = UnifiedConverter.FromVertices(context.TableVertex, context.ColumnsWithProfiles.Select(c => c.Column).ToList());
            if (table == null) return null;
            string? platformName = null;
            var dataBaseVertex = await _arangoService.GetDatabaseByTableIdAsync(tableId);
            if (dataBaseVertex?.ConnectionId != null)
                platformName = (await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId)))?.PlatformName;
            return ($"SELECT * FROM {_dialectFactory.GetProvider(platformName).GetQualifiedTableName(table)}", table.Name);
        }

        public async Task<(string Name, QueryResultTable Result)?> ReadTableRowsAsync(string tableKey, int limit)
        {
            var tableId = "Table/" + tableKey;
            var context = (await _arangoService.GetTablesWithFullContextByAnyIdAsync(tableId, "Table")).FirstOrDefault();
            if (context?.TableVertex == null) return null;
            var table = UnifiedConverter.FromVertices(context.TableVertex, context.ColumnsWithProfiles.Select(c => c.Column).ToList());
            if (table == null) return null;
            string platformName = null;
            var dataBaseVertex = await _arangoService.GetDatabaseByTableIdAsync(tableId);
            if (dataBaseVertex?.ConnectionId != null)
                platformName = (await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId)))?.PlatformName;
            var sql = $"SELECT * FROM {_dialectFactory.GetProvider(platformName).GetQualifiedTableName(table)} LIMIT {limit + 1}";
            var run = await ExecuteQueryAsync(tableKey, new QueryRequestModel { Input = sql });
            return (table.Name, run.Output ?? new QueryResultTable());
        }

        /// <summary>
        /// Generates a comprehensive business glossary and data product specification sheet for a given table.
        /// This method fetches the table's schema and sample data, then uses the GlossaryGeneratorAgent
        /// to produce a detailed, business-friendly Markdown document.
        /// </summary>
        /// <param name="tableId">The full ArangoDB identifier for the table (e.g., "Table/12345").</param>
        /// <returns>A string containing the generated glossary in Markdown format, or null if the table is not found.</returns>
        public async Task<string> GenerateBusinessGlossaryAsync(string tableId)
        {
            _logger.LogInformation("Initiating business glossary generation for table: {TableId}", tableId);

            // 1. Fetch the table's schema and basic metadata.

            var context = (await _arangoService.GetTablesWithFullContextByAnyIdAsync(tableId, "Table")).FirstOrDefault();
            var unifiedTable = UnifiedConverter.FromVertices(context.TableVertex, context.ColumnsWithProfiles.Select(c => c.Column).ToList());

            if (unifiedTable == null)
            {
                _logger.LogWarning("Glossary generation failed: Could not find table with ID {TableId}.", tableId);
                return null;
            }

            // Determine the platform so we can quote the table identifier correctly in the generated sample query.
            string platformName = null;
            try
            {
                var dataBaseVertex = await _arangoService.GetDatabaseByTableIdAsync(tableId);
                if (dataBaseVertex?.ConnectionId != null)
                {
                    var connectionDb = await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId));
                    platformName = connectionDb?.PlatformName;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not determine platform for table {TableId}; using unquoted identifier.", tableId);
            }

            // 2. Fetch a sample of data from the source table for contextual analysis.
            QueryResultTable sampleData = null;
            try
            {
                // The ExecuteQueryAsync method expects the key part of the ID, not the full "Table/..." string.
                var tableKey = tableId.Split('/').LastOrDefault();
                if (string.IsNullOrEmpty(tableKey))
                {
                    _logger.LogWarning("Invalid tableId format for glossary generation: {TableId}", tableId);
                    return null;
                }

                var selectQuery = $"SELECT * FROM {_dialectFactory.GetProvider(platformName).GetQualifiedTableName(unifiedTable)} LIMIT 10";
                var queryRequestModel = new QueryRequestModel { Input = selectQuery };

                var queryResult = await ExecuteQueryAsync(tableKey, queryRequestModel);

                if (queryResult?.Output != null && queryResult.Output.Rows.Any())
                {
                    sampleData = queryResult.Output;
                    _logger.LogInformation("Successfully fetched {RowCount} sample rows for glossary context.", sampleData.Rows.Count);
                }
                else
                {
                    _logger.LogWarning("Could not fetch sample data for table {TableId}. A high-quality glossary cannot be generated without it.", tableId);
                    // Returning an error is better than a low-quality output in this case; an empty table is said plainly
                    return queryResult?.Output != null
                        ? "# Error\n\nThis table has no data yet, so the AI has nothing to describe. Try again once data is loaded, or write the glossary yourself."
                        : "# Error\n\nWe couldn't reach this table's data right now. Please try again in a few minutes.";
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to fetch sample data for table {TableId} during glossary generation.", tableId);
                return $"# Error\n\nAn exception occurred while fetching sample data for table `{context.TableVertex.FullName}`: {ex.Message}";
            }

            // 3. Instantiate the agent and generate the glossary. 
            var markdownGlossary = await _glossaryGeneratorAgent.GenerateGlossaryAsync(unifiedTable, sampleData);

            _logger.LogInformation("Successfully generated business glossary for table: {TableId}", tableId);

            // 4. Return the final Markdown document.
            return markdownGlossary;
        }

        /// <summary>
        /// Generates a holistic business glossary for a 360-degree product by fetching schemas and
        /// sample data for all its constituent tables and passing them to the AI agent.
        /// </summary>
        /// <param name="productName">The display name of the 360 product.</param>
        /// <param name="tableIds">A list of ArangoDB table IDs (e.g., "Table/12345") that make up the product.</param>
        /// <returns>A single, cohesive Markdown-formatted glossary for the entire product.</returns>
        public async Task<string> GenerateProduct360GlossaryAsync(string productName, List<string> tableIds)
        {
            _logger.LogInformation("Initiating 360 Product glossary generation for: {ProductName}", productName);

            if (tableIds == null || !tableIds.Any())
            {
                _logger.LogWarning("Glossary generation for product {ProductName} failed: No table IDs provided.", productName);
                return null;
            }

            var unifiedTables = new List<UnifiedTable>();
            var sampleDataList = new List<QueryResultTable>();

            foreach (var tableId in tableIds)
            {
                try
                {
                    // 1. Fetch the table's schema and basic metadata.
                    var context = (await _arangoService.GetTablesWithFullContextByAnyIdAsync(tableId, "Table")).FirstOrDefault();
                    if (context?.TableVertex == null)
                    {
                        _logger.LogWarning("Could not find schema for table ID {TableId} while generating 360 glossary. Skipping this table.", tableId);
                        continue; // Skip to the next table
                    }
                    var unifiedTable = UnifiedConverter.FromVertices(context.TableVertex, context.ColumnsWithProfiles.Select(c => c.Column).ToList());
                    unifiedTables.Add(unifiedTable);

                    // Determine the platform so we can quote the table identifier correctly in the generated sample query.
                    string platformName = null;
                    try
                    {
                        var dataBaseVertex = await _arangoService.GetDatabaseByTableIdAsync(tableId);
                        if (dataBaseVertex?.ConnectionId != null)
                        {
                            var connectionDb = await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId));
                            platformName = connectionDb?.PlatformName;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not determine platform for table {TableId}; using unquoted identifier.", tableId);
                    }

                    // 2. Fetch a sample of data from the source table.
                    var tableKey = tableId.Split('/').LastOrDefault();
                    var selectQuery = $"SELECT * FROM {_dialectFactory.GetProvider(platformName).GetQualifiedTableName(unifiedTable)} LIMIT 10";
                    var queryRequestModel = new QueryRequestModel { Input = selectQuery };
                    var queryResult = await ExecuteQueryAsync(tableKey, queryRequestModel);

                    if (queryResult?.Output != null && queryResult.Output.Rows.Any())
                    {
                        sampleDataList.Add(queryResult.Output);
                        _logger.LogInformation("Successfully fetched {RowCount} sample rows for table {TableName} in product {ProductName}.", queryResult.Output.Rows.Count, context.TableVertex.FullName, productName);
                    }
                    else
                    {
                        _logger.LogWarning("Could not fetch sample data for table {TableId}. It will be excluded from the 360 glossary context.", tableId);
                        // Add a dummy entry to keep lists in sync, or handle more gracefully. For simplicity, we add an empty result.
                        sampleDataList.Add(new QueryResultTable { Columns = new List<QueryResultColumn>(), Rows = new List<List<object>>() });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to fetch data for table {TableId} during 360 glossary generation for product {ProductName}. Skipping this table.", tableId, productName);
                }
            }

            if (!unifiedTables.Any())
            {
                _logger.LogError("Could not fetch metadata for any tables for product {ProductName}. Aborting glossary generation.", productName);
                return $"# Error\n\nFailed to retrieve schema information for any of the datasets listed in the product '{productName}'.";
            }

            // 3. Instantiate the agent and generate the holistic glossary.
            var markdownGlossary = await _glossaryGeneratorAgent.GenerateProduct360GlossaryAsync(productName, unifiedTables, sampleDataList);

            _logger.LogInformation("Successfully generated 360 Product business glossary for: {ProductName}", productName);

            // 4. Return the final Markdown document.
            return markdownGlossary;
        }

        #endregion

        #region Private Mapping Helpers

        private RepositoryQueryResponse MapQueryModelToResponse(QueryModel queryModel)
        {
            var queryResultTable = new QueryResultTable();

            if (queryModel.Output?.Columns?.Data != null)
            {
                queryResultTable.Columns = queryModel.Output.Columns.Data.Select(col => new QueryResultColumn
                {
                    Type = col.Type,
                    Name = col.Name
                }).ToList();
            }

            if (queryModel.Output?.Rows?.Data != null)
            {
                queryResultTable.Rows = queryModel.Output.Rows.Data;
            }

            return new RepositoryQueryResponse
            {
                Output = queryResultTable
            };
        }

        private async Task<RepositoryBase?> MapLineageTableReferenceToRepo(LineageTableReference refItem)
        {
            // 1. Handle Tables (Standard)
            if (refItem.SourceType == "table" && refItem.TableInfo != null)
            {
                var fullTableName = $"{refItem.TableInfo.CatalogName}.{refItem.TableInfo.SchemaName}.{refItem.TableInfo.Name}";

                // Try to find the vertex in Arango to get its metadata (ID, etc)
                var tableVertex = await _arangoService.GetTableByFullNameAsync(fullTableName);

                if (tableVertex != null)
                {
                    // If exists in our graph, return full details
                    var tableDto = await _arangoService.GetTableWithColumnsByIdAsync(tableVertex.Id);
                    return MapTableDtoToRepo(tableDto) as RepositoryTable;
                }
                else
                {
                    // If it's an external table (not in our catalog yet), return a lightweight object
                    // columns come from the source system with the lineage, so external tables can still be traced by column
                    var definitions = (refItem.Columns ?? new List<ColumnVertex>()).Select(MapColumnVertexToDefinition).ToList();
                    return new RepositoryTable
                    {
                        Id = fullTableName, // Fallback ID
                        Name = refItem.TableInfo.Name,
                        Path = fullTableName,
                        Type = RepositoryType.Table, // IMPORTANT for UI icons
                        Note = "External Table",
                        Definitions = definitions,
                        Figure = new Figure { Label = FigureType.Columns, Value = definitions.Count }
                    };
                }
            }

            // 2. Handle Files
            if (refItem.SourceType == "file" && refItem.FileInfo != null)
            {
                return new RepositoryFile
                {
                    Id = refItem.FileInfo.Path, // ID must be unique
                    Name = System.IO.Path.GetFileName(refItem.FileInfo.Path),
                    Path = refItem.FileInfo.Path,
                    Type = RepositoryType.File,
                    Figure = new Figure { Label = FigureType.Size, Value = 0 }
                };
            }

            // 3. Handle Jobs (The "Job Only" Node)
            if (refItem.SourceType == "job" && refItem.JobInfos.Any())
            {
                var job = refItem.JobInfos.First();
                return MapJobToRepo(job); // Use existing helper
            }

            // 4. Handle Dashboards
            if (refItem.SourceType == "dashboard" && refItem.DashboardInfos.Any())
            {
                var db = refItem.DashboardInfos.First();
                return MapDashboardToRepo(db); // Use existing helper
            }

            // 5. Handle Notebooks
            if ((refItem.SourceType == "notebook" || refItem.NotebookInfos.Any()) && refItem.TableInfo == null)
            {
                var nb = refItem.NotebookInfos.First();
                return MapNotebookToRepo(nb);
            }

            // 6. Handle Pipelines (DLT)
            if ((refItem.SourceType == "pipeline" || refItem.PipelineInfos.Any()) && refItem.TableInfo == null)
            {
                var pipe = refItem.PipelineInfos.First();
                return MapPipelineToRepo(pipe);
            }

            return null;
        }

        private RepositoryBase MapDatabaseDtoToRepo(DatabaseWithSchemasDto dbDto)
        {
            var dbRepo = MapDatabaseVertexToRepo(dbDto.Database) as RepositoryDatabase;
            dbRepo.Items = dbDto.Schemas.Select(s => MapSchemaDtoToRepo(s, dbRepo.Path)).ToList();
            dbRepo.Figure = new Figure { Label = FigureType.Schemas, Value = dbRepo.Items.Count };
            return dbRepo;
        }

        private RepositoryBase MapSchemaDtoToRepo(SchemaWithTablesDto schemaDto, string parentPath)
        {
            var schemaRepo = MapSchemaVertexToRepo(schemaDto.Schema, parentPath) as RepositorySchema;
            if (schemaDto.TableDTOs != null)
                schemaRepo.Items = schemaDto.TableDTOs.Select(MapTableDtoToRepo).ToList();
            schemaRepo.Figure = new Figure { Label = FigureType.Tables, Value = schemaRepo.Items?.Count ?? 0 };
            return schemaRepo;
        }

        private RepositoryBase MapDatabaseVertexToRepo(DatabaseVertex dbVertex) => new RepositoryDatabase
        {
            Id = dbVertex.Key,
            Name = dbVertex.Name,
            Path = dbVertex.Name,
            Platform = this.PlatformProfile
        };

        private RepositoryBase MapSchemaVertexToRepo(SchemaVertex schemaVertex, string parentPath = null) => new RepositorySchema
        {
            Id = schemaVertex.Key,
            Name = schemaVertex.Name,
            Path = string.IsNullOrEmpty(parentPath) ? schemaVertex.Name : $"{parentPath}.{schemaVertex.Name}"
        };

        private RepositoryBase MapTableVertexToRepo(TableVertex tableVertex) => new RepositoryTable
        {
            Id = tableVertex.Key,
            Name = tableVertex.Name,
            Path = tableVertex.FullName,
            Note = tableVertex.Summary,
            Figure = new Figure { Label = FigureType.Rows, Value = tableVertex.RowCount },
            Icon = tableVertex.Icon,
            Color = tableVertex.Color,
            FriendlyName = tableVertex.FriendlyName
        };

        private RepositoryBase MapTableDtoToRepo(TableWithColumnsDto tableDto)
        {
            var tableRepo = MapTableVertexToRepo(tableDto.Table) as RepositoryTable;
            tableRepo.Definitions = tableDto.Columns.Select(MapColumnVertexToDefinition).ToList();
            tableRepo.Figure = new Figure { Label = FigureType.Columns, Value = tableRepo.Definitions.Count };
            return tableRepo;
        }

        private RepositoryBase MapHierarchyAndTableDtoToRepo(TableHierarchyDto hierarchy, TableWithColumnsDto tableWithColumns, string? platformName = null)
        {
            var tableRepo = MapTableDtoToRepo(tableWithColumns) as RepositoryTable;
            tableRepo.Note = tableWithColumns.Table.Summary;

            var schemaRepo = MapSchemaVertexToRepo(hierarchy.Schema) as RepositorySchema;
            schemaRepo.Items = new List<RepositoryBase> { tableRepo };
            schemaRepo.Figure = new Figure { Label = FigureType.Tables, Value = 1 };

            if (ShouldFlattenDatabase(platformName))
                return schemaRepo;

            var dbRepo = MapDatabaseVertexToRepo(hierarchy.Database) as RepositoryDatabase;
            dbRepo.Items = new List<RepositoryBase> { schemaRepo };
            dbRepo.Figure = new Figure { Label = FigureType.Schemas, Value = 1 };

            return dbRepo;
        }

        private static bool ShouldFlattenDatabase(string? platformName)
        {
            // For platforms where the database instance is implicit, expose Schema -> Table only.
            var flattenedPlatforms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "oracledb",
                "postgresql"
            };

            return platformName != null && flattenedPlatforms.Contains(platformName);
        }

        private Definition MapColumnVertexToDefinition(ColumnVertex col) => new Definition
        {
            Id = col.Key,
            Name = col.Name,
            Note = col.Description ?? col.Comment,
            Type = MapDataTypeToColumnType(col.DataType),
            Ordinal = col.OrdinalPosition,
            Classification = col.Classification.ToClassification(),
            Tags = col.Tags,
            Stewardship = col.Stewardship,
            Values = col.Values,
            Facts = col.Facts
        };

        private static ColumnType MapDataTypeToColumnType(string dataType) => ColumnTypes.FromDataType(dataType);

        private RepositoryTable MapEnrichedDataToRepositoryTable(TableVertex originalTable, UnifiedTable enrichedTable,
                                                string summary, List<SuggestedRule> rules)
        {
            var repoTable = new RepositoryTable
            {
                Id = originalTable.Key,
                Name = originalTable.Name,
                Path = originalTable.FullName,
                Type = RepositoryType.Table,
                Note = summary,
                Figure = new Figure { Label = FigureType.Rows, Value = originalTable.RowCount },
                Definitions = new List<Definition>(),
                Icon = originalTable.Icon,
                Color = originalTable.Color,
                FriendlyName = originalTable.FriendlyName
            };

            var ruleDefinitions = _ruleSuggesterAgent._ruleDefinitions;

            foreach (var enrichedColumn in enrichedTable.Columns)
            {
                var columnRules = rules
                    .Where(r => r.TargetType.Equals("Column", StringComparison.OrdinalIgnoreCase)
                                && r.TargetName.Equals(enrichedColumn.Name, StringComparison.OrdinalIgnoreCase))
                    .Select(r => RuleMapper.MapSuggestedRuleToQualityRule(r, ruleDefinitions))
                    .ToList();

                var definition = new Definition
                {
                    Id = enrichedColumn.Id,
                    Name = enrichedColumn.Name,
                    Type = MapDataTypeToColumnType(enrichedColumn.DataType),
                    Note = enrichedColumn.Description ?? enrichedColumn.BusinessMeaning,
                    Ordinal = enrichedColumn.OrdinalPosition,
                    Classification = enrichedColumn.Classification.ToClassification(),
                    Rules = columnRules
                };

                repoTable.Definitions.Add(definition);
            }

            return repoTable;
        }

        public static List<Classification> MapToClassificationList(List<DataClassification> sources)
        {
            if (sources == null || !sources.Any())
                return new List<Classification>();

            return sources.Select(source => new Classification
            {
                Semantic = new SemanticClassification
                {
                    Key = source.CategoryKey,
                    Label = source.CategoryLabel
                },
                Attribute = new AttributeClassification
                {
                    Key = source.AttributeKey,
                    Label = source.AttributeLabel
                }
            }).ToList();
        }

        private List<Condition> MapJsonElementToConditions(JsonElement parameters)
        {
            var conditions = new List<Condition>();

            if (parameters.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in parameters.EnumerateObject())
                {
                    conditions.Add(new Condition
                    {
                        Id = prop.Name,
                        Label = prop.Name,
                        Value = prop.Value.ValueKind switch
                        {
                            JsonValueKind.String => prop.Value.GetString(),
                            JsonValueKind.Number => prop.Value.GetDouble(),
                            JsonValueKind.True => true,
                            JsonValueKind.False => false,
                            JsonValueKind.Null => null,
                            _ => prop.Value.GetRawText()
                        },
                        Type = prop.Value.ValueKind.ToString()
                    });
                }
            }

            return conditions;
        }

        private RepositoryBase MapNotebookToRepo(NotebookInfo nb)
        {
            return new RepositoryNotebook
            {
                Id = nb.NotebookId,
                Name = "Notebook", // Or use a specific name if available
                Path = nb.Path ?? nb.NotebookId,
                NotebookId = nb.NotebookId,
                Url = nb.Url,
                // Figure is optional, helpful for UI scaling
                Figure = new Figure { Label = FigureType.Size, Value = 1 }
            };
        }

        
        private RepositoryBase MapPipelineToRepo(PipelineInfo pipe)
        {
            return new RepositoryPipeline
            {
                Id = pipe.PipelineId,
                Name = pipe.PipelineName ?? "DLT Pipeline",
                Path = pipe.PipelineId,
                PipelineId = pipe.PipelineId,
                Figure = new Figure { Label = FigureType.Size, Value = 1 }
            };
        }

         
        private RepositoryBase MapQueryToRepo(QueryInfo q)
        {
            return new RepositoryQuery
            {
                Id = q.QueryId,
                Name = "SQL Query",
                Path = q.QueryId, // ID is often the only unique identifier
                QueryId = q.QueryId,
                QueryText = q.QueryText,
                Figure = new Figure { Label = FigureType.Size, Value = 1 }
            };
        }

        private RepositoryBase MapJobToRepo(JobInfo job)
        {
            return new RepositoryJob
            {
                Id = job.JobId,      
                Name = job.JobName ?? "Databricks Job",
                Path = job.JobId,
                JobId = job.JobId,
                Url = job.Url,
                Type = RepositoryType.Job, // <--- Ensure RepositoryJob sets this or you set it here
                Figure = new Figure { Label = FigureType.Size, Value = 1 }
            };
        }

        private RepositoryBase MapDashboardToRepo(DashboardInfo db)
        {
            return new RepositoryDashboard
            {
                Id = db.DashboardId, // <--- Unique ID
                Name = db.DashboardName ?? "Dashboard",
                Path = db.DashboardId,
                DashboardId = db.DashboardId,
                Url = db.Url,
                Type = RepositoryType.Dashboard, // <--- Ensure type is set
                Figure = new Figure { Label = FigureType.Size, Value = 1 }
            };
        }

        public static class ClassificationMapper
        {
            public static Classification MapClassification(string businessRole, string sensitivity)
            {
                if (string.IsNullOrWhiteSpace(businessRole) && string.IsNullOrWhiteSpace(sensitivity))
                    return null;

                return new Classification
                {
                    Semantic = new SemanticClassification
                    {
                        Key = businessRole?.ToLowerInvariant() ?? "unknown",
                        Label = businessRole ?? "Unknown"
                    },
                    Attribute = new AttributeClassification
                    {
                        Key = sensitivity?.ToLowerInvariant() ?? "none",
                        Label = sensitivity ?? "None"
                    }
                };
            }
        }


     

        /// <summary>
        /// Recursively merges repository hierarchy nodes (Databases and Schemas) 
        /// to combine disjointed trees from multiple assets into a single view.
        /// </summary>
        private IEnumerable<RepositoryBase> MergeRepositoryItems(IEnumerable<RepositoryBase> items)
        {
            if (items == null || !items.Any())
                return new List<RepositoryBase>();

            // Group by ID (e.g., Database Key) to find duplicates that need merging
            var groups = items.GroupBy(x => x.Id);
            var mergedList = new List<RepositoryBase>();

            foreach (var group in groups)
            {
                var primary = group.First();

                // If only one item in group, no merging needed, just add it
                if (group.Count() == 1)
                {
                    mergedList.Add(primary);
                    continue;
                }

                if (primary is RepositoryDatabase dbPrimary)
                {
                    // Gather all schemas from all instances of this database
                    var allSchemas = group.OfType<RepositoryDatabase>()
                                           .Where(x => x.Items != null)
                                           .SelectMany(x => x.Items);

                    // Recurse to merge schemas
                    dbPrimary.Items = MergeRepositoryItems(allSchemas).ToList();

                    // Update the Figure (counter) if it exists
                    if (dbPrimary.Figure != null && dbPrimary.Figure.Label == FigureType.Schemas)
                    {
                        dbPrimary.Figure.Value = dbPrimary.Items.Count;
                    }
                    mergedList.Add(dbPrimary);
                }
                else if (primary is RepositorySchema schemaPrimary)
                {
                    // Gather all tables from all instances of this schema
                    var allTables = group.OfType<RepositorySchema>()
                                           .Where(x => x.Items != null)
                                           .SelectMany(x => x.Items);

                    // Recurse (usually hits the base case for Tables, but good for safety)
                    schemaPrimary.Items = MergeRepositoryItems(allTables).ToList();

                    // Update the Figure (counter) if it exists
                    if (schemaPrimary.Figure != null && schemaPrimary.Figure.Label == FigureType.Tables)
                    {
                        schemaPrimary.Figure.Value = schemaPrimary.Items.Count;
                    }
                    mergedList.Add(schemaPrimary);
                }
                else
                {
                    // Leaf nodes (Tables) or other types are just added
                    mergedList.Add(primary);
                }
            }

            return mergedList;
        }

        #endregion
    }
}