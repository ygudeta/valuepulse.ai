using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Repository.Helper;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service
{
    public partial class OntologyGraphExplorerService : IOntologyGraphExplorerService
    {
        private readonly ArangoGraphService _arango;
        private readonly ISemanticViewRepository _semanticViewRepo;
        private readonly ConceptResolutionTool _conceptResolutionTool;
        private readonly OntologyTraversalTool _ontologyTraversalTool;
        private readonly SqlGenerationTool _sqlGenerationTool;
        private readonly OntologyInstanceSqlTool _ontologyInstanceSqlTool;
        private readonly SqlExecutionTool _sqlExecutionTool;
        private readonly IOntologyShaclService _ontologyShacl;
        private readonly AppDbContext _dbContext;
        private readonly PostgresRepository _postgresRepo;
        private readonly MySQLRepository _mysqlRepo;
        private readonly OracleRepository _oracleRepo;
        private readonly DatabricksRepository _databricksRepo;
        private readonly SQLServerRepository _sqlServerRepo;
        private readonly SnowflakeRepository _snowflakeRepo;
        private readonly BigQueryRepository _bigQueryRepo;
        private readonly ILogger<OntologyGraphExplorerService> _logger;

        public OntologyGraphExplorerService(
            ArangoGraphService arango,
            ISemanticViewRepository semanticViewRepo,
            ConceptResolutionTool conceptResolutionTool,
            OntologyTraversalTool ontologyTraversalTool,
            SqlGenerationTool sqlGenerationTool,
            OntologyInstanceSqlTool ontologyInstanceSqlTool,
            SqlExecutionTool sqlExecutionTool,
            IOntologyShaclService ontologyShacl,
            AppDbContext dbContext,
            PostgresRepository postgresRepo,
            MySQLRepository mysqlRepo,
            OracleRepository oracleRepo,
            DatabricksRepository databricksRepo,
            SQLServerRepository sqlServerRepo,
            SnowflakeRepository snowflakeRepo,
            BigQueryRepository bigQueryRepo,
            ValuePulse.Backend.Connectors.AI.OpenAIService openAi,
            Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
            ILogger<OntologyGraphExplorerService> logger,
            IServiceProvider services)
        {
            _services = services;
            _openAi = openAi;
            _cache = cache;
            _arango = arango;
            _semanticViewRepo = semanticViewRepo;
            _conceptResolutionTool = conceptResolutionTool;
            _ontologyTraversalTool = ontologyTraversalTool;
            _sqlGenerationTool = sqlGenerationTool;
            _ontologyInstanceSqlTool = ontologyInstanceSqlTool;
            _sqlExecutionTool = sqlExecutionTool;
            _ontologyShacl = ontologyShacl;
            _dbContext = dbContext;
            _postgresRepo = postgresRepo;
            _mysqlRepo = mysqlRepo;
            _oracleRepo = oracleRepo;
            _databricksRepo = databricksRepo;
            _sqlServerRepo = sqlServerRepo;
            _snowflakeRepo = snowflakeRepo;
            _bigQueryRepo = bigQueryRepo;
            _logger = logger;
        }

        public async Task<OntologyGraphResponseDto> GetFullGraphAsync(string productId)
        {
            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var properties = await _arango.GetOntologyPropertiesByProductIdAsync(productId);

            var datatypeProps = properties
                .Where(p => p.Kind == PropertyKind.DatatypeProperty)
                .ToList();

            var objectProps = properties
                .Where(p => p.Kind == PropertyKind.ObjectProperty)
                .ToList();

            var conceptById = concepts.ToDictionary(c => c.Id, c => c);
            var conceptByIri = concepts.ToDictionary(c => c.Iri, c => c);

            var conceptDtos = new List<OntologyGraphConceptDto>();
            foreach (var concept in concepts)
            {
                var dtProps = datatypeProps
                    .Where(p => p.DomainIri == concept.Iri)
                    .Take(5)
                    .ToList();

                long? instanceCount = null;
                if (concept.MappedTableIds?.Any() == true)
                {
                    var tableId = concept.MappedTableIds.First();
                    var stats = await _arango.GetTableStatsForTable(tableId);
                    var stat = stats.FirstOrDefault();                    if (stat?.EstimatedRowCount != null)
                        instanceCount = stat.EstimatedRowCount.Value;
                }

                conceptDtos.Add(new OntologyGraphConceptDto
                {
                    Key = concept.Id,
                    Iri = concept.Iri,
                    Name = concept.Label,
                    Description = concept.Description,
                    Type = concept.Type,
                    Symbol = concept.Symbol,
                    Color = concept.Color,
                    MappedTables = concept.MappedTableIds ?? new List<string>(),
                    DatatypeProperties = dtProps.Select(p => new DatatypePropertyDto
                    {
                        Name = p.Label,
                        DataType = p.XsdRange ?? "xsd:string",
                        Description = p.Description
                    }).ToList(),
                    SubClassOf = concept.SubClassOfIris ?? new List<string>(),
                    AttributeCount = dtProps.Count,
                    InstanceCount = instanceCount
                });
            }

            var edgeDtos = new List<OntologyGraphEdgeDto>();
            foreach (var objProp in objectProps)
            {
                if (string.IsNullOrEmpty(objProp.DomainIri) || string.IsNullOrEmpty(objProp.RangeIri))
                    continue;
                if (!conceptByIri.TryGetValue(objProp.DomainIri, out var sourceConcept))
                    continue;
                if (!conceptByIri.TryGetValue(objProp.RangeIri, out var targetConcept))
                    continue;

                var inverseProp = objectProps.FirstOrDefault(p =>
                    p.Iri == objProp.InverseIri);

                edgeDtos.Add(new OntologyGraphEdgeDto
                {
                    Source = sourceConcept.Id,
                    Target = targetConcept.Id,
                    SourceName = sourceConcept.Label,
                    TargetName = targetConcept.Label,
                    Label = objProp.Verb ?? objProp.Label,
                    Inverse = inverseProp?.Verb ?? inverseProp?.Label ?? "",
                    Description = objProp.Description,
                    Cardinality = objProp.Cardinality
                });
            }

            return new OntologyGraphResponseDto
            {
                Domain = ontology?.Domain ?? ontology?.Content?.Domain ?? "",
                Description = ontology?.Content?.Description ?? "",
                Concepts = conceptDtos,
                Edges = edgeDtos
            };
        }

        public async Task<GraphTraverseResponseDto> TraverseAsync(string productId, GraphTraverseRequest request)
        {
            if (string.IsNullOrEmpty(request.InstanceKey))
                return await TraverseConceptInstancesAsync(productId, request);
            else
                return await TraverseInstanceNeighborsAsync(productId, request);
        }

        private async Task<GraphTraverseResponseDto> TraverseConceptInstancesAsync(string productId, GraphTraverseRequest request)
        {
            var concept = await _arango.GetVertexByIdAsync<OntologyConceptVertex>(request.ConceptId);
            if (concept == null)
                return new GraphTraverseResponseDto { SourceConceptId = request.ConceptId };

            var mappedTableIds = concept.MappedTableIds ?? new List<string>();
            if (!mappedTableIds.Any())
                return new GraphTraverseResponseDto { SourceConceptId = request.ConceptId };

            var tableId = mappedTableIds.First();
            var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
            if (view == null)
                return new GraphTraverseResponseDto { SourceConceptId = request.ConceptId };

            var tableName = await ResolveTableNameAsync(tableId, view);

            var tableColumnVertices = await SafeGetColumnsForTableAsync(tableId);
            var pkColName = ResolvePkColumnName(tableColumnVertices, view, tableName);

            var connection = await GetProductConnectionAsync(productId);
            if (connection == null)
                return new GraphTraverseResponseDto { SourceConceptId = request.ConceptId };

            var dialect = GetDialect(connection);
            var dataSql = BuildSelect(dialect, tableName, null, request.Limit);
            var countSql = BuildCountSelect(dialect, tableName);
            var dataResult = await ExecuteRawSqlAsync(connection, dataSql, dialect, request.Limit);
            var countResult = await ExecuteRawSqlAsync(connection, countSql, dialect);

            long totalCount = 0;
            if (countResult?.Output?.Rows?.Data?.Any() == true)
            {
                var firstRow = countResult.Output.Rows.Data[0];
                if (firstRow?.Count > 0 && long.TryParse(firstRow[0]?.ToString(), out var cnt))
                    totalCount = cnt;
            }

            var nodes = new List<DataNodeDto>();
            if (dataResult?.Output?.Rows?.Data != null)
            {
                var cols = dataResult.Output.Columns?.Data ?? new List<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>();
                foreach (var row in dataResult.Output.Rows.Data)
                {
                    var attrs = new Dictionary<string, object>();
                    var label = "";
                    var pkValue = (object)null;

                    for (int i = 0; i < cols.Count && i < row.Count; i++)
                    {
                        var colName = cols[i].Name;
                        attrs[colName] = row[i];

                        if (pkColName != null && string.Equals(colName, pkColName, StringComparison.OrdinalIgnoreCase))
                            pkValue = row[i];
                        else if (label == "" && row[i] != null)
                            label = row[i].ToString();
                    }

                    if (label == "" && pkValue != null)
                        label = $"{concept.Label}#{pkValue}";

                    var nodeId = pkValue != null
                        ? $"{ExtractTableShortName(tableName)}:{pkValue}"
                        : $"{ExtractTableShortName(tableName)}:{Guid.NewGuid():N}";

                    nodes.Add(new DataNodeDto
                    {
                        Id = nodeId,
                        ConceptKey = request.ConceptId,
                        ConceptType = concept.Label,
                        Label = label,
                        PrimaryKey = pkColName != null ? new PrimaryKeyDto
                        {
                            Column = pkColName,
                            Value = pkValue
                        } : null,
                        Attributes = attrs
                    });
                }
            }

            return new GraphTraverseResponseDto
            {
                Nodes = nodes,
                Edges = new List<DataEdgeDto>(),
                Pagination = new GraphPaginationDto
                {
                    Total = totalCount,
                    Returned = nodes.Count,
                    HasMore = totalCount > request.Limit,
                    Limit = request.Limit
                },
                SourceConceptId = request.ConceptId
            };
        }

        private async Task<GraphTraverseResponseDto> TraverseInstanceNeighborsAsync(string productId, GraphTraverseRequest request)
        {
            var concept = await _arango.GetVertexByIdAsync<OntologyConceptVertex>(request.ConceptId);
            if (concept == null)
                return new GraphTraverseResponseDto { SourceConceptId = request.ConceptId };

            var outgoing = await _arango.GetObjectPropertiesForConceptAsync(request.ConceptId);
            if (!outgoing.Any())
                return new GraphTraverseResponseDto { SourceConceptId = request.ConceptId };

            var connection = await GetProductConnectionAsync(productId);
            if (connection == null)
                return new GraphTraverseResponseDto { SourceConceptId = request.ConceptId };

            var dialect = GetDialect(connection);

            var allNodes = new List<DataNodeDto>();
            var allEdges = new List<DataEdgeDto>();
            long totalRows = 0;

            foreach (var edge in outgoing)
            {
                var targetConceptId = edge.ToId;
                var targetConcept = await _arango.GetVertexByIdAsync<OntologyConceptVertex>(targetConceptId);
                if (targetConcept == null) continue;

                var targetTableIds = targetConcept.MappedTableIds ?? new List<string>();
                if (!targetTableIds.Any()) continue;

                var targetTableId = targetTableIds.First();
                var targetView = await _semanticViewRepo.GetLatestViewForTableAsync(targetTableId);
                if (targetView == null) continue;

                var sourceTableIds = concept.MappedTableIds ?? new List<string>();
                if (!sourceTableIds.Any()) continue;

                var sourceTableId = sourceTableIds.First();
                var sourceView = await _semanticViewRepo.GetLatestViewForTableAsync(sourceTableId);
                if (sourceView == null) continue;

                var targetTableName = await ResolveTableNameAsync(targetTableId, targetView);
                var sourceTableName = await ResolveTableNameAsync(sourceTableId, sourceView);

                // Authoritative schema from the graph for the target side.
                var targetColumnVertices = await SafeGetColumnsForTableAsync(targetTableId);

                // Primary: declared FK on the target table referencing the source table.
                // The filter below ("target.fk = source instance key") is only valid in
                // this direction, so resolve the target-side FK column directly.
                var fkColumn = targetColumnVertices.FirstOrDefault(c =>
                    c.IsForeignKey && TableNamesMatch(c.ReferencedTable, sourceTableName))?.Name;

                // Fallback: parse the inferred JoinExpression when no FK is declared.
                if (string.IsNullOrEmpty(fkColumn))
                {
                    var fkRel = targetView.Relationships?.FirstOrDefault(r =>
                        r.TargetTableId == sourceTableId || r.JoinExpression?.Contains(sourceTableId.Split('/').Last()) == true);

                    if (fkRel == null)
                        fkRel = sourceView.Relationships?.FirstOrDefault(r =>
                            r.TargetTableId == targetTableId || r.JoinExpression?.Contains(targetTableId.Split('/').Last()) == true);

                    if (fkRel != null)
                        fkColumn = ExtractFkColumnFromJoin(fkRel.JoinExpression, targetTableName);
                }

                if (string.IsNullOrEmpty(fkColumn)) continue;

                var targetPkColName = ResolvePkColumnName(targetColumnVertices, targetView, targetTableName);

                var neighborWhereClause = $"{QuoteIdentifier(fkColumn, dialect)} = '{request.InstanceKey.Replace("'", "''")}'";
                var dataSql = BuildSelect(dialect, targetTableName, null, request.Limit, 0, neighborWhereClause);
                var countSql = BuildCountSelect(dialect, targetTableName, neighborWhereClause);

                var dataResult = await ExecuteRawSqlAsync(connection, dataSql, dialect, request.Limit);
                var countResult = await ExecuteRawSqlAsync(connection, countSql, dialect);

                if (countResult?.Output?.Rows?.Data?.Any() == true)
                {
                    var firstRow = countResult.Output.Rows.Data[0];
                    if (firstRow?.Count > 0 && long.TryParse(firstRow[0]?.ToString(), out var cnt))
                        totalRows += cnt;
                }

                if (dataResult?.Output?.Rows?.Data != null)
                {
                    var cols = dataResult.Output.Columns?.Data ?? new List<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>();
                    foreach (var row in dataResult.Output.Rows.Data)
                    {
                        var attrs = new Dictionary<string, object>();
                        var label = "";
                        var pkValue = (object)null;

                        for (int i = 0; i < cols.Count && i < row.Count; i++)
                        {
                            var colName = cols[i].Name;
                            attrs[colName] = row[i];

                            if (targetPkColName != null && string.Equals(colName, targetPkColName, StringComparison.OrdinalIgnoreCase))
                                pkValue = row[i];
                            else if (label == "" && row[i] != null)
                                label = row[i].ToString();
                        }

                        if (label == "" && pkValue != null)
                            label = $"{targetConcept.Label}#{pkValue}";

                        var nodeId = pkValue != null
                            ? $"{ExtractTableShortName(targetTableName)}:{pkValue}"
                            : $"{ExtractTableShortName(targetTableName)}:{Guid.NewGuid():N}";

                        allNodes.Add(new DataNodeDto
                        {
                            Id = nodeId,
                            ConceptKey = targetConceptId,
                            ConceptType = targetConcept.Label,
                            Label = label,
                            PrimaryKey = targetPkColName != null ? new PrimaryKeyDto
                            {
                                Column = targetPkColName,
                                Value = pkValue
                            } : null,
                            Attributes = attrs
                        });

                        var sourceNodeId = $"{ExtractTableShortName(sourceView.Provenance?.SourceTable ?? ExtractTableFromId(concept.MappedTableIds?.FirstOrDefault()))}:{request.InstanceKey}";

                        allEdges.Add(new DataEdgeDto
                        {
                            Source = nodeId,
                            Target = sourceNodeId,
                            Verb = edge.Verb ?? edge.InverseVerb ?? "",
                            FkColumn = fkColumn,
                            FkValue = request.InstanceKey
                        });
                    }
                }
            }

            return new GraphTraverseResponseDto
            {
                Nodes = allNodes,
                Edges = allEdges,
                Pagination = new GraphPaginationDto
                {
                    Total = totalRows,
                    Returned = allNodes.Count,
                    HasMore = totalRows > request.Limit,
                    Limit = request.Limit
                },
                SourceConceptId = request.ConceptId
            };
        }

        public async Task<GraphQueryResponseDto> QueryAsync(string productId, string query, int limit = 50)
        {
            limit = Math.Max(1, limit);

            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            if (!concepts.Any())
                return new GraphQueryResponseDto { Reasoning = "No ontology concepts found for this product." };

            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            var allEntities = ontology?.Content?.Entities ?? new List<BusinessEntity>();
            var allRelationships = ontology?.Content?.Relationships ?? new List<SemanticEdge>();

            var resolvedConcepts = await _conceptResolutionTool.ResolveAsync(query, concepts);
            if (!resolvedConcepts.Any())
                return new GraphQueryResponseDto { Reasoning = "Could not resolve any concepts from the query." };

            var conceptIds = resolvedConcepts.Select(c => c.Id).ToList();
            var traversalObj = await _ontologyTraversalTool.ExecuteAsync(
                new Dictionary<string, object>
                {
                    { "concept_ids", conceptIds },
                    { "max_hops", 3 }
                },
                new OrchestrationContext());

            var traversalResults = traversalObj as List<OntologyTraversalResult> ?? new List<OntologyTraversalResult>();
            if (!traversalResults.Any())
                traversalResults = resolvedConcepts.Select(c => new OntologyTraversalResult
                {
                    ConceptId = c.Id,
                    Label = c.Label,
                    Iri = c.Iri,
                    TableIds = c.MappedTableIds ?? new List<string>(),
                    Path = new List<string>(),
                    Distance = 0
                }).ToList();

            var allTableIds = traversalResults
                .SelectMany(t => t.TableIds ?? new List<string>())
                .Concat(resolvedConcepts.SelectMany(c => c.MappedTableIds ?? new List<string>()))
                .Distinct()
                .ToList();

            var scopedViews = new List<SemanticViewVertex>();
            foreach (var tableId in allTableIds)
            {
                var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
                if (view != null)
                    scopedViews.Add(view);
            }

            var conceptPath = new List<ConceptPathNode>();
            var visitedIds = new HashSet<string>();
            conceptPath.Add(new ConceptPathNode
            {
                ConceptId = resolvedConcepts[0].Id,
                Label = resolvedConcepts[0].Label,
                Depth = 0,
                ViaEdge = null
            });
            visitedIds.Add(resolvedConcepts[0].Id);
            foreach (var t in traversalResults.OrderBy(t => t.Distance))
            {
                if (visitedIds.Add(t.ConceptId))
                {
                    conceptPath.Add(new ConceptPathNode
                    {
                        ConceptId = t.ConceptId,
                        Label = t.Label,
                        Depth = t.Distance,
                        ViaEdge = t.Path?.FirstOrDefault()
                    });
                }
            }

            var viewSummaries = scopedViews.Select(v => new ScopedViewSummary
            {
                TableId = v.TableId,
                TableName = v.Provenance?.SourceTable ?? ExtractTableNameFromId(v.TableId),
                MeasureCount = v.Measures?.Count ?? 0,
                DimensionCount = v.Dimensions?.Count ?? 0,
                RelationshipCount = v.Relationships?.Count ?? 0
            }).ToList();

            var response = new GraphQueryResponseDto
            {
                ConceptPath = conceptPath,
                ResolvedConcepts = resolvedConcepts.Select(c => c.Label).ToList(),
                ScopedViews = viewSummaries
            };

            var connection = await GetProductConnectionAsync(productId);
            if (connection == null)
            {
                response.Reasoning = $"Resolved '{string.Join("', '", resolvedConcepts.Select(c => c.Label))}' but no data connection is configured for this product, so no data could be fetched.";
                return response;
            }

            var dialect = GetDialect(connection);
            var yaml = SemanticModelMapper.ToSemanticModelYaml(
                scopedViews.Select(v => new SemanticViewWithProfilesDto { View = v }).ToList(),
                dialect: dialect);

            var context = new OrchestrationContext
            {
                Message = query,
                OntologyConcepts = concepts,
                SemanticViews = scopedViews,
                ScopedYaml = yaml,
                Connection = connection
            };

            string generatedSql;
            try
            {
                var sqlResult = await _sqlGenerationTool.ExecuteAsync(
                    new Dictionary<string, object> { { "user_request", query } },
                    context);
                generatedSql = sqlResult?.ToString() ?? "";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "SQL generation failed for graph query");
                response.Reasoning = $"SQL generation failed: {ex.Message}";
                return response;
            }
            response.Sql = generatedSql;

            var results = new List<Dictionary<string, object>>();
            if (!string.IsNullOrEmpty(generatedSql))
            {
                try
                {
                    context.SqlState.LastExecutedSql = generatedSql;
                    var queryResult = await ExecuteRawSqlAsync(connection, generatedSql, dialect, limit);

                    if (queryResult?.Output?.Rows?.Data != null)
                    {
                        var cols = queryResult.Output.Columns?.Data ?? new List<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>();
                        foreach (var row in queryResult.Output.Rows.Data)
                        {
                            var dict = new Dictionary<string, object>();
                            for (int i = 0; i < cols.Count && i < row.Count; i++)
                                dict[cols[i].Name] = row[i];
                            results.Add(dict);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "SQL execution failed for graph query");
                    response.Reasoning = $"SQL execution failed: {ex.Message}";
                }
            }
            response.Results = results;

            // Instance graph using the same node/edge model as /ontology/graph/{key}.
            var resolvedLabels = resolvedConcepts.Select(c => c.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var scopedEntityIds = allEntities.Where(e => resolvedLabels.Contains(e.Name)).Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var primaryEntity = allEntities.FirstOrDefault(e => resolvedLabels.Contains(e.Name) && e.MappedTableIds?.Any() == true);

            if (primaryEntity != null)
            {
                try
                {
                    var graph = await BuildInstanceGraphAsync(connection, dialect, primaryEntity, allEntities, allRelationships, scopedEntityIds, limit, limit);
                    response.Nodes = graph.Nodes;
                    response.Edges = graph.Edges;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Instance graph build failed for graph query");
                }
            }

            response.Reasoning = response.Reasoning ?? $"Resolved '{string.Join("', '", resolvedConcepts.Select(c => c.Label))}' from query. Traversed {traversalResults.Count} related concepts across {allTableIds.Count} tables.";
            return response;
        }

        public async Task<ConceptDetailDto> GetConceptDetailAsync(string productId, string conceptKey)
        {
            var conceptId = conceptKey.Contains("/") ? conceptKey : $"OntologyConcept/{conceptKey}";
            var concept = await _arango.GetVertexByIdAsync<OntologyConceptVertex>(conceptId);
            if (concept == null) return null;

            var dtProps = await _arango.GetDatatypePropertiesForConceptAsync(concept.Iri);
            var outgoing = await _arango.GetObjectPropertiesForConceptAsync(conceptId);
            var incoming = await _arango.GetIncomingObjectPropertiesAsync(conceptId);
            var mappedTables = await _arango.GetMappedTablesAsync(conceptId);

            var constraints = await _ontologyShacl.GetConstraintsAsync(productId);
            var conceptConstraints = constraints
                .Where(c => c.TargetClassIri == concept.Iri)
                .ToList();

            var sampleData = new List<Dictionary<string, object>>();
            var connection = await GetProductConnectionAsync(productId);
            if (connection != null && mappedTables.Any())
            {
                try
                {
                    var tableName = mappedTables.First().TableName;
                    var sampleDialect = GetDialect(connection);
                    var sampleSql = BuildSelect(sampleDialect, tableName, null, 5);
                    var sampleResult = await ExecuteRawSqlAsync(connection, sampleSql, sampleDialect, 5);
                    if (sampleResult?.Output?.Rows?.Data != null)
                    {
                        var cols = sampleResult.Output.Columns?.Data ?? new List<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>();
                        foreach (var row in sampleResult.Output.Rows.Data)
                        {
                            var dict = new Dictionary<string, object>();
                            for (int i = 0; i < cols.Count && i < row.Count; i++)
                                dict[cols[i].Name] = row[i];
                            sampleData.Add(dict);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to fetch sample data for concept {ConceptId}", LogSafe.Clean(conceptId));
                }
            }

            return new ConceptDetailDto
            {
                Key = concept.Id,
                Iri = concept.Iri,
                Name = concept.Label,
                Description = concept.Description,
                Type = concept.Type,
                Color = concept.Color,
                Symbol = concept.Symbol,
                SubClassOf = concept.SubClassOfIris ?? new List<string>(),
                MappedTables = mappedTables.Select(t => new TableSummaryDto
                {
                    TableId = t.TableId,
                    TableName = t.TableName,
                    Schema = t.Schema,
                    Database = t.Database,
                    ColumnCount = t.ColumnCount,
                    EstimatedRows = t.EstimatedRows
                }).ToList(),
                DatatypeProperties = dtProps.Select(p => new DatatypePropertyDetailDto
                {
                    Name = p.Label,
                    Iri = p.Iri,
                    DataType = p.XsdRange ?? "xsd:string",
                    Description = p.Description
                }).ToList(),
                OutgoingRelationships = outgoing.Select(r => new RelationshipDetailDto
                {
                    Verb = r.Verb ?? "",
                    TargetConcept = r.TargetConceptLabel,
                    TargetConceptId = r.TargetConceptKey,
                    Cardinality = r.Cardinality,
                    Description = r.Description
                }).ToList(),
                IncomingRelationships = incoming.Select(r => new RelationshipDetailDto
                {
                    Verb = r.Verb ?? "",
                    TargetConcept = r.TargetConceptLabel,
                    TargetConceptId = r.TargetConceptKey,
                    Cardinality = r.Cardinality,
                    Description = r.Description
                }).ToList(),
                Constraints = conceptConstraints.Select(c =>
                {
                    string type = c.ConstraintType;
                    string value = "";
                    if (c.MinCount.HasValue) { type = "minCount"; value = c.MinCount.Value.ToString(); }
                    else if (c.MaxCount.HasValue) { type = "maxCount"; value = c.MaxCount.Value.ToString(); }
                    else if (c.MinInclusive.HasValue) { type = "minInclusive"; value = c.MinInclusive.Value.ToString(); }
                    else if (c.MaxInclusive.HasValue) { type = "maxInclusive"; value = c.MaxInclusive.Value.ToString(); }
                    else if (!string.IsNullOrEmpty(c.Pattern)) { type = "pattern"; value = c.Pattern; }

                    return new ConstraintDetailDto
                    {
                        Property = c.PropertyIri?.Split('/').LastOrDefault() ?? "",
                        Type = type,
                        Value = value,
                        Severity = c.Severity ?? "Violation"
                    };
                }).ToList(),
                SampleData = sampleData
            };
        }

        public async Task<ConceptDataResult> GetConceptDataAsync(string productId, string key, string linkedConcept = null, string item = null, int skip = 0, int limit = 50)
        {
            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            if (ontology?.Content == null)
                return new ConceptDataResult(null, 0, null);

            var entity = ontology.Content.Entities?.FirstOrDefault(e =>
                e.ShortId == key || e.Id == key || e.Id == $"products.ontology.data.{key}.json");
            if (entity == null)
                return new ConceptDataResult(null, 0, null);

            await UseViewerAsync(productId);
            if (EntityHidden(entity))
                return new ConceptDataResult(new List<OntologyItemRow>(), 0, new OntologyDataNotice
                {
                    Code = "restricted",
                    Message = $"Only the product's owners can see {entity.Name} rows.",
                });

            if (entity.MappedTableIds?.Any() != true)
                return new ConceptDataResult(new List<OntologyItemRow>(), 0, null);

            var tableId = entity.MappedTableIds.First();
            var connection = await GetProductConnectionAsync(productId);
            if (connection == null)
                return new ConceptDataResult(new List<OntologyItemRow>(), 0, null);

            var dialect = GetDialect(connection);
            var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
            var tableName = await ResolveTableNameAsync(tableId, view);
            var tableColumnVertices = await SafeGetColumnsForTableAsync(tableId);
            var pkColName = ResolvePkColumnName(tableColumnVertices, view, tableName);

            if (!string.IsNullOrEmpty(linkedConcept) && !string.IsNullOrEmpty(item))
            {
                var sourceEntity = ontology.Content.Entities?.FirstOrDefault(e =>
                    e.ShortId == linkedConcept || e.Id == linkedConcept || e.Id == $"products.ontology.data.{linkedConcept}.json");

                if (sourceEntity?.MappedTableIds?.Any() == true)
                {
                    var sourceTableId = sourceEntity.MappedTableIds.First();
                    var sourceView = await _semanticViewRepo.GetLatestViewForTableAsync(sourceTableId);
                    var sourceTableName = await ResolveTableNameAsync(sourceTableId, sourceView);
                    var sourceColumnVertices = await SafeGetColumnsForTableAsync(sourceTableId);
                    var sourcePkColName = ResolvePkColumnName(sourceColumnVertices, sourceView, sourceTableName);

                    // Resolve the link pair BIDIRECTIONALLY -- the same resolver the graph uses.
                    // Every join path (e.g. a flight links to its departure AND arrival airport).
                    var declared = (ontology.Content.Relationships ?? new())
                        .Where(r => (r.SourceEntityId == entity.Id && r.TargetEntityId == sourceEntity.Id) || (r.SourceEntityId == sourceEntity.Id && r.TargetEntityId == entity.Id))
                        .Select(r => DeclaredJoin(r, entity.Id, tableColumnVertices, sourceColumnVertices))
                        .Where(x => x != null).SelectMany(x => x).Distinct().ToList();
                    var linkPairs = declared.Count > 0 ? declared : ResolveAllLinkColumns(
                        tableColumnVertices, tableName, tableId, view,
                        sourceColumnVertices, sourceTableName, sourceTableId, sourceView);

                    if (linkPairs.Count > 0)
                    {
                        // Find the clicked source row. The graph links by join-column VALUE, so we
                        // need that row's real join value, not its key.
                        var sourceItem = await FindSourceItemAsync(connection, dialect, item, sourceEntity, sourceTableName,
                            sourcePkColName, sourceColumnVertices);
                        var sourceLabel = sourceItem?.Values?.FirstOrDefault()?.ToString() ?? sourceEntity.Name;

                        if (sourceItem == null)
                        {
                            _logger.LogWarning("Linked-data lookup could not find source row '{Item}' of {SourceTable}.", LogSafe.Clean(item), sourceTableName);
                            return new ConceptDataResult(new List<OntologyItemRow>(), 0, new OntologyDataNotice
                            {
                                Code = "source-not-found",
                                Message = $"Couldn't find this {sourceEntity.Name} record again in {sourceTableName} — it may have changed since the list was loaded. Go back and reopen it.",
                            });
                        }

                        // One predicate per path that has a value on the source row, OR-ed together.
                        var predicates = new List<string>();
                        var used = new List<(string TargetCol, string SourceCol, object Value)>();
                        foreach (var (tCol, sCol) in linkPairs)
                        {
                            var v = GetValueByColumn(sourceItem, sCol);
                            if (v == null || v is DBNull || string.IsNullOrEmpty(v.ToString())) continue;
                            var pred = BuildEqualityPredicate(tCol, v, dialect);
                            if (string.IsNullOrEmpty(pred)) continue;
                            predicates.Add(pred);
                            used.Add((tCol, sCol, v));
                        }
                        var sourceCol = string.Join(" / ", linkPairs.Select(p => p.RightCol).Distinct(StringComparer.OrdinalIgnoreCase));
                        if (predicates.Count == 0)
                        {
                            // Not an error: the source record simply isn't linked (e.g. a delayed flight with
                            // no disruption_id). Say so instead of showing a generic "no data".
                            return new ConceptDataResult(new List<OntologyItemRow>(), 0, new OntologyDataNotice
                            {
                                Code = "no-link-value",
                                Message = $"{sourceEntity.Name} {sourceLabel} has no {entity.Name}: its {sourceCol} is empty in the source data, so nothing is linked.",
                                Column = sourceCol,
                            });
                        }

                        var whereClause = predicates.Count == 1 ? predicates[0] : string.Join(" OR ", predicates.Select(p => $"({p})"));
                        var targetCol = used[0].TargetCol;
                        var joinValue = used.Count == 1 ? used[0].Value : string.Join(", ", used.Select(u => $"{u.SourceCol} = {u.Value}"));
                        if (!string.IsNullOrEmpty(whereClause))
                        {
                            var linkedDataSql = BuildSelect(dialect, tableName, null, limit, skip, whereClause, pkColName);
                            var linkedCountSql = BuildCountSelect(dialect, tableName, whereClause);
                            var linkedResult = await ExecuteRawSqlAsync(connection, linkedDataSql, dialect, limit, skip);
                            var linkedRows = ToItemRows(BuildItemRows(linkedResult, entity, tableName, pkColName, skip, tableColumnVertices), entity.Id);
                            var linkedTotal = await ExecuteCountAsync(connection, dialect, linkedCountSql, linkedRows.Count);

                            OntologyDataNotice notice = null;
                            if (linkedTotal == 0)
                                notice = new OntologyDataNotice
                                {
                                    Code = "no-match",
                                    Message = used.Count == 1
                                        ? $"{sourceEntity.Name} {sourceLabel} points to {sourceCol} = {joinValue}, but no {entity.Name} record has that value."
                                        : $"{sourceEntity.Name} {sourceLabel} points to {joinValue}, but no {entity.Name} record matches.",
                                    Column = sourceCol,
                                };
                            else if (used.Count == 1 && linkedTotal > 1 && string.Equals(targetCol, pkColName, StringComparison.OrdinalIgnoreCase))
                                // We matched on the target's own id column, which should pick ONE record. More than
                                // one means the source reuses ids (disruption.disruption_id) -- warn so users don't
                                // read every match as the cause. Ordinary 1:N links (route -> flights) aren't flagged.
                                notice = new OntologyDataNotice
                                {
                                    Code = "shared-link-value",
                                    Message = $"{linkedTotal} {entity.Name} records share {targetCol} = {joinValue}. The source data reuses this value, so not all of them may relate to {sourceEntity.Name} {sourceLabel}.",
                                    Column = targetCol,
                                };
                            return new ConceptDataResult(linkedRows, linkedTotal, notice);
                        }
                    }
                    // Join columns not resolvable -> fall through to unfiltered listing below.
                }
            }

            // Without an explicit order the connector's paginator falls back to ORDER BY 1 (the
            // first physical column), which is not unique for most tables, so rows could repeat
            // or vanish between pages. Order by the identity column when we have one.
            var dataSql = BuildSelect(dialect, tableName, null, limit, skip, null, pkColName);
            var countSql = BuildCountSelect(dialect, tableName);
            var dataResult = await ExecuteRawSqlAsync(connection, dataSql, dialect, limit, skip);
            var rows = ToItemRows(BuildItemRows(dataResult, entity, tableName, pkColName, skip, tableColumnVertices), entity.Id);
            var total = await ExecuteCountAsync(connection, dialect, countSql, rows.Count);
            return new ConceptDataResult(rows, total, null);
        }

        private const char RowHashSeparator = '~';

        /// <summary>Splits an identity key "&lt;short&gt;-&lt;id&gt;[~&lt;hash&gt;]" into its id value; null when the key isn't in that form.</summary>
        public static string ParseIdentityKey(string key, string shortId)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(shortId)) return null;
            var prefix = shortId + "-";
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            var rest = key.Substring(prefix.Length);
            var sep = rest.LastIndexOf(RowHashSeparator);
            // Only strip a well-formed 8-hex hash suffix, so ids that contain '~' survive.
            if (sep > 0 && rest.Length - sep - 1 == 8 && rest.Substring(sep + 1).All(Uri.IsHexDigit))
                rest = rest.Substring(0, sep);
            return rest.Length == 0 ? null : rest;
        }

        /// <summary>
        /// Re-reads the clicked source row. Identity keys are fetched directly with WHERE id = value
        /// (any page, any table size); other keys fall back to scanning the first rows in the same
        /// order the listing uses. Rows are rebuilt with BuildItemRows so keys compare exactly.
        /// </summary>
        private async Task<ConceptItem> FindSourceItemAsync(ConnectionDB connection, string dialect, string item,
            BusinessEntity sourceEntity, string sourceTableName, string sourcePkColName, IReadOnlyList<ColumnVertex> sourceColumns)
        {
            var shortId = sourceEntity.ShortId ?? ExtractTableShortName(sourceTableName);
            var idValue = string.IsNullOrEmpty(sourcePkColName) ? null : ParseIdentityKey(item, shortId);
            if (idValue != null)
            {
                var where = BuildEqualityPredicate(sourcePkColName, idValue, dialect);
                var sql = BuildSelect(dialect, sourceTableName, null, MaxLinkedSourceScan, 0, where, sourcePkColName);
                var result = await ExecuteRawSqlAsync(connection, sql, dialect, MaxLinkedSourceScan, 0);
                var candidates = BuildItemRows(result, sourceEntity, sourceTableName, sourcePkColName, 0, sourceColumns);
                var exact = candidates.FirstOrDefault(i => string.Equals(i.Key, item, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;
                // A declared PK listed alone may come back hashed if the lookup saw duplicates; one row is unambiguous.
                if (candidates.Count == 1) return candidates[0];
                // Also match on the row hash alone in case the id form differs between list and lookup.
                var hash = item.Length > 9 && item[^9] == RowHashSeparator ? item[^8..] : null;
                if (hash != null)
                {
                    var byHash = candidates.FirstOrDefault(i => i.Key.EndsWith(RowHashSeparator + hash, StringComparison.OrdinalIgnoreCase));
                    if (byHash != null) return byHash;
                }
            }

            var scanSql = BuildSelect(dialect, sourceTableName, null, MaxLinkedSourceScan, 0, null, sourcePkColName);
            var scan = await ExecuteRawSqlAsync(connection, scanSql, dialect, MaxLinkedSourceScan, 0);
            return BuildItemRows(scan, sourceEntity, sourceTableName, sourcePkColName, 0, sourceColumns)
                .FirstOrDefault(i => string.Equals(i.Key, item, StringComparison.OrdinalIgnoreCase));
        }

        private static List<OntologyItemRow> ToItemRows(List<ConceptItem> items, string entityKey)
            => items.Select(i => new OntologyItemRow { Key = i.Key, Name = i.Name, Values = i.Values, Entity = entityKey, Fields = SourceFields(i) }).ToList();

        // Working item: projected `Values` (for output, aligned to the entity's
        // declared attributes) plus a `Raw` column->value map used only for
        // FK-based edge linking. Raw is never serialized.
        /// <summary>The row's columns as the source names them (our own helper columns left out).</summary>
        private static Dictionary<string, object> SourceFields(ConceptItem item) =>
            item.Raw?.Where(kv => !string.Equals(kv.Key, "vp_rn", StringComparison.OrdinalIgnoreCase) && !string.Equals(kv.Key, "rank_value", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(kv => kv.Key, kv => item.Hidden?.Contains(kv.Key) == true ? Masked : kv.Value is DBNull ? null : kv.Value, StringComparer.OrdinalIgnoreCase);

        private sealed class RelLoad
        {
            public SemanticEdge Rel { get; set; }
            public string OtherId { get; set; }
            public BusinessEntity OtherEntity { get; set; }
            public string TableId { get; set; }
            public string TableName { get; set; }
            public SemanticViewVertex View { get; set; }
            public IReadOnlyList<ColumnVertex> Columns { get; set; }
            public List<(string RootCol, string OtherCol, List<ConceptItem> Items)> Paths { get; set; }
        }

        private class ConceptItem
        {
            public string Key { get; set; }
            public string Name { get; set; }
            public List<object> Values { get; set; } = new();
            public Dictionary<string, object> Raw { get; set; } = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>Columns this viewer may not see (masked on output; Raw keeps the real values for joins).</summary>
            public HashSet<string> Hidden { get; set; }
        }

        // Retains a loaded branch concept's rows + schema after the root loop so a
        // second pass can link branches to each other (mesh edges) in memory.
        private class LoadedBranch
        {
            public string TableId { get; set; }
            public string TableName { get; set; }
            public SemanticViewVertex View { get; set; }
            public IReadOnlyList<ColumnVertex> Columns { get; set; }
            public List<ConceptItem> Items { get; set; }
        }

        // Materializes SQL rows into concept items. `Values` are positional to
        // entity.KeyAttributes (the curated schema exposed by /ontology). Each value
        // is resolved by matching the attribute name to a physical SQL column:
        //   1. direct normalized name match (handles casing/separator gaps), then
        //   2. a bridge through ColumnVertex metadata (DisplayName/Synonyms/BusinessRole)
        //      so a business label like "Tail Number" resolves to e.g. "tail_no".
        // PK (ColumnVertex IsPrimaryKey) drives the item key; display name uses the
        // first/last/name heuristic over the raw columns.
        private List<ConceptItem> BuildItemRows(QueryModel result, BusinessEntity entity, string tableName,
            string pkColumnName, int skip, IReadOnlyList<ColumnVertex> columnVertices)
        {
            var items = new List<ConceptItem>();
            if (result?.Output?.Rows?.Data == null) return items;

            var sqlCols = result.Output.Columns?.Data ?? new List<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>();
            var attrSchema = entity.KeyAttributes ?? new List<EntityAttribute>();
            var shortId = entity.ShortId ?? ExtractTableShortName(tableName);

            // Normalized (alphanumeric-only, lowercase) index of the SQL columns.
            var sqlIndexByNorm = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < sqlCols.Count; i++)
            {
                var norm = NormalizeColumnName(sqlCols[i]?.Name);
                if (norm != null && !sqlIndexByNorm.ContainsKey(norm))
                    sqlIndexByNorm[norm] = i;
            }

            // Attribute business-name -> physical column name, via ColumnVertex
            // metadata, used as a fallback when the direct name match misses.
            var attrNameIndex = BuildAttributeNameIndex(columnVertices);

            // First pass: materialize each row's raw map, projected values, display
            // name, resolved PK value, and a content signature. The final key is
            // assigned in a second pass, because the PK column is only usable as an
            // identity key if it is BOTH non-null and distinct across the result set.
            // A mis-flagged column or a leaked FK produces duplicate pk values, which
            // would otherwise collapse distinct rows into a single graph node.
            var pending = new List<(Dictionary<string, object> Raw, List<object> Values, string Name, string PkPart, string FirstAttr, string Signature)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pkReliable = !string.IsNullOrEmpty(pkColumnName);
            // Only a PK the source declares is trusted to be unique on its own. An inferred
            // "<table>_id" column is a strong hint but real feeds reuse ids (airlines.flight
            // repeats flight_id hourly), so its keys also carry a content hash.
            var pkDeclared = !string.IsNullOrEmpty(pkColumnName) && columnVertices?.Any(c =>
                c.IsPrimaryKey && string.Equals(c.Name, pkColumnName, StringComparison.OrdinalIgnoreCase)) == true;
            // The first KeyAttribute is the entity's business code (route code, flight
            // number, tail number...): a real, queryable identity. We prefer it over an
            // opaque hash so a node key can be used to filter linked data downstream.
            var firstAttrReliable = attrSchema.Count > 0;

            for (int rowIndex = 0; rowIndex < result.Output.Rows.Data.Count; rowIndex++)
            {
                var row = result.Output.Rows.Data[rowIndex];

                var raw = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < sqlCols.Count && i < row.Count; i++)
                {
                    var colName = sqlCols[i]?.Name;
                    if (!string.IsNullOrEmpty(colName) && !raw.ContainsKey(colName))
                        raw[colName] = row[i];
                }

                // Project onto the entity's curated attributes, positionally.
                var values = new List<object>(attrSchema.Count);
                var firstAttrIdx = -1;
                foreach (var attr in attrSchema)
                {
                    var idx = IndexForAttribute(attr, sqlIndexByNorm, attrNameIndex, columnVertices);
                    if (values.Count == 0) firstAttrIdx = idx;
                    values.Add(idx >= 0 && idx < row.Count ? row[idx] : null);
                }

                object pkValue = !string.IsNullOrEmpty(pkColumnName) && raw.TryGetValue(pkColumnName, out var pkv) ? pkv : null;
                var displayName = ResolveDisplayName(raw, values, entity);
                var pkPart = (pkValue == null || Convert.IsDBNull(pkValue) || string.IsNullOrEmpty(pkValue.ToString()))
                    ? null
                    : pkValue.ToString();
                var firstPart = (values.Count > 0 && values[0] != null && !(values[0] is DBNull) && !string.IsNullOrEmpty(values[0].ToString()))
                    ? values[0].ToString()
                    : null;

                // When the label would come from the first attribute but that attribute is a
                // link to another table (booking.flight_id), every booking of a flight got the
                // same label ("Booking FLT-0000005" x5). Label by the row's own id instead, or,
                // for junction rows with no own id, by both linked values.
                var firstAttrColumn = attrSchema.Count > 0 && firstAttrIdx >= 0 && firstAttrIdx < sqlCols.Count ? sqlCols[firstAttrIdx]?.Name : null;
                if (displayName == FallbackLabel(entity, values) && IsForeignIdColumn(firstAttrColumn, pkColumnName))
                {
                    if (pkPart != null)
                        displayName = $"{entity?.Name} {pkPart}".Trim();
                    else
                    {
                        var parts = values.Where(v => v != null && !(v is DBNull) && !string.IsNullOrEmpty(v.ToString())).Take(2).Select(v => v.ToString()).ToList();
                        if (parts.Count > 1) displayName = $"{entity?.Name} {string.Join(" · ", parts)}".Trim();
                    }
                }

                // A reliable identity must be non-null and unique across the fetched
                // sample. The first collision demotes that candidate so distinct rows
                // never share a key (which would collapse graph nodes AND make the key
                // ambiguous for linked-data lookups).
                if (pkReliable && (pkPart == null || !seen.Add("pk:" + pkPart)))
                    pkReliable = false;
                if (firstAttrReliable && (firstPart == null || !seen.Add("fa:" + firstPart)))
                    firstAttrReliable = false;

                var signature = BuildRowSignature(sqlCols, row);
                pending.Add((raw, values, displayName ?? entity.Name, pkPart, firstPart, signature));
            }

            // Second pass: assign keys. Prefer the most queryable unique identity
            // (resolved PK, then the first business attribute) so the key is a real
            // value callers can filter on. Fall back to a stable content hash only
            // when no unique identity exists -- that case can't be queried by key but
            // stays unique and dedupable across branch loads.
            foreach (var p in pending)
            {
                // Identity form "<short>-<id>[~<rowhash>]" is parseable by the linked-data lookup
                // (ParseIdentityKey), which fetches the row with WHERE <id> = <value> instead
                // of hoping it falls inside a scan window; the hash picks the exact row when
                // the id is shared.
                var key = p.PkPart != null
                    ? (pkDeclared && pkReliable ? $"{shortId}-{p.PkPart}" : $"{shortId}-{p.PkPart}{RowHashSeparator}{StableShortHash(p.Signature)}")
                    : firstAttrReliable ? $"{shortId}-{p.FirstAttr}"
                    : $"{shortId}-{StableShortHash(p.Signature)}";

                items.Add(new ConceptItem
                {
                    Key = key,
                    Name = p.Name,
                    Values = p.Values,
                    Raw = p.Raw
                });
            }

            DisambiguateNames(items);
            MaskItems(items, entity, columnVertices);
            return items;
        }

        /// <summary>
        /// Repeated labels ("Disruption SLC" x5, "Flight DL9744" x3) tell a reader nothing. Append the
        /// next attribute values (type, date, route...) to repeated labels until they differ, up to 3 extra.
        /// </summary>
        private static void DisambiguateNames(List<ConceptItem> items)
        {
            static string Fmt(object v) => v switch
            {
                null => null,
                DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm"),
                DateTimeOffset d => d.ToString("yyyy-MM-dd"),
                _ => string.IsNullOrWhiteSpace(v.ToString()) ? null : v.ToString(),
            };
            for (var extra = 1; extra <= 3; extra++)
            {
                var dupes = items.GroupBy(i => i.Name ?? "").Where(g => g.Count() > 1).SelectMany(g => g).ToList();
                if (dupes.Count == 0) return;
                foreach (var it in dupes)
                {
                    var add = it.Values?.Skip(extra).Select(Fmt).FirstOrDefault(v => v != null && !(it.Name ?? "").Contains(v));
                    if (add != null) it.Name = $"{it.Name} · {add}";
                }
            }
        }

        // Deterministic row signature over the physical column order returned by the
        // SQL driver. Identical rows yield identical signatures (so shared neighbors
        // dedup correctly), while any differing column makes them distinct. Used as
        // the identity whenever no trustworthy primary key is available.
        private static string BuildRowSignature(
            IReadOnlyList<ValuePulse.Backend.Models.API.Explorer.ColumnInfo> sqlCols,
            IReadOnlyList<object> row)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < sqlCols.Count && i < row.Count; i++)
            {
                sb.Append(sqlCols[i]?.Name ?? string.Empty).Append('=').Append(row[i] ?? string.Empty).Append('|');
            }
            return sb.ToString();
        }

        // Process-independent 32-bit FNV-1a hash rendered as 8 lowercase hex chars.
        // Unlike string.GetHashCode (which is randomized per-process), this is stable
        // across calls and processes, which is required for content-derived node keys
        // to be dedupable across branch loads.
        private static string StableShortHash(string value)
        {
            const uint FnvOffset = 2166136261u;
            const uint FnvPrime = 16777619u;
            uint h = FnvOffset;
            unchecked
            {
                for (int i = 0; i < value.Length; i++)
                {
                    h ^= (uint)value[i];
                    h *= FnvPrime;
                }
            }
            return h.ToString("x8");
        }

        // Detects a non-discriminating (cartesian) join: when the resolved link
        // column is a shared dimension rather than a true FK (e.g. both route and
        // flight carry aircraft_id), matching produces a near-full cross product of
        // false edges. We treat a relationship as cartesian -- and drop its edges --
        // when matchCount reaches ~90% of leftCount*rightCount on a non-trivial grid.
        // Single-sided (many-to-one) joins are always preserved: with one side == 1
        // the product can never be "dense in both dimensions", so legit hubs survive.
        private static bool IsCartesianJoin(int leftCount, int rightCount, int matchCount)
        {
            if (leftCount <= 1 || rightCount <= 1) return false;
            var maxPossible = leftCount * rightCount;
            if (maxPossible < 12) return false;                 // skip micro-graphs
            return matchCount >= (maxPossible * 9) / 10;        // >= 90% density
        }

        // Resolves an attribute name to a SQL column index. Tries a direct normalized
        // match first, then bridges through ColumnVertex metadata (DisplayName /
        // Synonyms / BusinessRole / BusinessMeaning) to the physical column name.
        // Grounded path first: with column metadata available, an attribute reads exactly the
        // column OntologyGrounding resolves (its verified mapping, else an exact name/label
        // match) and nothing else -- an attribute that matches no column stays empty and is
        // flagged as ungrounded in the ontology, instead of being guessed here.
        private static int IndexForAttribute(EntityAttribute attr,
            IReadOnlyDictionary<string, int> sqlIndexByNorm,
            IReadOnlyDictionary<string, string> attrNameIndex,
            IReadOnlyList<ColumnVertex> columnVertices)
        {
            if (attr == null) return -1;
            if (columnVertices?.Count > 0)
            {
                var physical = OntologyGrounding.Resolve(attr.Name, attr.Column, columnVertices);
                var norm = NormalizeColumnName(physical);
                return norm != null && sqlIndexByNorm.TryGetValue(norm, out var i) ? i : -1;
            }
            return IndexForAttribute(attr.Name, sqlIndexByNorm, attrNameIndex);
        }

        private static int IndexForAttribute(string attrName,
            IReadOnlyDictionary<string, int> sqlIndexByNorm,
            IReadOnlyDictionary<string, string> attrNameIndex)
        {
            if (string.IsNullOrEmpty(attrName)) return -1;
            var norm = NormalizeColumnName(attrName);

            if (sqlIndexByNorm.TryGetValue(norm, out var direct)) return direct;

            if (attrNameIndex != null && attrNameIndex.TryGetValue(norm, out var physicalName))
            {
                var physNorm = NormalizeColumnName(physicalName);
                if (physNorm != null && sqlIndexByNorm.TryGetValue(physNorm, out var bridged)) return bridged;
            }
            return -1;
        }

        // Maps every normalized label we know for a column (its physical name plus its
        // semantic profile: DisplayName, Synonyms, BusinessRole, BusinessMeaning) to
        // that column's physical name. Lets business-label attributes find their column.
        private static Dictionary<string, string> BuildAttributeNameIndex(IReadOnlyList<ColumnVertex> columns)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (columns == null) return map;

            foreach (var c in columns)
            {
                if (string.IsNullOrEmpty(c?.Name)) continue;

                void Register(string label)
                {
                    var n = NormalizeColumnName(label);
                    if (n != null && !map.ContainsKey(n)) map[n] = c.Name;
                }

                Register(c.Name);
                Register(c.BusinessRole);
                Register(c.BusinessMeaning);

                var sp = c.SemanticProfile;
                if (sp != null)
                {
                    Register(sp.DisplayName);
                    if (sp.Synonyms != null)
                        foreach (var s in sp.Synonyms) Register(s);
                }
            }
            return map;
        }

        private static string NormalizeColumnName(string s)
        {
            if (s == null) return null;
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        // The label ResolveDisplayName produces when there is no human name column.
        private static string FallbackLabel(BusinessEntity entity, IReadOnlyList<object> values)
        {
            var firstValue = values.FirstOrDefault(v => v != null);
            var entityName = entity?.Name;
            if (!string.IsNullOrWhiteSpace(entityName) && firstValue != null) return $"{entityName} {firstValue}";
            return (firstValue ?? entityName)?.ToString();
        }

        /// <summary>An "*_id" column that isn't the row's own identity, i.e. a reference to another table.</summary>
        public static bool IsForeignIdColumn(string column, string ownIdColumn) =>
            !string.IsNullOrEmpty(column)
            && column.EndsWith("_id", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(column, ownIdColumn, StringComparison.OrdinalIgnoreCase);

        private static string ResolveDisplayName(IReadOnlyDictionary<string, object> raw, IReadOnlyList<object> values, BusinessEntity entity)
        {
            var firstNameValue = FindValueByColumnName(raw, n => n.Contains("first name") || n.Contains("firstname"));
            var lastNameValue = FindValueByColumnName(raw, n => n.Contains("last name") || n.Contains("lastname") || n.Contains("surname"));
            var nameValue = FindValueByColumnName(raw, n => n.Contains("name") && !n.Contains("id") && !n.Contains("key"));

            if (firstNameValue != null || lastNameValue != null)
            {
                var parts = new List<string>();
                if (firstNameValue != null) parts.Add(firstNameValue.ToString());
                if (lastNameValue != null) parts.Add(lastNameValue.ToString());
                return string.Join(" ", parts);
            }
            if (nameValue != null) return nameValue.ToString();

            // No human "name" column: build a friendly label from the entity's
            // business name + its identifying value (e.g. "Flight DL3984",
            // "Aircraft N545DN") instead of a bare technical code.
            var firstValue = values.FirstOrDefault(v => v != null);
            var entityName = entity?.Name;
            if (!string.IsNullOrWhiteSpace(entityName) && firstValue != null)
                return $"{entityName} {firstValue}";
            return (firstValue ?? entityName)?.ToString();
        }

        private static object FindValueByColumnName(IReadOnlyDictionary<string, object> raw, Func<string, bool> predicate)
        {
            foreach (var kv in raw)
            {
                // Normalize separators so physical names (first_name, last-name) match the label checks.
                var name = (kv.Key ?? "").ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');
                if (predicate(name))
                    return kv.Value;
            }
            return null;
        }

        public async Task<OntologyItemsGraph> GetConceptGraphAsync(string productId, string key, string query = null, int limitRoot = 10, int limitBranch = 10, bool includeScope = true)
        {
            // Opening the Graph tab again (or coming back to an entity) shouldn't re-query the warehouse:
            // the explore graph (no question) is kept for a few minutes.
            await UseViewerAsync(productId);
            if (!string.IsNullOrWhiteSpace(query) || includeScope)
                return await BuildConceptGraphAsync(productId, key, query, limitRoot, limitBranch, includeScope);
            // owners and everyone else see different values: never share a cached graph between them
            var cacheKey = $"concept-graph:{productId}:{key}:{limitRoot}:{limitBranch}:{EngineKey}:{(_viewerIsOwner ? "owner" : "reader")}";
            if (_cache.TryGetValue(cacheKey, out OntologyItemsGraph cached) && cached != null) return cached;
            var built = await BuildConceptGraphAsync(productId, key, query, limitRoot, limitBranch, includeScope);
            if (built != null && built.Nodes?.Count > 0) _cache.Set(cacheKey, built, TimeSpan.FromMinutes(5));
            return built;
        }

        private async Task<OntologyItemsGraph> BuildConceptGraphAsync(string productId, string key, string query, int limitRoot, int limitBranch, bool includeScope)
        {
            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            if (ontology?.Content == null)
                return null;

            var entity = ontology.Content.Entities?.FirstOrDefault(e =>
                e.ShortId == key || e.Id == key || e.Id == $"products.ontology.data.{key}.json");
            if (entity == null)
                return null;
            if (EntityHidden(entity))
                return new OntologyItemsGraph { Nodes = new List<OntologyItemNode>(), Edges = new List<OntologyEdge>() };

            var allEntities = ontology.Content.Entities ?? new List<BusinessEntity>();
            var allRelationships = ontology.Content.Relationships ?? new List<SemanticEdge>();
            var entityById = allEntities.ToDictionary(e => e.Id, e => e);

            var nodes = new List<OntologyItemNode>();
            var edges = new List<OntologyEdge>();

            var connection = await GetProductConnectionAsync(productId);
            if (connection == null || entity.MappedTableIds?.Any() != true)
            {
                // No backing data: emit the entity itself as a single empty-values node
                // plus structural edges to related entities (schema comes from /ontology).
                nodes.Add(new OntologyItemNode { Key = entity.Id, Name = entity.Name, Values = new List<object>(), Entity = entity.Id });
                foreach (var rel in allRelationships.Where(r => r.SourceEntityId == entity.Id || r.TargetEntityId == entity.Id))
                {
                    var otherId = rel.SourceEntityId == entity.Id ? rel.TargetEntityId : rel.SourceEntityId;
                    if (!entityById.TryGetValue(otherId, out var other)) continue;
                    nodes.Add(new OntologyItemNode { Key = other.Id, Name = other.Name, Values = new List<object>(), Entity = other.Id });
                    edges.Add(new OntologyEdge { Source = rel.SourceEntityId, Target = rel.TargetEntityId, Label = rel.RelationshipVerb, Description = rel.Description });
                }
                return new OntologyItemsGraph { Nodes = nodes, Edges = edges };
            }

            var dialect = GetDialect(connection);

            // Resolve query concepts for highlighting, and translate the natural-language
            // query into SQL via SqlGenerationTool so the root nodes reflect the actual ask
            // (e.g. "top 10 routes by booking"). Neighbor fan-out still preserves full context.
            HashSet<string> resolvedEntityIds = null;
            string rootSqlOverride = null;

            if (!string.IsNullOrWhiteSpace(query))
            {
                try
                {
                    var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
                    var resolved = await _conceptResolutionTool.ResolveAsync(query, concepts);
                    if (resolved.Any())
                    {
                        var names = resolved.Select(c => c.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        resolvedEntityIds = allEntities
                            .Where(e => names.Contains(e.Name))
                            .Select(e => e.Id)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);
                        resolvedEntityIds.Add(entity.Id);
                    }

                    rootSqlOverride = await TryGenerateRootSqlAsync(
                        query, connection, dialect, entity, allEntities, allRelationships, concepts);
                }
                catch { resolvedEntityIds = null; }
            }

            var graph = await BuildInstanceGraphAsync(
                connection, dialect, entity, allEntities, allRelationships,
                scopedEntityIds: null, limitRoot, limitBranch, rootSqlOverride);

            graph.ResolvedConcepts = resolvedEntityIds?.ToList() ?? new List<string>();
            // Full-answer counting only matters when a summary will be written from it.
            if (includeScope)
                graph.Scope = await ComputeScopeAsync(connection, dialect, entity, rootSqlOverride,
                    graph.Nodes.Count(n => n.Entity == entity.Id));
            return graph;
        }

        private const int MaxBreakdownValues = 12;
        private const int MaxBreakdownAttributes = 4;

        /// <summary>
        /// Counts the FULL answer behind the drawn examples: total rows matching the question
        /// (the generated root SQL without its LIMIT / trailing ORDER BY, or the whole root
        /// table) and, for each low-cardinality text attribute of the root (Status, Severity...),
        /// how those rows split. Never throws; returns what it could compute.
        /// </summary>
        private async Task<OntologyGraphScope> ComputeScopeAsync(ConnectionDB connection, string dialect,
            BusinessEntity rootEntity, string rootSqlOverride, int shown)
        {
            var scope = new OntologyGraphScope { Shown = shown };
            try
            {
                var rootTableId = rootEntity.MappedTableIds?.FirstOrDefault();
                if (rootTableId == null) return scope;
                var view = await _semanticViewRepo.GetLatestViewForTableAsync(rootTableId);
                var tableName = await ResolveTableNameAsync(rootTableId, view);
                var columns = await SafeGetColumnsForTableAsync(rootTableId);
                var pk = ResolvePkColumnName(columns, view, tableName);

                var baseSql = string.IsNullOrWhiteSpace(rootSqlOverride)
                    ? $"SELECT * FROM {QuoteIdentifier(tableName, dialect)}"
                    : StripLimitAndTrailingOrder(rootSqlOverride);
                var sub = $"({baseSql}) {QuoteSingleIdentifier("_vp", dialect)}";

                var totalTask = ExecuteCountAsync(connection, dialect, $"SELECT COUNT(*) AS cnt FROM {sub}", -1);

                // Candidate breakdown columns: grounded text attributes that aren't identifiers.
                var candidates = (rootEntity.KeyAttributes ?? new())
                    .Select(a => (Attr: a, Col: OntologyGrounding.Resolve(a.Name, a.Column, columns)))
                    .Where(x => x.Col != null
                        && !string.Equals(x.Col, pk, StringComparison.OrdinalIgnoreCase)
                        && !x.Col.EndsWith("_id", StringComparison.OrdinalIgnoreCase)
                        && IsTextColumn(columns.FirstOrDefault(c => string.Equals(c.Name, x.Col, StringComparison.OrdinalIgnoreCase))?.DataType))
                    .Take(MaxBreakdownAttributes)
                    .ToList();

                var breakdownTasks = candidates.Select(async x =>
                {
                    try
                    {
                        var col = QuoteIdentifier(x.Col, dialect);
                        var sql = $"SELECT {col} AS v, COUNT(*) AS n FROM {sub} GROUP BY {col} ORDER BY n DESC";
                        var res = await ExecuteRawSqlAsync(connection, sql, dialect, MaxBreakdownValues + 1, 0);
                        var rows = res?.Output?.Rows?.Data;
                        // More distinct values than we can list -> it's an identifier-like column
                        // (flight number, route code), not a useful breakdown.
                        if (rows == null || rows.Count == 0 || rows.Count > MaxBreakdownValues) return null;
                        return new OntologyScopeBreakdown
                        {
                            Attribute = x.Attr.Name,
                            Values = rows.Select(r => new OntologyScopeBucket
                            {
                                Value = r.Count > 0 && r[0] != null ? r[0].ToString() : "(blank)",
                                Count = r.Count > 1 && long.TryParse(r[1]?.ToString(), out var n) ? n : 0,
                            }).ToList(),
                        };
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Scope breakdown failed for {Column}", x.Col);
                        return null;
                    }
                }).ToList();

                var total = await totalTask;
                scope.Total = total >= 0 ? total : null;
                scope.Breakdowns = (await Task.WhenAll(breakdownTasks)).Where(b => b != null).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not compute answer scope for {Entity}.", rootEntity?.Name);
            }
            return scope;
        }

        private static bool IsTextColumn(string dataType)
        {
            var t = (dataType ?? "").ToLowerInvariant();
            return t.Contains("char") || t.Contains("text") || t.Contains("string");
        }

        /// <summary>Removes a trailing LIMIT/OFFSET (and TOP n) plus a trailing top-level ORDER BY so the query can be counted.</summary>
        public static string StripLimitAndTrailingOrder(string sql)
        {
            var s = (sql ?? "").Trim().TrimEnd(';').Trim();
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+LIMIT\s+\d+(\s*(,|OFFSET)\s*\d+)?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+OFFSET\s+\d+\s+ROWS(\s+FETCH\s+(NEXT|FIRST)\s+\d+\s+ROWS\s+ONLY)?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+FETCH\s+(NEXT|FIRST)\s+\d+\s+ROWS\s+ONLY\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"^(\s*SELECT\s+)TOP\s+\d+\s+", "$1", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // A trailing ORDER BY is only "top level" if no ')' follows it.
            var order = s.LastIndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase);
            if (order > 0 && s.IndexOf(')', order) < 0) s = s.Substring(0, order).TrimEnd();
            return s;
        }

        /// <summary>
        /// Translates a natural-language query into SQL scoped to the root concept and its
        /// direct neighbors via OntologyInstanceSqlTool. Unlike the BI SqlGenerationTool,
        /// this returns RAW root rows (PK/FK columns preserved) so the instance graph can
        /// still key nodes and link edges; ranking by a related measure (e.g. "top 10
        /// routes by bookings") is expressed as a related-table subquery joined back to the
        /// root. Returns null on any failure so the caller falls back to the default root
        /// select.
        /// </summary>
        private async Task<string> TryGenerateRootSqlAsync(
            string query, ConnectionDB connection, string dialect,
            BusinessEntity rootEntity, List<BusinessEntity> allEntities,
            List<SemanticEdge> allRelationships, List<OntologyConceptVertex> concepts)
        {
            try
            {
                // Scope the schema to the root concept and its direct neighbors so the
                // SQL generator can express joins (e.g. route -> bookings).
                var scopeEntityIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootEntity.Id };
                scopeEntityIds.UnionWith(allRelationships
                    .Where(r => r.SourceEntityId == rootEntity.Id || r.TargetEntityId == rootEntity.Id)
                    .SelectMany(r => new[] { r.SourceEntityId, r.TargetEntityId }));

                var tableIds = allEntities
                    .Where(e => scopeEntityIds.Contains(e.Id))
                    .SelectMany(e => e.MappedTableIds ?? new List<string>())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var scopedViews = new List<SemanticViewVertex>();
                foreach (var tableId in tableIds)
                {
                    var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
                    if (view != null) scopedViews.Add(view);
                }
                if (!scopedViews.Any()) return null;

                var yaml = SemanticModelMapper.ToSemanticModelYaml(
                    scopedViews.Select(v => new SemanticViewWithProfilesDto { View = v }).ToList(),
                    dialect: dialect);

                // Tell the generator which scoped table is the ROOT so it anchors
                // `SELECT root.*` correctly and ranks via the related-table subquery.
                var rootTableId = rootEntity.MappedTableIds?.FirstOrDefault();
                var rootView = scopedViews.FirstOrDefault(v => v.TableId == rootTableId);
                var rootTableName = await ResolveTableNameAsync(rootTableId, rootView);
                var quotedRootTable = QuoteIdentifier(rootTableName, dialect);

                var context = new OrchestrationContext
                {
                    Message = query,
                    OntologyConcepts = concepts ?? new List<OntologyConceptVertex>(),
                    SemanticViews = scopedViews,
                    ScopedYaml = yaml,
                    Connection = connection
                };

                var sqlResult = await _ontologyInstanceSqlTool.ExecuteAsync(
                    new Dictionary<string, object>
                    {
                        { "user_request", query },
                        { "root_table", quotedRootTable }
                    }, context);
                var sql = sqlResult?.ToString()?.Trim();
                return string.IsNullOrWhiteSpace(sql) ? null : sql;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Text-to-SQL generation failed for graph query on entity {EntityId}; using default root select.", rootEntity.Id);
                return null;
            }
        }

        // Builds an instance-level items graph for a root concept: fetches the root
        // concept's rows, then for each directly-related (and optionally scoped)
        // concept fetches its rows and links them to the root via declared FKs
        // (falling back to inferred JoinExpressions). Shared by GetConceptGraphAsync
        // and the NL QueryAsync so both routes return identical node/edge shapes.
        private async Task<OntologyItemsGraph> BuildInstanceGraphAsync(
            ConnectionDB connection, string dialect,
            BusinessEntity rootEntity,
            List<BusinessEntity> allEntities, List<SemanticEdge> allRelationships,
            HashSet<string> scopedEntityIds, int limitRoot, int limitBranch, string rootSqlOverride = null)
        {
            var entityById = allEntities.ToDictionary(e => e.Id, e => e);
            var nodes = new List<OntologyItemNode>();
            var edges = new List<OntologyEdge>();

            var rootTableId = rootEntity.MappedTableIds.First();
            var rootView = await _semanticViewRepo.GetLatestViewForTableAsync(rootTableId);
            var rootTableName = await ResolveTableNameAsync(rootTableId, rootView);
            var rootColumnVertices = await SafeGetColumnsForTableAsync(rootTableId);
            var rootPkColName = ResolvePkColumnName(rootColumnVertices, rootView, rootTableName);

            var rootItems = new List<ConceptItem>();
            try
            {
                QueryModel rootResult = null;

                if (!string.IsNullOrWhiteSpace(rootSqlOverride))
                {
                    try
                    {
                        rootResult = await ExecuteRawSqlAsync(connection, rootSqlOverride, dialect, limitRoot);
                    }
                    catch (Exception exSql)
                    {
                        _logger.LogWarning(exSql, "Query-generated root SQL failed for entity {EntityId}; falling back to default select. SQL: {Sql}", rootEntity.Id, rootSqlOverride);
                        rootResult = null;
                    }
                }

                if (rootResult?.Output?.Rows?.Data == null || !rootResult.Output.Rows.Data.Any())
                    rootResult = await ExecuteRawSqlAsync(connection, BuildSelect(dialect, rootTableName, null, limitRoot, 0, null, rootPkColName), dialect, limitRoot);

                rootItems = BuildItemRows(rootResult, rootEntity, rootTableName, rootPkColName, 0, rootColumnVertices);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Root instance fetch failed for entity {EntityId} on table {Table}", rootEntity.Id, rootTableName);
            }

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in rootItems)
            {
                if (!seenKeys.Add(item.Key)) continue;
                nodes.Add(new OntologyItemNode { Key = item.Key, Name = item.Name, Values = item.Values, Entity = rootEntity.Id, Fields = SourceFields(item) });
            }

            var directRels = allRelationships.Where(r => r.SourceEntityId == rootEntity.Id || r.TargetEntityId == rootEntity.Id).ToList();
            var seenEdges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loadedBranches = new Dictionary<string, LoadedBranch>(StringComparer.OrdinalIgnoreCase);

            // Every related entity loads at once (metadata + its branch rows); the results are then
            // merged in the ontology's order, so the graph is the same as loading them one by one.
            var relLoads = await Task.WhenAll(directRels.Select(async rel =>
            {
                var otherId = rel.SourceEntityId == rootEntity.Id ? rel.TargetEntityId : rel.SourceEntityId;
                if (!entityById.TryGetValue(otherId, out var otherEntity)) return null;
                if (otherEntity.MappedTableIds?.Any() != true || EntityHidden(otherEntity)) return null;
                if (scopedEntityIds != null && !scopedEntityIds.Contains(otherId)) return null;

                var otherTableId = otherEntity.MappedTableIds.First();
                var otherView = await _semanticViewRepo.GetLatestViewForTableAsync(otherTableId);
                if (otherView == null) return null;
                var otherTableName = await ResolveTableNameAsync(otherTableId, otherView);
                var otherColumnVertices = await SafeGetColumnsForTableAsync(otherTableId);
                var otherPkColName = ResolvePkColumnName(otherColumnVertices, otherView, otherTableName);

                // Resolve every join path BEFORE fetching branch rows so each branch
                // query is scoped to rows that reference a loaded root row.
                var linkPairs = DeclaredJoin(rel, rootEntity.Id, rootColumnVertices, otherColumnVertices) ?? ResolveAllLinkColumns(
                    rootColumnVertices, rootTableName, rootTableId, rootView,
                    otherColumnVertices, otherTableName, otherTableId, otherView);

                _logger.LogInformation("Branch link resolution: root='{Root}' other='{Other}' pairs={Pairs} rootRows={RootRows} otherPk='{OtherPk}' dialect={Dialect}",
                    rootEntity.Name, otherEntity.Name, string.Join(", ", linkPairs.Select(p => $"{p.LeftCol}={p.RightCol}")),
                    rootItems.Count, otherPkColName ?? "(null)", dialect);

                // Unscoped fallback stays disabled: without a resolvable join, no branch nodes.
                var paths = rootItems.Any()
                    ? await Task.WhenAll(linkPairs.Select(async pair => (pair.LeftCol, pair.RightCol,
                        Items: await FetchBranchesPerRootParallelAsync(connection, dialect, otherTableName, pair.RightCol, pair.LeftCol, rootItems, limitBranch, otherEntity, otherPkColName, otherColumnVertices))))
                    : Array.Empty<(string, string, List<ConceptItem>)>();
                return new RelLoad
                {
                    Rel = rel, OtherId = otherId, OtherEntity = otherEntity, TableId = otherTableId, TableName = otherTableName,
                    View = otherView, Columns = otherColumnVertices, Paths = paths.ToList(),
                };
            }));

            foreach (var load in relLoads)
            {
                if (load == null) continue;
                var rel = load.Rel;
                var otherId = load.OtherId;
                var otherEntity = load.OtherEntity;
                var otherTableId = load.TableId;
                var otherView = load.View;
                var otherTableName = load.TableName;
                var otherColumnVertices = load.Columns;

                var otherItems = new List<ConceptItem>();
                var otherSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var candidates = new List<(string Source, string Target)>();

                foreach (var (rootCol, otherCol, pathItems) in load.Paths)
                {
                    foreach (var it in pathItems)
                        if (otherSeen.Add(it.Key)) otherItems.Add(it);

                    var pathCandidates = new List<(string Source, string Target)>();
                    foreach (var rn in rootItems)
                    {
                        var rv = GetValueByColumn(rn, rootCol);
                        if (rv == null) continue;
                        foreach (var on in pathItems)
                        {
                            var ov = GetValueByColumn(on, otherCol);
                            if (ov == null) continue;
                            if (!string.Equals(rv.ToString(), ov.ToString(), StringComparison.OrdinalIgnoreCase))
                                continue;

                            var source = rel.SourceEntityId == rootEntity.Id ? rn.Key : on.Key;
                            var target = rel.TargetEntityId == rootEntity.Id ? rn.Key : on.Key;
                            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                                continue;
                            pathCandidates.Add((source, target));
                        }
                    }

                    // Cartesian-product guard, per join path: a near-full cross product means the
                    // column is a shared dimension, not a real link, so drop that path's edges.
                    if (!IsCartesianJoin(rootItems.Count, pathItems.Count, pathCandidates.Count))
                        candidates.AddRange(pathCandidates);
                }

                foreach (var item in otherItems)
                {
                    if (seenKeys.Add(item.Key))
                        nodes.Add(new OntologyItemNode { Key = item.Key, Name = item.Name, Values = item.Values, Entity = otherEntity.Id, Fields = SourceFields(item) });
                }

                foreach (var c in candidates)
                {
                    var edgeKey = c.Source + "\x1F" + c.Target + "\x1F" + rel.RelationshipVerb;
                    if (!seenEdges.Add(edgeKey)) continue;
                    edges.Add(new OntologyEdge
                    {
                        Source = c.Source,
                        Target = c.Target,
                        Label = rel.RelationshipVerb,
                        Description = rel.Description
                    });
                }

                loadedBranches[otherId] = new LoadedBranch
                {
                    TableId = otherTableId,
                    TableName = otherTableName,
                    View = otherView,
                    Columns = otherColumnVertices,
                    Items = otherItems
                };
            }

            // Mesh pass: link already-loaded branches to each other for declared
            // ontology relationships only (never fabricated). Uses rows already in
            // memory, so edges are real but bounded by root scoping -- may be sparse.
            foreach (var rel in allRelationships)
            {
                if (rel.SourceEntityId == rootEntity.Id || rel.TargetEntityId == rootEntity.Id) continue;
                if (!loadedBranches.TryGetValue(rel.SourceEntityId, out var leftBranch)) continue;
                if (!loadedBranches.TryGetValue(rel.TargetEntityId, out var rightBranch)) continue;
                if (leftBranch.Items == null || rightBranch.Items == null) continue;
                if (leftBranch.Items.Count == 0 || rightBranch.Items.Count == 0) continue;

                var meshPairs = DeclaredJoin(rel, rel.SourceEntityId, leftBranch.Columns, rightBranch.Columns) ?? ResolveAllLinkColumns(
                    leftBranch.Columns, leftBranch.TableName, leftBranch.TableId, leftBranch.View,
                    rightBranch.Columns, rightBranch.TableName, rightBranch.TableId, rightBranch.View);

                foreach (var (leftCol, rightCol) in meshPairs)
                {
                var meshCandidates = new List<(string Source, string Target)>();
                foreach (var ln in leftBranch.Items)
                {
                    var lv = GetValueByColumn(ln, leftCol);
                    if (lv == null) continue;
                    foreach (var rn in rightBranch.Items)
                    {
                        var rv = GetValueByColumn(rn, rightCol);
                        if (rv == null) continue;
                        if (!string.Equals(lv.ToString(), rv.ToString(), StringComparison.OrdinalIgnoreCase))
                            continue;

                        var source = ln.Key;
                        var target = rn.Key;
                        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase)) continue;
                        meshCandidates.Add((source, target));
                    }
                }

                // Same cartesian guard as the root->branch pass: a near-full cross
                // product between two multi-row branches means the resolved link is a
                // shared dimension column, not a real FK.
                if (!IsCartesianJoin(leftBranch.Items.Count, rightBranch.Items.Count, meshCandidates.Count))
                {
                    foreach (var c in meshCandidates)
                    {
                        var edgeKey = c.Source + "\x1F" + c.Target + "\x1F" + rel.RelationshipVerb;
                        if (!seenEdges.Add(edgeKey)) continue;

                        edges.Add(new OntologyEdge
                        {
                            Source = c.Source,
                            Target = c.Target,
                            Label = rel.RelationshipVerb,
                            Description = rel.Description
                        });
                    }
                }
                }
            }

            return new OntologyItemsGraph { Nodes = nodes, Edges = edges };
        }

        // Single-query window-function fan-out: one SELECT yields up to `limitBranch`
        // rows per distinct root key via ROW_NUMBER() OVER (PARTITION BY <otherCol>),
        // so limitRoot x limitBranch rows come back in one round-trip (one sqlglot
        // pass, no per-root connection churn). All 7 dialects support ROW_NUMBER
        // (MySQL needs 8.0+). Active strategy; toggle the call site to switch back.
        private async Task<List<ConceptItem>> FetchBranchesWindowedAsync(
            ConnectionDB connection, string dialect, string otherTableName,
            string otherCol, string rootCol, List<ConceptItem> rootItems, int limitBranch,
            BusinessEntity otherEntity, string otherPkColName, IReadOnlyList<ColumnVertex> otherColumnVertices)
        {
            var otherItems = new List<ConceptItem>();

            var rootKeyValues = rootItems
                .Select(r => GetValueByColumn(r, rootCol))
                .Where(v => v != null && !(v is DBNull) && !string.IsNullOrEmpty(v.ToString()))
                .DistinctBy(v => v.ToString(), StringComparer.OrdinalIgnoreCase)
                .Take(MaxRootFanOutKeys)
                .ToList();

            if (rootKeyValues.Count == 0) return otherItems;

            var inClause = BuildInClause(otherCol, rootKeyValues, dialect);
            if (inClause == null) return otherItems;

            // Window specs require ORDER BY: PK is the natural choice; fall back to the
            // first known column, then to the partition key itself (always present).
            var orderCol = !string.IsNullOrEmpty(otherPkColName)
                ? otherPkColName
                : ((otherColumnVertices != null && otherColumnVertices.Count > 0 ? otherColumnVertices[0].Name : null) ?? otherCol);

            var quotedTable = QuoteIdentifier(otherTableName, dialect);
            var quotedOtherCol = QuoteIdentifier(otherCol, dialect);
            var quotedOrderCol = QuoteIdentifier(orderCol, dialect);
            var rnAlias = QuoteSingleIdentifier("_vp_rn", dialect);
            var wrapAlias = QuoteSingleIdentifier("_vp", dialect);

            var sql = "SELECT * FROM ("
                + $"SELECT t.*, ROW_NUMBER() OVER (PARTITION BY {quotedOtherCol} ORDER BY {quotedOrderCol}) AS {rnAlias} "
                + $"FROM {quotedTable} t WHERE {inClause}"
                + $") {wrapAlias} WHERE {rnAlias} <= {limitBranch}";

            // The windowed result can be up to rootKeyValues.Count * limitBranch rows;
            // pass that as the request limit so the repo pagination layer doesn't
            // truncate below the per-root window (capped to the repo's 1000 ceiling).
            var execLimit = Math.Min(rootKeyValues.Count * limitBranch, 1000);

            try
            {
                var result = await ExecuteRawSqlAsync(connection, sql, dialect, execLimit, 0);
                otherItems = BuildItemRows(result, otherEntity, otherTableName, otherPkColName, 0, otherColumnVertices);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Windowed branch fetch failed for entity {EntityId} on table {Table} (root col {RootCol}, branch col {OtherCol})",
                    otherEntity.Id, otherTableName, rootCol, otherCol);
            }

            return otherItems;
        }

        // Per-root parallel fan-out (alternative to the windowed query): each loaded
        // root key gets its own `WHERE <otherCol> = <rootVal> LIMIT limitBranch`
        // query. Bounded concurrency is pool-safe (repos open their own connections).
        // Currently dormant; enable by swapping the call site.
        private async Task<List<ConceptItem>> FetchBranchesPerRootParallelAsync(
            ConnectionDB connection, string dialect, string otherTableName,
            string otherCol, string rootCol, List<ConceptItem> rootItems, int limitBranch,
            BusinessEntity otherEntity, string otherPkColName, IReadOnlyList<ColumnVertex> otherColumnVertices)
        {
            var otherItems = new List<ConceptItem>();

            var rootKeyValues = rootItems
                .Select(r => GetValueByColumn(r, rootCol))
                .Where(v => v != null && !(v is DBNull) && !string.IsNullOrEmpty(v.ToString()))
                .DistinctBy(v => v.ToString(), StringComparer.OrdinalIgnoreCase)
                .Take(MaxRootFanOutKeys)
                .ToList();

            if (rootKeyValues.Count == 0) return otherItems;

            // One query for every root: up to limitBranch rows per root value (window function), instead of
            // one query per root. On BigQuery/Snowflake/Databricks each round trip costs ~1-3 s.
            var inClause = BuildInClause(otherCol, rootKeyValues, dialect);
            if (inClause != null && dialect is not "oracle")
            {
                var col = QuoteIdentifier(otherCol, dialect);
                var order = !string.IsNullOrEmpty(otherPkColName) ? QuoteIdentifier(otherPkColName, dialect) : col;
                var windowed = $"SELECT * FROM (SELECT t.*, ROW_NUMBER() OVER (PARTITION BY {col} ORDER BY {order}) AS vp_rn " +
                               $"FROM {QuoteIdentifier(otherTableName, dialect)} t WHERE {inClause.Replace(col, "t." + col)}) w WHERE vp_rn <= {limitBranch}";
                try
                {
                    var res = await ExecuteRawSqlAsync(connection, windowed, dialect, limitBranch * rootKeyValues.Count, 0);
                    if (res?.Output?.Rows?.Data != null)
                        return BuildItemRows(res, otherEntity, otherTableName, otherPkColName, 0, otherColumnVertices);
                }
                catch (Exception ex)
                {
                    _logger.LogInformation(ex, "Windowed branch fetch failed on {Table}; falling back to per-root queries", otherTableName);
                }
            }

            var parallelOpts = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, rootKeyValues.Count) };
            var batchLock = new object();

            await Parallel.ForEachAsync(rootKeyValues, parallelOpts, async (rootVal, _) =>
            {
                var eq = BuildEqualityPredicate(otherCol, rootVal, dialect);
                if (eq == null) return;

                var sql = BuildSelect(dialect, otherTableName, null, limitBranch, 0, eq);
                _logger.LogInformation("Per-root branch SQL for {Table} (rootVal={RootVal}): {Sql}", otherTableName, rootVal, sql);

                QueryModel branchResult;
                try
                {
                    branchResult = await ExecuteRawSqlAsync(connection, sql, dialect, limitBranch, 0);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Per-root branch fetch failed for entity {EntityId} on table {Table} (root col {RootCol}, branch col {OtherCol}, root value {RootVal})",
                        otherEntity.Id, otherTableName, rootCol, otherCol, rootVal);
                    return;
                }

                var rows = BuildItemRows(branchResult, otherEntity, otherTableName, otherPkColName, 0, otherColumnVertices);
                if (rows.Count == 0) return;

                lock (batchLock) otherItems.AddRange(rows);
            });

            _logger.LogInformation("Per-root fan-out summary: other='{Other}' rootKeys={RootKeys} branchRows={BranchRows} limitBranch={LimitBranch}",
                otherTableName, rootKeyValues.Count, otherItems.Count, limitBranch);

            return otherItems;
        }

        // Resolves a raw column value out of a materialized concept item (used for
        // FK-based edge linking). Reads from the non-serialized Raw side-channel so
        // linking works even when the FK column isn't part of the curated attributes.
        private static object GetValueByColumn(ConceptItem item, string column)
        {
            if (item?.Raw == null || string.IsNullOrEmpty(column)) return null;
            return item.Raw.TryGetValue(column, out var v) ? v : null;
        }

        // Normalizes a table id to the full "Table/<key>" form expected by Arango
        // graph traversals (HasColumn). MappedTableIds may be stored as either
        // "Table/<key>" or just "<key>".
        private static string NormalizeTableVertexId(string tableId)
        {
            if (string.IsNullOrEmpty(tableId)) return tableId;
            return tableId.Contains('/') ? tableId : $"Table/{tableId}";
        }

        private async Task<List<ColumnVertex>> SafeGetColumnsForTableAsync(string tableId)
        {
            try { return await _arango.GetColumnsForTable(NormalizeTableVertexId(tableId)); }
            catch { return new List<ColumnVertex>(); }
        }

        // Row identity: the flagged primary key, else the conventional "<table>_id" / "id"
        // column (exact names only, so another table's FK like flight.aircraft_id is never
        // picked). Without this, tables with no flagged PK fell back to the first business
        // attribute (e.g. a flight number that repeats daily), whose uniqueness depends on
        // which rows were sampled -- so a key from a 96-row page stopped matching the same
        // row in the 1000-row linked-data scan. BuildItemRows still verifies uniqueness over
        // the rows read and demotes the column if it repeats.
        private static string ResolvePkColumnName(IReadOnlyList<ColumnVertex> columns, SemanticViewVertex view, string tableName = null)
        {
            _ = view; // retained for signature compatibility
            return OntologyGrounding.ResolvePrimaryKey(columns, tableName);
        }

        // Resolves the (rootColumn, otherColumn) join pair from declared FK metadata.
        // Checks both directions: the FK may live on the root side (referencing other)
        // or on the other side (referencing root). Returns (null, null) when the graph
        // has no declared FK linking the two tables.
        private static (string RootCol, string OtherCol) ResolveJoinColumns(
            IReadOnlyList<ColumnVertex> rootColumns, string rootTableName,
            IReadOnlyList<ColumnVertex> otherColumns, string otherTableName)
        {
            if (rootColumns != null)
            {
                foreach (var c in rootColumns)
                {
                    if (c.IsForeignKey && TableNamesMatch(c.ReferencedTable, otherTableName))
                        return (c.Name, c.ReferencedColumn);
                }
            }
            if (otherColumns != null)
            {
                foreach (var c in otherColumns)
                {
                    if (c.IsForeignKey && TableNamesMatch(c.ReferencedTable, rootTableName))
                        return (c.ReferencedColumn, c.Name);
                }
            }
            return (null, null);
        }

        // Full link resolution between two tables: declared FK metadata first
        // (ResolveJoinColumns), then the inferred JoinExpression fallback. Shared by
        // the root->branch loop and the branch->branch mesh loop. `left`/`right` are
        // positional; callers orient them to relationship direction as needed.
        private static (string LeftCol, string RightCol) ResolveLinkColumns(
            IReadOnlyList<ColumnVertex> leftColumns, string leftTableName, string leftTableId, SemanticViewVertex leftView,
            IReadOnlyList<ColumnVertex> rightColumns, string rightTableName, string rightTableId, SemanticViewVertex rightView)
        {
            var resolved = ResolveJoinColumns(leftColumns, leftTableName, rightColumns, rightTableName);
            if (!string.IsNullOrEmpty(resolved.RootCol) && !string.IsNullOrEmpty(resolved.OtherCol))
                return (resolved.RootCol, resolved.OtherCol);

            var rightTail = rightTableId != null && rightTableId.Contains('/') ? rightTableId.Split('/').Last() : rightTableId;
            var leftTail = leftTableId != null && leftTableId.Contains('/') ? leftTableId.Split('/').Last() : leftTableId;

            var fkRel = leftView?.Relationships?.FirstOrDefault(rv =>
                MatchesConceptTable(rv.TargetTableId, rv.JoinExpression, rightTableId, rightTail, rightTableName));
            if (fkRel == null && rightView != null)
                fkRel = rightView.Relationships?.FirstOrDefault(rv =>
                    MatchesConceptTable(rv.TargetTableId, rv.JoinExpression, leftTableId, leftTail, leftTableName));

            if (fkRel != null)
            {
                var guessed = ExtractLinkColumns(fkRel.JoinExpression, leftTableName, rightTableName);
                return (guessed.RootCol, guessed.OtherCol);
            }
            return (null, null);
        }
        // Every distinct join path between two tables, not just the first. Tables are often
        // linked more than once (route.origin_airport AND route.destination_airport ->
        // airport.airport_code; flight.departure_airport AND flight.arrival_airport); taking
        // only the first silently dropped half the links, e.g. every route showed only its
        // origin airport. Declared FKs first, then semantic-view join expressions. View joins
        // are matched strictly (target table id, or "JOIN <exact table> ON") so a join to
        // route_airport is never taken for a join to route.
        public static List<(string LeftCol, string RightCol)> ResolveAllLinkColumns(
            IReadOnlyList<ColumnVertex> leftColumns, string leftTableName, string leftTableId, SemanticViewVertex leftView,
            IReadOnlyList<ColumnVertex> rightColumns, string rightTableName, string rightTableId, SemanticViewVertex rightView)
        {
            var pairs = new List<(string LeftCol, string RightCol)>();
            void Add(string l, string r)
            {
                if (string.IsNullOrEmpty(l) || string.IsNullOrEmpty(r)) return;
                if (pairs.Any(p => string.Equals(p.LeftCol, l, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(p.RightCol, r, StringComparison.OrdinalIgnoreCase))) return;
                pairs.Add((l, r));
            }

            foreach (var c in leftColumns ?? Array.Empty<ColumnVertex>())
                if (c.IsForeignKey && TableNamesMatch(c.ReferencedTable, rightTableName)) Add(c.Name, c.ReferencedColumn);
            foreach (var c in rightColumns ?? Array.Empty<ColumnVertex>())
                if (c.IsForeignKey && TableNamesMatch(c.ReferencedTable, leftTableName)) Add(c.ReferencedColumn, c.Name);

            var rightTail = rightTableId != null && rightTableId.Contains('/') ? rightTableId.Split('/').Last() : rightTableId;
            var leftTail = leftTableId != null && leftTableId.Contains('/') ? leftTableId.Split('/').Last() : leftTableId;
            foreach (var rv in leftView?.Relationships ?? Enumerable.Empty<Relationship>())
                if (JoinTargets(rv.TargetTableId, rv.JoinExpression, rightTableId, rightTail, rightTableName))
                {
                    var g = ExtractLinkColumns(rv.JoinExpression, leftTableName, rightTableName);
                    Add(g.RootCol, g.OtherCol);
                }
            foreach (var rv in rightView?.Relationships ?? Enumerable.Empty<Relationship>())
                if (JoinTargets(rv.TargetTableId, rv.JoinExpression, leftTableId, leftTail, leftTableName))
                {
                    var g = ExtractLinkColumns(rv.JoinExpression, leftTableName, rightTableName);
                    Add(g.RootCol, g.OtherCol);
                }

            // Self-relationships aside, fall back to the legacy single resolution if nothing strict matched.
            if (pairs.Count == 0)
            {
                var legacy = ResolveLinkColumns(leftColumns, leftTableName, leftTableId, leftView, rightColumns, rightTableName, rightTableId, rightView);
                Add(legacy.LeftCol, legacy.RightCol);
            }
            // Tables that can't declare keys (Databricks managed Iceberg, many lakehouse tables) and have no saved view
            // join: an identifier column with the same name on both sides (tail_number = tail_number,
            // airport_code = airport_code). Only ever asked for relationships the ontology declares.
            if (pairs.Count == 0)
                foreach (var l in leftColumns ?? Array.Empty<ColumnVertex>())
                {
                    if (!IdentifierLike(l.Name)) continue;
                    var r = (rightColumns ?? Array.Empty<ColumnVertex>()).FirstOrDefault(c => string.Equals(c.Name, l.Name, StringComparison.OrdinalIgnoreCase));
                    if (r != null) Add(l.Name, r.Name);
                }
            return pairs;
        }

        /// <summary>
        /// The join columns set on the relationship itself, oriented as (column of <paramref name="leftEntityId"/>'s table,
        /// column of the other table), keeping only columns both tables really have. Null when none are set, so the
        /// caller resolves from declared keys and saved joins.
        /// </summary>
        public static List<(string LeftCol, string RightCol)> DeclaredJoin(SemanticEdge rel, string leftEntityId,
            IReadOnlyList<ColumnVertex> leftColumns, IReadOnlyList<ColumnVertex> rightColumns)
        {
            if (rel?.JoinColumns == null || rel.JoinColumns.Count == 0) return null;
            var leftIsSource = rel.SourceEntityId == leftEntityId;
            string Real(IReadOnlyList<ColumnVertex> cols, string name) =>
                cols?.FirstOrDefault(c => string.Equals(c.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))?.Name;
            var pairs = rel.JoinColumns
                .Select(j => leftIsSource ? (Real(leftColumns, j.SourceColumn), Real(rightColumns, j.TargetColumn))
                                          : (Real(leftColumns, j.TargetColumn), Real(rightColumns, j.SourceColumn)))
                .Where(p => p.Item1 != null && p.Item2 != null).Distinct().ToList();
            return pairs.Count > 0 ? pairs : null;
        }

        private static bool IdentifierLike(string name)
        {
            var n = (name ?? "").ToLowerInvariant();
            return n == "id" || System.Text.RegularExpressions.Regex.IsMatch(n, @"(^|_)(id|code|number|no|num|key|tail)$");
        }

        private static bool JoinTargets(string relTargetTableId, string joinExpression, string tableId, string tableIdTail, string tableName)
        {
            if (!string.IsNullOrEmpty(relTargetTableId) &&
                (string.Equals(relTargetTableId, tableId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(relTargetTableId, tableIdTail, StringComparison.OrdinalIgnoreCase)))
                return true;
            if (string.IsNullOrEmpty(joinExpression) || string.IsNullOrEmpty(tableName)) return false;
            var pattern = @"\bJOIN\s+[`""\[]?" + System.Text.RegularExpressions.Regex.Escape(tableName) + @"[`""\]]?(\s|$)";
            return System.Text.RegularExpressions.Regex.IsMatch(joinExpression, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        // against a resolved table name on the bare table segment, so "public.aircraft"
        // still matches "aircraft".
        private static bool TableNamesMatch(string referencedTable, string tableName)
        {
            if (string.IsNullOrWhiteSpace(referencedTable) || string.IsNullOrWhiteSpace(tableName)) return false;
            if (string.Equals(referencedTable, tableName, StringComparison.OrdinalIgnoreCase)) return true;
            var refLast = referencedTable.Contains('.') ? referencedTable.Split('.').Last() : referencedTable;
            var tblLast = tableName.Contains('.') ? tableName.Split('.').Last() : tableName;
            return string.Equals(refLast, tblLast, StringComparison.OrdinalIgnoreCase);
        }

        // E1: a view Relationship is relevant to a concept when its TargetTableId or
        // JoinExpression mentions the concept's physical table. JoinExpression uses
        // table NAMES, so matching only on the repo id (the old behavior) missed most
        // relationships and produced graphs with no edges.
        private static bool MatchesConceptTable(string relTargetTableId, string joinExpression,
            string tableId, string tableIdTail, string tableName)
        {
            if (!string.IsNullOrEmpty(relTargetTableId))
            {
                if (string.Equals(relTargetTableId, tableId, StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(relTargetTableId, tableIdTail, StringComparison.OrdinalIgnoreCase)) return true;
            }
            if (!string.IsNullOrEmpty(joinExpression))
            {
                if (!string.IsNullOrEmpty(tableName)
                    && joinExpression.Contains(tableName, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrEmpty(tableIdTail)
                    && joinExpression.Contains(tableIdTail, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // E2: ExtractLinkColumns can only orient left/right when the join expression
        // mentions table names; for bare-column joins it guesses. Orientation is now
        // authoritative via ResolveJoinColumns (ColumnVertex FK); the JoinExpression
        // path is only a best-effort fallback, so we accept its guess directly.

        private async Task<ConnectionDB> GetProductConnectionAsync(string productId)
        {
            if (!long.TryParse(productId, out var id))
                return null;

            var product = await _dbContext.Products.FindAsync(id);
            if (product == null)
                return null;

            if (product.ConnectionId != null)
                return await _dbContext.Connections.FindAsync(product.ConnectionId.Value);

            if (product.Assets != null)
            {
                foreach (var assetId in product.Assets)
                {
                    var asset = await _dbContext.Products.FindAsync(assetId);
                    if (asset?.ConnectionId == null)
                        continue;

                    var connection = await _dbContext.Connections.FindAsync(asset.ConnectionId.Value);
                    if (connection != null)
                        return connection;
                }
            }

            return null;
        }

        private readonly IServiceProvider _services;
        public string EngineKey { get; set; }
        private ValuePulse.Backend.API.Services.Engines.ComposableEngineService.EnginePlan _enginePlan;
        private readonly SemaphoreSlim _engineGate = new(1, 1);

        /// <summary>The engine reading this request's data, prepared once (it touches the database; queries may run in parallel).</summary>
        private async Task<ValuePulse.Backend.API.Services.Engines.ComposableEngineService.EnginePlan> EnginePlanAsync(ConnectionDB connection)
        {
            if (_enginePlan != null) return _enginePlan;
            await _engineGate.WaitAsync();
            try
            {
                return _enginePlan ??= await _services.GetRequiredService<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>()
                    .PlanAsync(EngineKey, connection, default);
            }
            finally { _engineGate.Release(); }
        }

        /// <summary>"Local Trino (trino)" when an engine reads the data, else null (the source runs it).</summary>
        private string EngineLabel => string.IsNullOrEmpty(EngineKey) ? null : _enginePlan?.Label;

        /// <summary>The platform of the product's data connection (postgres, snowflake, ...), or null when it has none.</summary>
        public async Task<string> GetProductPlatformAsync(string productId) => (await GetProductConnectionAsync(productId))?.PlatformName;

        /// <summary>The request of a read-only run: the repository runs it in a read-only (or always rolled back) transaction,
        /// a dry run, or guard-only, per <see cref="ReadOnlyExecution"/>, after its own strict parse.</summary>
        public static QueryRequestModel ReadOnlyRequest(string sql, string dialect, int limit) =>
            new() { Input = sql, Dialect = dialect, Limit = limit, ReadOnlyTransaction = true };

        /// <summary>
        /// Runs one statement the caller has already checked as read-only (ReadOnlySqlCheck and McpWidgetSql) on the product's
        /// connection, as a read-only run (QueryRequestModel.ReadOnlyTransaction): a platform without one is refused, and the
        /// source always runs it (never a composable engine, which has no read-only run). Used by the agent tool run_query.
        /// Relational sources stream: rows are read one by one and offered to the budget, and fetching stops once it is
        /// spent (at most budget.MaxRows + 1 rows are asked for). Other sources return at most that many rows, which the
        /// budget then caps. <paramref name="ct"/> cancels the query at the source.
        /// </summary>
        public async Task RunReadOnlyAsync(string productId, string sql, ValuePulse.Backend.API.Services.Mcp.AgentQueryBudget budget, CancellationToken ct)
        {
            var connection = await GetProductConnectionAsync(productId) ?? throw new InvalidOperationException("The product has no data connection.");
            if (ReadOnlyExecution.RefusalFor(connection.PlatformName) != null)
                throw new InvalidOperationException("This source has no read-only run, so the query was not run.");
            var fetch = budget.MaxRows + 1;
            var platform = connection.PlatformName?.ToLowerInvariant();
            if (platform is "postgres" or "postgresql" or "mysql" or "mariadb" or "clickhouse" or "mssql" or "sqlserver" or "oracledb" or "snowflake")
            {
                var request = ReadOnlyRequest(sql, GetDialect(connection), fetch);
                var q = platform switch
                {
                    "postgres" or "postgresql" => await _postgresRepo.OpenStreamAsync(connection, request, fetch, ct),
                    "mysql" or "mariadb" or "clickhouse" => await _mysqlRepo.OpenStreamAsync(connection, request, fetch, ct),
                    "mssql" or "sqlserver" => await _sqlServerRepo.OpenStreamAsync(connection, request, fetch, ct),
                    "snowflake" => await _snowflakeRepo.OpenStreamAsync(connection, request, fetch, ct),
                    _ => await _oracleRepo.OpenStreamAsync(connection, request, fetch, ct),
                };
                var read = 0;
                try
                {
                    var reader = q.Reader;
                    budget.Start(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
                    while (!budget.Done && await reader.ReadAsync(ct))
                    {
                        var row = new List<object>(reader.FieldCount);
                        for (var i = 0; i < reader.FieldCount; i++)
                            row.Add(await reader.IsDBNullAsync(i, ct) ? null : reader.GetValue(i));
                        read++;
                        budget.Add(row);
                    }
                    await q.CompleteAsync(read, true);
                }
                catch (Exception ex)
                {
                    await q.CompleteAsync(read, false, ex.Message);
                    throw;
                }
                return;
            }
            var res = await ExecuteRawSqlAsync(connection, sql, GetDialect(connection), fetch, 0, ct, readOnly: true);
            ct.ThrowIfCancellationRequested(); // a source that reports errors in the result: its cancellation still counts
            if (!string.IsNullOrEmpty(res?.ErrorMessage)) throw new InvalidOperationException("The query failed at the source.");
            budget.Start(res?.Output?.Columns?.Data?.Select(c => c.Name) ?? Enumerable.Empty<string>());
            foreach (var r in res?.Output?.Rows?.Data?.Take(fetch) ?? Enumerable.Empty<List<object>>())
                if (!budget.Add(r) && budget.Done) break;
        }

        private async Task<QueryModel> ExecuteRawSqlAsync(ConnectionDB connection, string sql, string dialect, int? limit = null, int skip = 0, CancellationToken ct = default, bool readOnly = false)
        {
            if (!string.IsNullOrEmpty(EngineKey) && !readOnly)
            {
                // the same statement, read from the Iceberg tables by the chosen engine instead of the source
                var plan = await EnginePlanAsync(connection);
                var (cols, rows, ran) = await _services.GetRequiredService<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>()
                    .QueryAsync(plan, sql, limit is > 0 ? limit.Value : 10_000, _services.GetRequiredService<ValuePulse.Backend.Connectors.SqLGlot.SqlGlotClient>(), ct);
                return new QueryModel
                {
                    Input = sql, ExecutedSql = ran,
                    Output = new OutputModel
                    {
                        Columns = new ColumnDataModel { Total = cols.Count, Data = cols.Select(c => new ValuePulse.Backend.Models.API.Explorer.ColumnInfo { Name = c.Name, Type = c.Type }).ToList() },
                        Rows = new RowDataModel { Total = rows.Count.ToString(), Data = rows.Select(r => r.Cast<object>().ToList()).ToList() },
                    },
                };
            }

            var request = new QueryRequestModel { Input = sql, Dialect = dialect, Skip = skip, ReadOnlyTransaction = readOnly };
            if (limit.HasValue)
                request.Limit = limit.Value;

            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "databricks" => await _databricksRepo.ExecuteQuery(connection, request, ct),
                "postgres" or "postgresql" => await _postgresRepo.ExecutePostgresQueryAsync(connection, request, ct),
                "mysql" or "mariadb" or "clickhouse" => await _mysqlRepo.ExecuteMySqlQueryAsync(connection, request, ct),
                "oracledb" => await _oracleRepo.ExecuteOracleQueryAsync(connection, request, ct),
                "mssql" or "sqlserver" => await _sqlServerRepo.ExecuteSqlServerQueryAsync(connection, request, ct),
                "snowflake" => await _snowflakeRepo.ExecuteQuery(connection, request, ct),
                "bigquery" => await _bigQueryRepo.ExecuteQuery(connection, request, ct),
                _ => throw new NotSupportedException($"Unsupported platform for ontology data query: {connection.PlatformName}")
            };
        }

        private static string QuoteIdentifier(string name, string dialect)
        {
            if (string.IsNullOrEmpty(name) || name == "*") return name;
            var parts = name.Split('.');
            return string.Join(".", parts.Select(p => QuoteSingleIdentifier(p, dialect)));
        }

        private static string QuoteSingleIdentifier(string name, string dialect)
        {
            if (string.IsNullOrEmpty(name) || name == "*") return name;
            return dialect switch
            {
                "mysql" or "clickhouse" or "databricks" or "bigquery" => $"`{name}`",
                "sqlserver" => $"[{name}]",
                _ => $"\"{name}\"",
            };
        }

        // Renders a single scalar as a SQL literal. Numbers are emitted unquoted
        // (InvariantCulture so decimals never use a comma), dates as ISO-8601 strings,
        // everything else as a single-quoted string with `'` doubled. Nulls drop out
        // (returned as null) so callers can filter them before building an IN list.
        private static string ToSqlLiteral(object value)
        {
            if (value == null || value is DBNull) return null;
            switch (value)
            {
                case bool b: return b ? "TRUE" : "FALSE";
                case decimal d: return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case float f: return f.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case double dub: return dub.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case byte or sbyte or short or ushort or int or uint or long or ulong:
                    return value.ToString();
                case DateTime dt: return $"'{dt:yyyy-MM-dd HH:mm:ss}'";
                case DateTimeOffset dto: return $"'{dto.UtcDateTime:yyyy-MM-dd HH:mm:ss}'";
                case Guid g: return $"'{g}'";
                default:
                    var s = value.ToString();
                    return $"'{s.Replace("'", "''")}'";
            }
        }

        // Hard cap on how many per-root branch queries one relationship may fan out
        // into, so a misconfigured limitRoot can't open hundreds of connections.
        private const int MaxRootFanOutKeys = 100;

        // Hard cap on how many source rows the linked-data lookup scans to resolve a
        // node key back to its row. The clicked node came from a paged listing, so this
        // window covers normal browsing; capped to the repo's 1000-row ceiling.
        private const int MaxLinkedSourceScan = 1000;

        // Renders `<quotedCol> = <literal>` for a single root value, reusing
        // ToSqlLiteral so quoting/escaping is identical to the former IN path.
        // Returns null for unusable values (caller skips that root).
        private static string BuildEqualityPredicate(string column, object value, string dialect)
        {
            if (string.IsNullOrEmpty(column)) return null;
            var lit = ToSqlLiteral(value);
            if (lit == null) return null;
            return $"{QuoteIdentifier(column, dialect)} = {lit}";
        }

        // Builds a `<quotedCol> IN (v1, v2, ...)` predicate from the root key values
        // actually loaded, so the windowed branch fetch overlaps the root set.
        // Returns null when there are no usable values (caller should skip the fetch).
        private static string BuildInClause(string column, IEnumerable<object> values, string dialect)
        {
            if (string.IsNullOrEmpty(column) || values == null) return null;
            var literals = new List<string>();
            foreach (var v in values)
            {
                var lit = ToSqlLiteral(v);
                if (lit != null) literals.Add(lit);
            }
            if (literals.Count == 0) return null;
            return $"{QuoteIdentifier(column, dialect)} IN ({string.Join(", ", literals)})";
        }

        public static string BuildSelect(string dialect, string tableName, List<string> cols, int limit, int skip = 0, string whereClause = null, string orderByColumn = null)
        {
            var tbl = QuoteIdentifier(tableName, dialect);
            var colList = (cols == null || cols.Count == 0)
                ? "*"
                : string.Join(", ", cols.Select(c => QuoteIdentifier(c, dialect)));
            var where = string.IsNullOrWhiteSpace(whereClause) ? "" : $" WHERE {whereClause}";
            var order = string.IsNullOrWhiteSpace(orderByColumn) ? "" : $" ORDER BY {QuoteIdentifier(orderByColumn, dialect)}";

            switch (dialect)
            {
                case "sqlserver":
                    if (skip > 0)
                        return $"SELECT {colList} FROM {tbl}{where}{(order.Length > 0 ? order : " ORDER BY (SELECT NULL)")} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY";
                    return $"SELECT TOP {limit} {colList} FROM {tbl}{where}{order}";
                case "oracle":
                    if (skip > 0)
                        return $"SELECT {colList} FROM {tbl}{where}{order} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY";
                    return $"SELECT {colList} FROM {tbl}{where}{order} FETCH FIRST {limit} ROWS ONLY";
                default:
                    var off = skip > 0 ? $" OFFSET {skip}" : "";
                    return $"SELECT {colList} FROM {tbl}{where}{order} LIMIT {limit}{off}";
            }
        }

        private static string BuildCountSelect(string dialect, string tableName, string whereClause = null)
        {
            var tbl = QuoteIdentifier(tableName, dialect);
            var where = string.IsNullOrWhiteSpace(whereClause) ? "" : $" WHERE {whereClause}";
            return $"SELECT COUNT(*) AS cnt FROM {tbl}{where}";
        }

        // Reads the scalar COUNT(*) value from the first cell of a COUNT query result.
        private static long TryGetRowCount(QueryModel countResult)
        {
            if (countResult?.Output?.Rows?.Data?.Any() != true) return 0;
            var firstRow = countResult.Output.Rows.Data[0];
            if (firstRow?.Count > 0 && long.TryParse(firstRow[0]?.ToString(), out var cnt))
                return cnt < 0 ? 0 : cnt;
            return 0;
        }

        // Runs the COUNT query defensively so a COUNT failure (permissions, timeout,
        // unsupported projection) can never break the data fetch itself. On failure
        // we degrade to `fallback` (typically the page row count) so the caller still
        // gets a sensible, non-zero-ish value instead of an exception.
        private async Task<long> ExecuteCountAsync(ConnectionDB connection, string dialect, string countSql, long fallback)
        {
            try
            {
                var countResult = await ExecuteRawSqlAsync(connection, countSql, dialect);
                return TryGetRowCount(countResult);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Ontology COUNT query failed; falling back to page count. SQL: {Sql}", countSql);
                return fallback;
            }
        }

        private static string GetDialect(ConnectionDB connection)
        {
            return connection.PlatformName?.ToLowerInvariant() switch
            {
                "mysql" or "mariadb" => "mysql",
                "clickhouse" => "clickhouse",
                "oracledb" => "oracle",
                "mssql" or "sqlserver" => "sqlserver",
                "snowflake" => "snowflake",
                "databricks" => "databricks",
                "bigquery" => "bigquery",
                _ => "postgres"
            };
        }

        private static (string RootCol, string OtherCol) ExtractLinkColumns(string joinExpression, string rootTable, string otherTable)
        {
            if (string.IsNullOrWhiteSpace(joinExpression)) return (null, null);
            var eqIdx = joinExpression.IndexOf('=');
            if (eqIdx < 0) return (null, null);

            var left = joinExpression.Substring(0, eqIdx);
            var right = joinExpression.Substring(eqIdx + 1);
            var leftCol = LastIdentifier(left);
            var rightCol = LastIdentifier(right);
            if (leftCol == null || rightCol == null) return (null, null);

            var leftMentionsRoot = MentionsTable(left, rootTable);
            var leftMentionsOther = MentionsTable(left, otherTable);
            return (leftMentionsRoot && !leftMentionsOther) ? (leftCol, rightCol) : (rightCol, leftCol);
        }

        private static string LastIdentifier(string expr)
        {
            if (string.IsNullOrWhiteSpace(expr)) return null;
            var withoutOn = System.Text.RegularExpressions.Regex.Replace(expr, @"\bON\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var dotIdx = withoutOn.LastIndexOf('.');
            var token = dotIdx >= 0 ? withoutOn.Substring(dotIdx + 1) : withoutOn;
            var m = System.Text.RegularExpressions.Regex.Match(token, @"(\w+)");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static bool MentionsTable(string side, string table)
        {
            if (string.IsNullOrEmpty(side) || string.IsNullOrEmpty(table)) return false;
            if (side.Contains(table + ".", StringComparison.OrdinalIgnoreCase)) return true;
            var last = table.Contains('.') ? table.Split('.').Last() : table;
            return side.Contains(last + ".", StringComparison.OrdinalIgnoreCase);
        }

        private async Task<string> ResolveTableNameAsync(string tableId, SemanticViewVertex view)
        {
            var fromView = view?.Provenance?.SourceTable;
            if (!string.IsNullOrEmpty(fromView)) return fromView;

            var key = tableId != null && tableId.Contains('/') ? tableId.Split('/').Last() : tableId;
            try
            {
                var table = await _arango.GetVertexByKeyAsync<TableVertex>("Table", key);
                if (!string.IsNullOrEmpty(table?.FullName)) return table.FullName;
                if (!string.IsNullOrEmpty(table?.Name)) return table.Name;
            }
            catch
            {
            }

            return ExtractTableNameFromId(tableId);
        }

        private static string ExtractTableNameFromId(string tableId)
        {
            if (string.IsNullOrEmpty(tableId)) return "unknown";
            var parts = tableId.Split('/');
            return parts.Length > 1 ? parts.Last() : tableId;
        }

        private static string ExtractTableFromId(string tableId) => ExtractTableNameFromId(tableId);

        private static string ExtractTableShortName(string tableName)
        {
            if (string.IsNullOrEmpty(tableName)) return "DATA";
            return tableName.Length > 20 ? tableName.Substring(0, 20).ToUpperInvariant() : tableName.ToUpperInvariant();
        }

        private static string ExtractFkColumnFromJoin(string joinExpression, string tableName)
        {
            if (string.IsNullOrEmpty(joinExpression)) return null;

            var patterns = new[]
            {
                $"{tableName}.\"([^\"]+)\"",
                $"{tableName}.([\\w]+)",
                $"\"?{tableName}\"?\\.\"?([\\w]+)\"?"
            };

            foreach (var pattern in patterns)
            {
                var match = System.Text.RegularExpressions.Regex.Match(
                    joinExpression,
                    pattern,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                    return match.Groups[1].Value;
            }

            return null;
        }
    }
}
