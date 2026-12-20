using System.Net.Http.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ArangoDBNetStandard;
using ArangoDBNetStandard.CollectionApi.Models;
using ArangoDBNetStandard.CursorApi;
using ArangoDBNetStandard.CursorApi.Models;
using ArangoDBNetStandard.DocumentApi.Models;
using ArangoDBNetStandard.GraphApi.Models;
using ArangoDBNetStandard.Transport;
using ArangoDBNetStandard.Transport.Http;
using Azure;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.DTO;
using ArangoDBNetStandard.DocumentApi.Models;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.Repository.Graph
{
    /// <summary>
    /// Defines a generic graph traversal or collection query.
    /// </summary>
    /// <typeparam name="T">The C# type to deserialize the results into.</typeparam>
    public class GraphTraversal<T>
    {
        public string StartVertexId { get; set; }
        public string GraphName { get; set; }
        public string ReturnExpression { get; set; } = "v";
        public int MinDepth { get; set; } = 1;
        public int MaxDepth { get; set; } = 1;
        public string Direction { get; set; } = "OUTBOUND";
        public IEnumerable<string> EdgeCollections { get; set; }
        public string VertexFilter { get; set; }
        public int? Limit { get; set; }
        public Dictionary<string, object> BindVars { get; set; }

        /// <summary>
        /// Explicitly specifies the collection name for queries that iterate over a collection,
        /// overriding the default convention of deriving it from the type T.
        /// </summary>
        public string CollectionName { get; set; }
    }

    public class ArangoGraphService
    {
        public readonly ArangoDBClient _client;
        private readonly ICursorApiClient _cursorApi;
        private readonly ILogger<ArangoGraphService> _logger;



        private readonly (string Url, string Db, string User, string Password) _conn;

        public ArangoGraphService(string serverUrl, string dbName, string username, string password, ILogger<ArangoGraphService> logger)
        {
            _conn = (serverUrl.TrimEnd('/'), dbName, username, password);
            var transport = ArangoTransport.Create(serverUrl, dbName, username, password);
            _client = new ArangoDBClient(transport, new SystemTextJsonSerializer());
            //_client = new ArangoDBClient(transport);
            _cursorApi = _client.Cursor;

            _logger = logger;
        }

        public const string CatalogSearchView = "vp_catalog_search";
        public const string TextAnalyzer = "vp_text_en";
        private static volatile bool _catalogSearchReady;

        /// <summary>
        /// The catalog's keyword index (ArangoSearch): an English text analyzer (lower case, no accents, stemming) and one
        /// view over tables, columns, KPIs and ontology concepts, ranked with BM25. Idempotent; safe to call on every start.
        /// </summary>
        public async Task<bool> EnsureCatalogSearchAsync()
        {
            if (_catalogSearchReady) return true;
            using var http = new HttpClient { BaseAddress = new Uri($"{_conn.Url}/_db/{_conn.Db}/"), Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{_conn.User}:{_conn.Password}")));
            async Task<bool> Ok(HttpResponseMessage r, string what)
            {
                if (r.IsSuccessStatusCode || (int)r.StatusCode == 409) return true; // 409: already there
                _logger.LogWarning("Catalog search: {What} failed: {Status} {Body}", what, (int)r.StatusCode, await r.Content.ReadAsStringAsync());
                return false;
            }
            try
            {
                if ((await http.GetAsync($"_api/analyzer/{TextAnalyzer}")).StatusCode == System.Net.HttpStatusCode.NotFound
                    && !await Ok(await http.PostAsync("_api/analyzer", Json(new
                    {
                        name = TextAnalyzer,
                        type = "text",
                        properties = new { locale = "en", @case = "lower", accent = false, stemming = true, stopwords = Array.Empty<string>() },
                        features = new[] { "frequency", "norm", "position" },
                    })), "analyzer")) return false;
                var fields = new Dictionary<string, object>
                {
                    ["Table"] = Link("name", "friendlyName", "summary", "fullName"),
                    ["Column"] = Link("name", "businessMeaning"),
                    ["TableKpi"] = Link("title", "description"),
                    ["OntologyConcept"] = Link("label", "description", "keywords", "synonyms"),
                };
                var exists = (await http.GetAsync($"_api/view/{CatalogSearchView}")).IsSuccessStatusCode;
                var ok = exists
                    ? await Ok(await http.PatchAsync($"_api/view/{CatalogSearchView}/properties", Json(new { links = fields })), "view links")
                    : await Ok(await http.PostAsync("_api/view", Json(new { name = CatalogSearchView, type = "arangosearch", links = fields })), "view");
                _catalogSearchReady = ok;
                if (ok) _logger.LogInformation("Catalog search index ready ({View})", CatalogSearchView);
                return ok;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "Catalog search index unavailable");
                return false;
            }

            // Arango doesn't accept chunked request bodies: send buffered JSON with a length
            static StringContent Json(object body) => new(System.Text.Json.JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");

            static object Link(params string[] names) => new
            {
                includeAllFields = false,
                fields = names.ToDictionary(n => n, _ => (object)new { analyzers = new[] { TextAnalyzer, "identity" } }),
            };
        }

        // ====================================================================
        // Generic Traversal Method
        // ====================================================================

        public async Task<IEnumerable<T>> TraverseGraphAsync<T>(GraphTraversal<T> traversal)
        {
            if (string.IsNullOrEmpty(traversal.StartVertexId) && string.IsNullOrEmpty(traversal.VertexFilter))
            {
                throw new ArgumentException("Either StartVertexId or a VertexFilter must be provided.");
            }
            if (string.IsNullOrEmpty(traversal.GraphName))
            {
                throw new ArgumentException("GraphName is required.");
            }

            var aql = new StringBuilder();
            var bindVars = traversal.BindVars ?? new Dictionary<string, object>();
            string forVariable = traversal.ReturnExpression.Split('.')[0];

            if (!string.IsNullOrEmpty(traversal.StartVertexId))
            {
                aql.Append($"FOR {forVariable}, e, p IN {traversal.MinDepth}..{traversal.MaxDepth} {traversal.Direction} @startVertex GRAPH @graphName");
                bindVars["startVertex"] = traversal.StartVertexId;
                bindVars["graphName"] = traversal.GraphName;

                if (traversal.EdgeCollections?.Any() == true)
                {
                    aql.Append(" OPTIONS { edgeCollections: @edgeCollections }");
                    bindVars["edgeCollections"] = traversal.EdgeCollections;
                }
            }
            else
            {
                string collectionName = !string.IsNullOrEmpty(traversal.CollectionName)
                    ? traversal.CollectionName
                    : typeof(T).Name.Replace("Vertex", "");
                aql.Append($"FOR {forVariable} IN {collectionName}");
            }

            if (!string.IsNullOrWhiteSpace(traversal.VertexFilter))
            {
                aql.Append($" FILTER {traversal.VertexFilter}");
            }

            if (traversal.Limit.HasValue)
            {
                aql.Append($" LIMIT {traversal.Limit.Value}");
            }

            aql.Append($" RETURN {traversal.ReturnExpression}");

            var response = await _client.Cursor.PostCursorAsync<T>(new PostCursorBody { Query = aql.ToString(), BindVars = bindVars });
            return response.Result;
        }

        // ====================================================================
        // Graph and Vertex/Edge Management
        // ====================================================================

        public virtual async Task CreateCollectionAsync(string collectionName)
        {
            await _client.Collection.PostCollectionAsync(new PostCollectionBody { Name = collectionName });
        }

        /// <summary>
        /// A unique persistent index over these fields; documents missing one of them are left out. Idempotent.
        /// Throws when the server can't make it, so callers that rely on it don't write without it.
        /// </summary>
        public async Task EnsureUniqueSparseIndexAsync(string collectionName, params string[] fields)
        {
            using var http = new HttpClient { BaseAddress = new Uri($"{_conn.Url}/_db/{_conn.Db}/"), Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{_conn.User}:{_conn.Password}")));
            // buffered JSON with a length: Arango doesn't accept chunked request bodies
            var body = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { type = "persistent", fields, unique = true, sparse = true }),
                System.Text.Encoding.UTF8, "application/json");
            var response = await http.PostAsync($"_api/index?collection={Uri.EscapeDataString(collectionName)}", body);
            response.EnsureSuccessStatusCode(); // 200: already there, 201: created
        }

        public async Task CreateGraphAsync(string graphName)
        {
            // Ensure ontology collections exist before graph creation
            var ontologyCollections = new[] { "OntologyConcept", "OntologyProperty", "OntologyConstraint",
                "OBJECT_PROPERTY", "SUB_CLASS_OF", "DOMAIN_OF", "RANGE_OF", "INVERSE_OF", "MAPS_TO", "VALIDATES" };
            foreach (var coll in ontologyCollections)
            {
                try
                {
                    await _client.Collection.GetCollectionAsync(coll);
                }
                catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1203) // collection not found
                {
                    await _client.Collection.PostCollectionAsync(new PostCollectionBody
                    {
                        Name = coll,
                        Type = ArangoDBNetStandard.CollectionApi.Models.CollectionType.Document
                    });
                }
            }

            var edgeDefinitions = new List<EdgeDefinition>
            {
                new EdgeDefinition { Collection = "HasSchema", From = new[] { "Database" }, To = new[] { "Schema" } },
                new EdgeDefinition { Collection = "HasTable", From = new[] { "Schema" }, To = new[] { "Table" } },
                new EdgeDefinition { Collection = "HasColumn", From = new[] { "Table" }, To = new[] { "Column" } },
                new EdgeDefinition { Collection = "HasStats", From = new[] { "Table" }, To = new[] { "TableStats" } },
                new EdgeDefinition { Collection = "HasLineage", From = new[] { "Table", "Column" }, To = new[] { "TableLineage", "ColumnLineage" } },
                new EdgeDefinition { Collection = "HasKpi", From = new[] { "Table" }, To = new[] { "TableKpi" } },
                new EdgeDefinition { Collection = "PROFILE_OF", From = new[] { "ColumnProfileSnapshot" }, To = new[] { "Column" } },
                new EdgeDefinition { Collection = "CAPTURED", From = new[] { "IngestionRun" }, To = new[] { "ColumnProfileSnapshot" } },
                new EdgeDefinition { Collection = "APPLIES_TO", From = new[] { "DQRule" }, To = new[] { "Table", "Column" } },
                new EdgeDefinition { Collection = "EXECUTION_OF", From = new[] { "DQExecution" }, To = new[] { "DQRule" } },
                new EdgeDefinition { Collection = "BASED_ON", From = new[] { "DQExecution" }, To = new[] { "ColumnProfileSnapshot" } },
                new EdgeDefinition { Collection = "TRIGGERED_BY", From = new[] { "DQViolation", "Anomaly" }, To = new[] { "DQExecution" } },
                new EdgeDefinition { Collection = "DESCRIBED_BY", From = new[] { "Table" }, To = new[] { "Glossary" } },
                new EdgeDefinition { Collection = "HAS_PROFILE_RUN", From = new[] { "Table" }, To = new[] { "QualityProfileRun" } },
                new EdgeDefinition { Collection = "PART_OF_PROFILE", From = new[] { "QualityProfileRun" }, To = new[] { "DQRule" } },
                new EdgeDefinition { Collection = "RESULT_OF", From = new[] { "QualityProfileRun" }, To = new[] { "QualityProfileRun" } },
                new EdgeDefinition { Collection = "DESCRIBES", From = new[] { "SemanticView" }, To = new[] { "Table" } },
                new EdgeDefinition { Collection = "OBJECT_PROPERTY", From = new[] { "OntologyConcept" }, To = new[] { "OntologyConcept" } },
                new EdgeDefinition { Collection = "SUB_CLASS_OF", From = new[] { "OntologyConcept" }, To = new[] { "OntologyConcept" } },
                new EdgeDefinition { Collection = "DOMAIN_OF", From = new[] { "OntologyProperty" }, To = new[] { "OntologyConcept" } },
                new EdgeDefinition { Collection = "RANGE_OF", From = new[] { "OntologyProperty" }, To = new[] { "OntologyConcept" } },
                new EdgeDefinition { Collection = "INVERSE_OF", From = new[] { "OntologyProperty" }, To = new[] { "OntologyProperty" } },
                new EdgeDefinition { Collection = "MAPS_TO", From = new[] { "OntologyConcept" }, To = new[] { "Table" } },
                new EdgeDefinition { Collection = "VALIDATES", From = new[] { "OntologyConstraint" }, To = new[] { "OntologyConcept" } }
            };

            var graphBody = new PostGraphBody
            {
                Name = graphName,
                EdgeDefinitions = edgeDefinitions,
                OrphanCollections = new List<string> { "ProfilingTask", "BusinessTerm", "PIIType", "Glossary","Ontology", "Pipeline", "Notebook", "Job", "Dashboard", "OntologyConcept", "OntologyProperty", "OntologyConstraint" }
            };

            await _client.Graph.PostGraphAsync(graphBody);
        }

        public async Task<string> CreateVertexAsync(string collectionName, object document)
        {
            var response = await _client.Document.PostDocumentAsync<object>(collectionName, document);
            return response._id;
        }

        public async Task<string> UpdateVertexAsync(string vertexId, object partialUpdate)
        {
            if (string.IsNullOrWhiteSpace(vertexId))
                throw new ArgumentException("Vertex ID is required.", nameof(vertexId));

            if (partialUpdate == null)
                throw new ArgumentNullException(nameof(partialUpdate));

            try
            {
                IDictionary<string, object> patchData;

                if (partialUpdate is IDictionary<string, object> dict)
                {
                    patchData = dict.Where(kvp => kvp.Value != null)
                                    .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
                }
                else
                {
                    patchData = partialUpdate.GetType()
                                             .GetProperties()
                                             .Where(p => p.GetValue(partialUpdate) != null)
                                             .ToDictionary(p => p.Name, p => p.GetValue(partialUpdate));
                }

                // Always stamp the update time
                patchData["lastUpdatedAt"] = DateTime.UtcNow;

                // Split _id into collection/key if needed
                string collectionName, documentKey;
                if (vertexId.Contains("/"))
                {
                    var parts = vertexId.Split('/');
                    collectionName = parts[0];
                    documentKey = parts[1];
                }
                else
                {
                    throw new ArgumentException("Vertex ID must include collection, e.g., 'Table/123'.", nameof(vertexId));
                }

                // Fix: Pass `null` for the `PatchDocumentQuery` parameter instead of `patchData`
                var response = await _client.Document.PatchDocumentAsync<object, object>(
                    collectionName,
                    documentKey,
                    patchData
                );

                return response._id;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"❌ UpdateVertexAsync failed for {vertexId}: {ex.Message}");
                throw;
            }
        }

        //public async Task<string> UpdateVertexAsync(string vertexId, object partialUpdate)
        //{
        //    if (string.IsNullOrWhiteSpace(vertexId))
        //        throw new ArgumentException("Vertex ID is required.", nameof(vertexId));

        //    if (partialUpdate == null)
        //        throw new ArgumentNullException(nameof(partialUpdate));

        //    try
        //    {
        //        // Step 1: Serialize the incoming object (e.g., { HasSemantic = true }) to a JSON string.
        //        // This correctly converts the property name to "hasSemantic" based on standard JSON conventions.
        //        var jsonString = JsonSerializer.Serialize(partialUpdate,
        //                new JsonSerializerOptions
        //                {
        //                    // No PropertyNamingPolicy → PascalCase
        //                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        //                }
        //            );


        //        // Step 2: Deserialize that JSON string back into a dictionary.
        //        // The keys of this dictionary will now have the correct casing for the database ("hasSemantic").
        //        var patchData = JsonSerializer.Deserialize<IDictionary<string, object>>(jsonString);

        //        // Step 3: Always stamp the update time for tracking purposes.
        //        patchData["lastUpdatedAt"] = DateTime.UtcNow;

        //        string collectionName, documentKey;
        //        if (vertexId.Contains("/"))
        //        {
        //            var parts = vertexId.Split('/');
        //            collectionName = parts[0];
        //            documentKey = parts[1];
        //        }
        //        else
        //        {
        //            throw new ArgumentException("Vertex ID must include the collection name, e.g., 'Table/123'.", nameof(vertexId));
        //        }

        //        // Step 4: Perform the PATCH operation using the correctly formatted data.
        //        var response = await _client.Document.PatchDocumentAsync<object, object>(
        //            collectionName,
        //            documentKey,
        //            patchData
        //        );

        //        return response._id;
        //    }
        //    catch (Exception ex)
        //    {
        //        // Use structured logging for better error diagnostics.
        //        _logger.LogError(ex, "UpdateVertexAsync failed for {VertexId}", vertexId);
        //        throw;
        //    }
        //}


        public async Task<string> UpdateVertexAsync<T>(string collectionName, string key, T updatedDocument)
        {
            var response = await _client.Document.PutDocumentAsync<T>(
                collectionName, key, updatedDocument, new PutDocumentQuery { ReturnNew = true, WaitForSync = true });
            return response._id;
        }

        /// <summary>
        /// Partial update (PATCH). Serializes <paramref name="partialUpdate"/> through the configured
        /// camelCase serializer so field casing matches how vertices are created/read everywhere else,
        /// and only the supplied fields are touched (existing fields such as tableId are never wiped).
        /// Prefer this over the full-replace <see cref="UpdateVertexAsync{T}"/> PUT for job progress updates.
        /// </summary>
        public async Task<string> PatchVertexAsync<T>(string collectionName, string key, T partialUpdate)
        {
            if (string.IsNullOrWhiteSpace(collectionName))
                throw new ArgumentException("Collection name is required.", nameof(collectionName));
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Document key is required.", nameof(key));
            if (partialUpdate == null)
                throw new ArgumentNullException(nameof(partialUpdate));

            var response = await _client.Document.PatchDocumentAsync<object, object>(
                collectionName, key, partialUpdate);
            return response._id;
        }

        public async Task<string> UpsertVertexWithDeltaAsync<T>(string collectionName, string key, T newData, string parentId, string edgeCollection, string changeType, string graphName)
        {
            string docId = $"{collectionName}/{key}";
            try
            {
                var existing = await _client.Document.GetDocumentAsync<T>(collectionName, key);
                var existingJson = JsonSerializer.Serialize(existing);
                var newJson = JsonSerializer.Serialize(newData);

                if (existingJson != newJson)
                {
                    string newKey = $"{key}_{DateTime.UtcNow.Ticks}";
                    var docAsDict = JsonSerializer.Deserialize<Dictionary<string, object>>(newJson);
                    docAsDict["_key"] = newKey;
                    var response = await _client.Document.PostDocumentAsync(collectionName, (object)docAsDict);
                    await _client.Graph.PostEdgeAsync(graphName, "WasUpdatedFrom", new { _from = docId, _to = response._id, changeType, changedAt = DateTime.UtcNow });
                    await _client.Graph.PostEdgeAsync(graphName, edgeCollection, new { _from = parentId, _to = response._id, changeType = "Repointed", changedAt = DateTime.UtcNow });
                    return response._id;
                }
                else
                {
                    await _client.Document.PatchDocumentAsync<object, object>(collectionName, key, new { lastSeenAt = DateTime.UtcNow });
                    return docId;
                }
            }
            catch (ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1202)
            {
                var json = JsonSerializer.Serialize(newData);
                var docAsDict = JsonSerializer.Deserialize<Dictionary<string, object>>(json);
                docAsDict["_key"] = key;
                var response = await _client.Document.PostDocumentAsync(collectionName, (object)docAsDict);
                await _client.Graph.PostEdgeAsync(graphName, edgeCollection, new { _from = parentId, _to = response._id, changeType = "Created", changedAt = DateTime.UtcNow });
                return response._id;
            }
        }

        public async Task<string> CreateEdgeAsync(string graphName, string edgeCollection, ArangoEdge edgeData)
        {
            var response = await _client.Graph.PostEdgeAsync(
                graphName, edgeCollection, new { _from = edgeData.From, _to = edgeData.To }, new PostEdgeQuery { ReturnNew = true, WaitForSync = true });
            return response.Edge._id;
        }

        public async Task<string> UpdateEdgeAsync<T>(string collectionName, string key, T updatedEdge)
        {
            var response = await _client.Document.PutDocumentAsync<T>(
                collectionName, key, updatedEdge, new PutDocumentQuery { ReturnNew = true, WaitForSync = true });
            if (response.New is DocumentBase documentBase)
            {
                return documentBase._id;
            }
            throw new InvalidOperationException("The updated edge does not contain a valid '_id' property.");
        }

        /// <summary>
        /// Idempotently creates or updates an edge between two vertices.
        /// It ensures that only one edge of a given type exists between the two specific documents.
        /// </summary>
        /// <param name="edgeCollection">The name of the edge collection (e.g., "HasTable").</param>
        /// <param name="fromId">The full _id of the starting vertex.</param>
        /// <param name="toId">The full _id of the ending vertex.</param>
        /// <param name="edgeData">An optional anonymous object with any additional properties for the edge.</param>
        public async Task UpsertEdgeAsync(string edgeCollection, string fromId, string toId, object edgeData = null)
        {

            var query = $@"
                            UPSERT {{ _from: @from, _to: @to }}
                            INSERT @fullEdgeData
                            UPDATE {{}}
                            IN @@collection
                        ";

            var fullEdgeData = new Dictionary<string, object>
            {
                { "_from", fromId },
                { "_to", toId }
            };

            // Merge additional properties if they exist
            if (edgeData != null)
            {
                var properties = edgeData.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(edgeData));
                foreach (var prop in properties)
                {
                    fullEdgeData[prop.Key] = prop.Value;
                }
            }

            var bindVars = new Dictionary<string, object>
            {
                { "from", fromId },
                { "to", toId },
                { "fullEdgeData", fullEdgeData },
                { "@collection", edgeCollection }
            };

            try
            {
                await _client.Cursor.PostCursorAsync<object>(new PostCursorBody
                {
                    Query = query,
                    BindVars = bindVars
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to upsert edge in {Collection} from {FromId} to {ToId}", edgeCollection, fromId, toId);
                throw;
            }
        }

        // ====================================================================
        // Data Retrieval Methods
        // ====================================================================

        public async Task<List<dynamic>> QueryData(string dbName)
        {
            string aql = @"FOR db IN Database FILTER db.Name == @dbName FOR v, e, p IN 1..4 OUTBOUND db GRAPH 'MetadataGraph' RETURN { database: db, vertex: v, edge: e, path: p }";
            var response = await _client.Cursor.PostCursorAsync<dynamic>(
                new PostCursorBody { Query = aql, BindVars = new Dictionary<string, object> { { "dbName", dbName } } });
            return new List<dynamic>(response.Result);
        }

        public async Task<List<DatabaseWithSchemasDto>> GetMetadataByConnectionId(string connectionId)
        {
            var result = new List<DatabaseWithSchemasDto>();
            var dbsResponse = await _client.Cursor.PostCursorAsync<DatabaseVertex>(new PostCursorBody
            {
                Query = "FOR db IN Database FILTER db.ConnectionId == @connectionId RETURN db",
                BindVars = new Dictionary<string, object> { ["connectionId"] = connectionId }
            });
            foreach (var db in dbsResponse.Result)
            {
                var dbDto = new DatabaseWithSchemasDto { Database = db, Schemas = new List<SchemaWithTablesDto>() };
                var schemas = await GetSchemasForDatabase(db.Id);
                foreach (var schema in schemas)
                {
                    var schemaDto = new SchemaWithTablesDto { Schema = schema, Tables = new List<TableVertex>() };
                    var tables = await GetTablesForSchema(schema.Id);
                    //schemaDto.Tables.AddRange(tables);
                    foreach (var table in tables)
                    {
                        var columns = await GetColumnsForTable(table.Id);
                        var tableDTO = new TableWithColumnsDto();
                        tableDTO.Table = table;
                        tableDTO.Columns.AddRange(columns);
                        schemaDto.TableDTOs.Add(tableDTO);

                    }


                    dbDto.Schemas.Add(schemaDto);
                }
                result.Add(dbDto);
            }
            return result;
        }


        /// <summary>
        /// Retrieves the entire metadata hierarchy (Databases, Schemas, Tables, Columns) 
        /// for a given connectionId using a single, efficient AQL query.
        /// This avoids the N+1 problem of the previous implementation.
        /// </summary>
        /// <param name="connectionId">The identifier of the connection.</param>
        /// <returns>A list of fully populated DatabaseWithSchemasDto objects.</returns>
        public async Task<List<DatabaseWithSchemasDto>> GetMetadataByConnectionIdNew(string connectionId)
        {
            _logger.LogInformation("Executing single-query metadata fetch for ConnectionId: {ConnectionId}", LogSafe.Clean(connectionId));

            // This single AQL query rebuilds the entire nested structure on the server side.
            // The FILTER clause is updated to check for both "ConnectionId" and "connectionId".
            var query = @"
FOR db IN Database
    FILTER db.ConnectionId == @connectionId OR db.connectionId == @connectionId
    LET schemas = (
        FOR schema IN 1..1 OUTBOUND db._id HasSchema
            LET tables = (
                FOR table IN 1..1 OUTBOUND schema._id HasTable
                    LET columns = (
                        FOR column IN 1..1 OUTBOUND table._id HasColumn
                            RETURN column
                    )
                    // This structure maps to the TableWithColumnsDto
                    RETURN {
                        Table: table,
                        Columns: columns
                    }
            )
            // This structure maps to the SchemaWithTablesDto
            RETURN {
                Schema: schema,
                TableDTOs: tables
            }
    )
    // This final structure maps to the DatabaseWithSchemasDto
    RETURN {
        Database: db,
        Schemas: schemas
    }";

            try
            {
                var response = await _client.Cursor.PostCursorAsync<DatabaseWithSchemasDto>(new PostCursorBody
                {
                    Query = query,
                    BindVars = new Dictionary<string, object> { ["connectionId"] = connectionId }
                });

                // The result is already in the desired shape and can be returned directly.
                return response.Result.ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to execute single-query metadata fetch for ConnectionId: {ConnectionId}", LogSafe.Clean(connectionId));
                throw; // Re-throw the exception to be handled by the calling service
            }
        }
        public async Task<T> GetVertexByKeyAsync<T>(string collectionName, string key)
        {
            try { return await _client.Document.GetDocumentAsync<T>(collectionName, key); }
            catch (ApiErrorException ex) when ((int)ex.ApiError.Code == 404) { return default; }
        }

        public async Task<T> GetVertexByIdAsync<T>(string id) where T : class
        {
            return await _client.Document.GetDocumentAsync<T>(id);
        }

        public async Task<List<DatabaseVertex>> GetAllDatabases()
        {
            var traversal = new GraphTraversal<DatabaseVertex>
            {
                GraphName = "MetadataGraph",
                ReturnExpression = "db",
                VertexFilter = "IS_SAME_COLLECTION('Database', db)",
                CollectionName = "Database"
            };
            return (await TraverseGraphAsync(traversal)).ToList();
        }

        public async Task<List<SchemaVertex>> GetSchemasForDatabase(string dbId)
        {
            var traversal = new GraphTraversal<SchemaVertex>
            {
                StartVertexId = dbId,
                GraphName = "MetadataGraph",
                Direction = "OUTBOUND",
                EdgeCollections = new[] { "HasSchema" }
            };
            return (await TraverseGraphAsync(traversal)).ToList();
        }

        /// <summary>A table found by name under a database (estimates): its key, full name and row count.</summary>
        public sealed class TableSizeDto
        {
            public string Key { get; set; } = "";
            public string Name { get; set; } = "";
            public string? FullName { get; set; }
            public long? RowCount { get; set; }
        }

        /// <summary>Tables of a database (through its schemas) whose name is one of these, case-insensitive.</summary>
        public async Task<List<TableSizeDto>> TablesNamedInDatabaseAsync(string databaseId, IEnumerable<string> names)
        {
            var lower = names.Select(n => n.ToLowerInvariant()).Distinct().ToList();
            if (lower.Count == 0) return new();
            var response = await _client.Cursor.PostCursorAsync<TableSizeDto>(new PostCursorBody
            {
                Query = @"FOR v IN 2..2 OUTBOUND @db HasSchema, HasTable
                            FILTER IS_SAME_COLLECTION('Table', v) AND v.removedAt == null AND LOWER(v.name) IN @names
                            RETURN { Key: v._key, Name: v.name, FullName: v.fullName, RowCount: v.rowCount }",
                BindVars = new Dictionary<string, object> { ["db"] = databaseId, ["names"] = lower },
            });
            return response.Result?.ToList() ?? new();
        }

        public async Task<List<TableVertex>> GetTablesForSchema(string schemaId)
        {
            var traversal = new GraphTraversal<TableVertex>
            {
                StartVertexId = schemaId,
                GraphName = "MetadataGraph",
                Direction = "OUTBOUND",
                EdgeCollections = new[] { "HasTable" }
            };
            return (await TraverseGraphAsync(traversal)).ToList();
        }

        public async Task<List<ColumnVertex>> GetColumnsForTable(string tableId)
        {
            var traversal = new GraphTraversal<ColumnVertex>
            {
                StartVertexId = tableId,
                GraphName = "MetadataGraph",
                Direction = "OUTBOUND",
                EdgeCollections = new[] { "HasColumn" }
            };
            return (await TraverseGraphAsync(traversal)).ToList();
        }

        public async Task<List<TableStatsVertex>> GetTableStatsForTable(string tableId)
        {
            var traversal = new GraphTraversal<TableStatsVertex>
            {
                StartVertexId = tableId,
                GraphName = "MetadataGraph",
                Direction = "OUTBOUND",
                EdgeCollections = new[] { "HasStats" }
            };
            return (await TraverseGraphAsync(traversal)).ToList();
        }

        public async Task<TableWithStats?> GetTableWithStatsById(string tableId)
        {
            var query = @"LET table = DOCUMENT(@tableId) LET stats = FIRST(FOR v IN 1..1 OUTBOUND @tableId HasStats RETURN v) LET columnCount = LENGTH(FOR v IN 1..1 OUTBOUND @tableId HasColumn RETURN 1) RETURN { table: table, stats: stats, columnCount: columnCount }";
            var response = await _client.Cursor.PostCursorAsync<TableWithStats>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["tableId"] = tableId } });
            return response.Result.FirstOrDefault();
        }

        public async Task<TableLineageVertex> GetTableLineagesByTableIdAsync(string tableId)
        {
            var traversal = new GraphTraversal<TableLineageVertex>
            {
                StartVertexId = tableId,
                GraphName = "MetadataGraph",
                Direction = "OUTBOUND",
                EdgeCollections = new[] { "HasLineage" },
                VertexFilter = "IS_SAME_COLLECTION('TableLineage', v)",
                Limit = 1
            };
            return (await TraverseGraphAsync(traversal)).FirstOrDefault();
        }

        // table by Job Id

        public async Task<List<TableVertex>> GetTablesByJobIdAsync(string jobId)
        {
            // This AQL looks inside the 'TableLineage' documents (the JSON blobs)
            // and finds any Upstream or Downstream reference that contains the specific JobID.
            // It then traverses backwards (INBOUND) to find the Table that owns that lineage.

            var query = @"
                            FOR lineage IN TableLineage
                                FILTER (lineage.tableLineageResponse.upstreams[*].jobInfos[*].jobId ANY == @jobId)
                                OR 
                                (lineage.tableLineageResponse.downstreams[*].jobInfos[*].jobId ANY == @jobId)
            
                                FOR v IN 1..1 INBOUND lineage._id GRAPH 'MetadataGraph'
                                RETURN v
                        ";

            var bindVars = new Dictionary<string, object> { { "jobId", jobId } };

            // Assuming you have a generic query execution method
            // If not, adapt to your cursor logic
            var response = await _client.Cursor.PostCursorAsync<TableVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result.ToList();
        }


        public async Task<List<TableVertex>> GetTablesWhereJobIsUpstreamAsync(string jobId)
        {
            // This query first finds the 'TableLineage' documents where the jobId appears in any upstream job.
            // Then, it performs a highly efficient INBOUND graph traversal from those documents
            // to find the source Table vertices. This is the idiomatic way to query graphs in ArangoDB.
            var query = @"
        FOR doc IN TableLineage
            FILTER doc.tableLineageResponse.upstreams[*].jobInfos[*].jobId ANY == @jobId
            
            // Traverse 1 level INBOUND (backwards) from the found 'doc' using the graph definition.
            FOR tableVertex IN 1..1 INBOUND doc._id GRAPH 'MetadataGraph'
                // Optional but good practice: ensure we only return vertices from the Table collection.
                FILTER IS_SAME_COLLECTION('Table', tableVertex)
                RETURN DISTINCT tableVertex
    ";

            return await ExecuteGenericTableQuery(query, jobId);
        }

        public async Task<List<TableVertex>> GetTablesWhereJobIsDownstreamAsync(string jobId)
        {
            // This query is identical to the upstream version, but filters on the 'downstreams' array instead.
            var query = @"
        FOR doc IN TableLineage
            FILTER doc.tableLineageResponse.downstreams[*].jobInfos[*].jobId ANY == @jobId

            // Traverse 1 level INBOUND (backwards) from the found 'doc' using the graph definition.
            FOR tableVertex IN 1..1 INBOUND doc._id GRAPH 'MetadataGraph'
                // Optional but good practice: ensure we only return vertices from the Table collection.
                FILTER IS_SAME_COLLECTION('Table', tableVertex)
                RETURN DISTINCT tableVertex
    ";

            return await ExecuteGenericTableQuery(query, jobId);
        }

 




        private async Task<List<TableVertex>> ExecuteGenericTableQuery(string query, string jobId)
        {
            var bindVars = new Dictionary<string, object> { { "jobId", jobId } };

            var response = await _client.Cursor.PostCursorAsync<TableVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result.ToList();
        }

        public async Task<TableVertex> GetTableByIdAsync(string tableId)
        {
            var traversal = new GraphTraversal<TableVertex>
            {
                GraphName = "MetadataGraph",
                ReturnExpression = "t",
                VertexFilter = "t._id == @tableId",
                Limit = 1,
                BindVars = new Dictionary<string, object> { { "tableId", tableId } },
                CollectionName = "Table"
            };
            return (await TraverseGraphAsync(traversal)).FirstOrDefault();
        }

        /// <summary>
        /// Stable paged scan of all table vertices (sort by <c>_key</c>). Use with incrementing offset until an empty batch.
        /// </summary>
        public async Task<List<TableVertex>> GetTableVerticesPagedAsync(int offset, int pageSize)
        {
            const string query = @"FOR t IN Table SORT t._key LIMIT @offset, @count RETURN t";
            var response = await _client.Cursor.PostCursorAsync<TableVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = new Dictionary<string, object>
                {
                    ["offset"] = offset,
                    ["count"] = pageSize
                }
            });
            return response.Result?.ToList() ?? new List<TableVertex>();
        }

        /// <summary>
        /// Counts <c>Table</c> vertices after optional key filter and Arango-side text search (name, full name, friendly name).
        /// </summary>
        public async Task<long> CountTableVerticesForCatalogAsync(
            IReadOnlyList<string>? repoKeys,
            string? search,
            IReadOnlyCollection<string> connectionIds)
        {
            var bindVars = BuildTableCatalogBindVars(repoKeys, search);
            bindVars["conns"] = connectionIds.ToList();
            const string query = @"
                LET allowed = (FOR d IN Database FILTER TO_STRING(d.connectionId) IN @conns
                                 FOR sc IN 1..1 OUTBOUND d HasSchema FOR tb IN 1..1 OUTBOUND sc HasTable RETURN tb._key)
                RETURN LENGTH(
                    FOR t IN Table
                        FILTER t._key IN allowed
                        FILTER (@hasKeys == false OR t._key IN @keys)
                        FILTER (@hasSearch == false OR (
                            (t.Name != null AND CONTAINS(LOWER(t.Name), @searchLower)) OR
                            (t.FullName != null AND CONTAINS(LOWER(t.FullName), @searchLower)) OR
                            (t.friendlyName != null AND CONTAINS(LOWER(t.friendlyName), @searchLower))
                        ))
                        RETURN 1
                )";
            var response = await _client.Cursor.PostCursorAsync<long>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });
            return response.Result?.FirstOrDefault() ?? 0;
        }

        /// <summary>
        /// Paged <c>Table</c> vertices: optional key filter, Arango-side search, sort by <c>createdDate</c> or <c>Name</c>.
        /// </summary>
        public async Task<List<TableVertex>> GetTableVerticesForCatalogAsync(
            int skip,
            int limit,
            IReadOnlyList<string>? repoKeys,
            string? search,
            string sortField,
            bool descending,
            IReadOnlyCollection<string> connectionIds)
        {
            var bindVars = BuildTableCatalogBindVars(repoKeys, search);
            bindVars["conns"] = connectionIds.ToList();
            bindVars["skip"] = skip;
            bindVars["limit"] = limit;

            var sort = sortField.Equals("name", StringComparison.OrdinalIgnoreCase)
                ? "t.Name"
                : "t.createdDate";
            var dir = descending ? "DESC" : "ASC";

            var query = $@"
                LET allowed = (FOR d IN Database FILTER TO_STRING(d.connectionId) IN @conns
                                 FOR sc IN 1..1 OUTBOUND d HasSchema FOR tb IN 1..1 OUTBOUND sc HasTable RETURN tb._key)
                FOR t IN Table
                    FILTER t._key IN allowed
                    FILTER (@hasKeys == false OR t._key IN @keys)
                    FILTER (@hasSearch == false OR (
                        (t.Name != null AND CONTAINS(LOWER(t.Name), @searchLower)) OR
                        (t.FullName != null AND CONTAINS(LOWER(t.FullName), @searchLower)) OR
                        (t.friendlyName != null AND CONTAINS(LOWER(t.friendlyName), @searchLower))
                    ))
                    SORT {sort} {dir}
                    LIMIT @skip, @limit
                    RETURN t";

            var response = await _client.Cursor.PostCursorAsync<TableVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });
            return response.Result?.ToList() ?? new List<TableVertex>();
        }

        private static Dictionary<string, object> BuildTableCatalogBindVars(IReadOnlyList<string>? repoKeys, string? search)
        {
            var keys = repoKeys?
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList() ?? new List<string>();

            var hasKeys = keys.Count > 0;
            var trimmed = search?.Trim();
            var hasSearch = !string.IsNullOrEmpty(trimmed);
            var searchLower = hasSearch ? trimmed!.ToLowerInvariant() : string.Empty;

            return new Dictionary<string, object>
            {
                ["hasKeys"] = hasKeys,
                ["keys"] = keys,
                ["hasSearch"] = hasSearch,
                ["searchLower"] = searchLower
            };
        }

        /// <summary>
        /// Removes all TableKpi documents linked from a table via HasKpi (edges + vertices).
        /// </summary>
        public async Task DeleteKpisForTableAsync(string tableId)
        {
            _logger.LogInformation("Deleting KPIs for table {TableId}", tableId);
            const string query = @"
                LET pairs = (
                  FOR e IN HasKpi
                    FILTER e._from == @tableId
                    LET kpi = DOCUMENT(e._to)
                    FILTER kpi != null
                    RETURN { edgeKey: e._key, kpiKey: kpi._key }
                )
                FOR edge IN pairs
                  REMOVE { _key: edge.edgeKey } IN HasKpi OPTIONS { ignoreErrors: true }
                FOR k IN pairs
                  REMOVE { _key: k.kpiKey } IN TableKpi OPTIONS { ignoreErrors: true }
            ";
            await _client.Cursor.PostCursorAsync<object>(new PostCursorBody
            {
                Query = query,
                BindVars = new Dictionary<string, object> { ["tableId"] = tableId }
            });
        }

        public async Task<TableVertex> GetTableByFullNameAsync(string fullName)
        {
            // 1. Sanitize the input to match how we now save data (No backticks, trimmed)
            var cleanName = fullName.Replace("`", "").Trim();

            // the same full name can exist more than once (a connection deleted and added again leaves its old graph):
            // the copy seen most recently by a catalog scan is the live one
            var result = await _client.Cursor.PostCursorAsync<TableVertex>(
                @"FOR t IN Table FILTER t.fullName == @fullName OR t.FullName == @fullName
                  SORT t.LastSeenAt DESC LIMIT 1 RETURN t",
                new Dictionary<string, object> { { "fullName", cleanName } });
            return result.Result.FirstOrDefault();
        }

        public async Task<TableWithColumnsDto> GetTableWithColumnsByFullNameAsync(string fullName)
        {
            var query = @"FOR t IN Table FILTER t.FullName == @fullName SORT t.LastSeenAt DESC LIMIT 1 LET columns = (FOR col IN 1..1 OUTBOUND t._id HasColumn RETURN col) RETURN { table: t, columns: columns }";
            var result = await _client.Cursor.PostCursorAsync<TableWithColumnsDto>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "fullName", fullName } } });
            return result.Result.FirstOrDefault();
        }

        public async Task<DatabaseVertex?> GetDatabaseByTableIdAsync(string tableId)
        {
            var query = @"FOR table IN Table FILTER table._id == @tableId FOR schema IN 1..1 INBOUND table._id HasTable FOR database IN 1..1 INBOUND schema._id HasSchema LIMIT 1 RETURN database";
            var cursor = await _client.Cursor.PostCursorAsync<DatabaseVertex>(new PostCursorBody
            { Query = query, BindVars = new Dictionary<string, object> { { "tableId", tableId } }, BatchSize = 1 });
            return cursor.Result?.FirstOrDefault();
        }

        public async Task<object?> GetVertexByIdAutoTypedAsync(string id)
        {
            foreach (var collection in new[] { "Table", "Schema", "Database" })
            {
                var fullId = $"{collection}/{id}";
                var query = $"FOR v IN {collection} FILTER v._id == @id LIMIT 1 RETURN v";
                var response = await _client.Cursor.PostCursorAsync<object>(
                    new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "id", fullId } } });
                var result = response.Result.FirstOrDefault();
                if (result != null)
                {
                    var json = JsonSerializer.Serialize(result);
                    return collection switch { "Table" => JsonSerializer.Deserialize<TableVertex>(json), "Schema" => JsonSerializer.Deserialize<SchemaVertex>(json), "Database" => JsonSerializer.Deserialize<DatabaseVertex>(json), _ => null };
                }
            }
            return null;
        }

        public async Task<IEnumerable<TableColumnsRawDto>> GetTablesWithColumnsByAnyIdAsync(string id)
        {
            foreach (var collection in new[] { "Database", "Schema", "Table" })
            {
                var fullId = $"{collection}/{id}";
                var query = collection switch
                {
                    "Database" => "FOR s IN 1..1 OUTBOUND @id HasSchema FOR t IN 1..1 OUTBOUND s._id HasTable LET c = (FOR col IN 1..1 OUTBOUND t._id HasColumn RETURN col.Name) RETURN { Name: t.Name, FullName: t.FullName, Columns: c }",
                    "Schema" => "FOR t IN 1..1 OUTBOUND @id HasTable LET c = (FOR col IN 1..1 OUTBOUND t._id HasColumn RETURN col.Name) RETURN { Name: t.Name, FullName: t.FullName, Columns: c }",
                    "Table" => "LET t = DOCUMENT(@id) LET c = (FOR col IN 1..1 OUTBOUND t._id HasColumn RETURN col.Name) RETURN { Name: t.Name, FullName: t.FullName, Columns: c }",
                    _ => null
                };
                if (query == null) continue;
                var response = await _client.Cursor.PostCursorAsync<TableColumnsRawDto>(
                    new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "id", fullId } } });
                if (response.Result?.Any() == true) return response.Result;
            }
            return new List<TableColumnsRawDto>();
        }

        public async Task<IEnumerable<TableColumnsRawDto>> GetTablesWithColumnsByAnyIdAsync(string id, string collectionName)
        {
            var upperCaseColName = char.ToUpper(collectionName[0]) + collectionName.Substring(1);
            var fullId = $"{upperCaseColName}/{id}";
            var query = upperCaseColName switch
            {
                "Database" => "FOR s IN 1..1 OUTBOUND @id HasSchema FOR t IN 1..1 OUTBOUND s._id HasTable LET c = (FOR col IN 1..1 OUTBOUND t._id HasColumn RETURN { Name: col.Name, DataType: col.DataType }) RETURN { Name: t.Name, FullName: t.FullName, Columns: c }",
                "Schema" => "FOR t IN 1..1 OUTBOUND @id HasTable LET c = (FOR col IN 1..1 OUTBOUND t._id HasColumn RETURN { Name: col.Name, DataType: col.DataType }) RETURN { Name: t.Name, FullName: t.FullName, Columns: c }",
                "Table" => "LET t = DOCUMENT(@id) LET c = (FOR col IN 1..1 OUTBOUND @id HasColumn RETURN { Name: col.Name, DataType: col.DataType }) RETURN { Name: t.Name, FullName: t.FullName, Columns: c }",
                _ => null
            };
            var response = await _client.Cursor.PostCursorAsync<TableColumnsRawDto>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "id", fullId } } });
            return response.Result;
        }

        /// <summary>The tables of the same database as a table (every schema), for Explorer lookups: id, name, full name.</summary>
        public async Task<List<SiblingTableDto>> GetSiblingTablesAsync(string tableKey, int limit = 1000)
        {
            const string query = @"LET t = DOCUMENT(CONCAT('Table/', @key))
                FOR s IN 1..1 INBOUND t._id HasTable
                FOR d IN 1..1 INBOUND s._id HasSchema
                FOR s2 IN 1..1 OUTBOUND d._id HasSchema
                FOR x IN 1..1 OUTBOUND s2._id HasTable
                LIMIT @limit
                SORT x.lastSeenAt DESC
                RETURN { Id: x._key, Name: x.name, FullName: x.fullName, Schema: x.schemaName }";
            var response = await _client.Cursor.PostCursorAsync<SiblingTableDto>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "key", tableKey }, { "limit", limit } } });
            return response.Result.ToList();
        }

        public async Task<IEnumerable<KPIVertex>> GetKpisByConnectionIdAsync(string connectionId)
        {
            var query = @"LET db = FIRST(FOR d IN Database FILTER d.ConnectionId == @connectionId RETURN d) FOR s IN 1..1 OUTBOUND db._id HasSchema FOR t IN 1..1 OUTBOUND s._id HasTable FOR kpi IN 1..1 OUTBOUND t._id HasKpi RETURN kpi";
            var response = await _client.Cursor.PostCursorAsync<KPIVertex>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "connectionId", connectionId } } });
            return response.Result;
        }

        /// <summary>
        /// Returns every <c>TableKpi</c> whose <c>tableId</c> matches this table (same filter shape as
        /// <see cref="GetTopKpisForTableAsync"/> but without tested/valid/score filters and no graph traversal).
        /// </summary>
        /// <param name="tableId">Table document <c>_key</c> or full id <c>Table/{key}</c>.</param>
        /// <summary>Saved KPIs for several tables in one round trip (dashboard business context).</summary>
        public async Task<List<KPIVertex>> GetKpisForTablesAsync(IEnumerable<string> tableIds)
        {
            var keys = tableIds?
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Contains('/', StringComparison.Ordinal) ? t.Split('/').Last() : t)
                .Distinct()
                .ToList() ?? new List<string>();
            if (keys.Count == 0) return new List<KPIVertex>();
            var query = @"FOR kpi IN TableKpi
                          FILTER kpi.tableId IN @keys OR kpi.TableId IN @keys
                          RETURN kpi";
            var response = await _client.Cursor.PostCursorAsync<KPIVertex>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["keys"] = keys } });
            return response.Result?.ToList() ?? new List<KPIVertex>();
        }

        public async Task<IReadOnlyList<KPIVertex>> GetAllKpisForTableAsync(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId))
                throw new ArgumentException("Table id is required.", nameof(tableId));

            var tableKey = tableId.Contains('/', StringComparison.Ordinal)
                ? tableId.Split('/').Last()
                : tableId;

            var query = @"FOR kpi IN TableKpi
                          FILTER kpi.tableId == @tableKey OR kpi.TableId == @tableKey
                          RETURN kpi";
            var response = await _client.Cursor.PostCursorAsync<KPIVertex>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["tableKey"] = tableKey } });
            return response.Result?.ToList() ?? new List<KPIVertex>();
        }

        public async Task<IEnumerable<KPIVertex>> GetTopKpisForTableAsync(string tableId, int count = 5)
        {
            var query = @"FOR kpi IN TableKpi
                          FILTER (kpi.tableId == @tableId OR kpi.TableId == @tableId)
                            AND (kpi.isTested == true OR kpi.IsTested == true)
                            AND (kpi.isValid == true OR kpi.IsValid == true)
                          LET effectiveScore = kpi.score != null ? kpi.score : kpi.Score
                          SORT effectiveScore DESC
                          LIMIT @count
                          RETURN kpi";
            var result = await _client.Cursor.PostCursorAsync<KPIVertex>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "tableId", tableId }, { "count", count } } });
            return result.Result;
        }

        public async Task<IEnumerable<KPIVertex>> GetTopKpisByAnyIdAsync(string id,string collectionName,int count = 5)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("Id cannot be null or empty.", nameof(id));

            if (string.IsNullOrWhiteSpace(collectionName))
                throw new ArgumentException("Collection name cannot be null or empty.", nameof(collectionName));

            if (count <= 0)
                count = 5;

            // Normalize collection name (Database, Schema, Table)
            var upperCaseColName =
                char.ToUpper(collectionName[0]) + collectionName.Substring(1);

            var fullId = $"{upperCaseColName}/{id}";

            var query = upperCaseColName switch
            {
                "Database" =>
                        @"FOR s IN 1..1 OUTBOUND @id HasSchema
                          FOR t IN 1..1 OUTBOUND s._id HasTable
                          FOR kpi IN TableKpi
                          FILTER (kpi.tableId == t._key OR kpi.TableId == t._key)
                            AND (kpi.isTested == true OR kpi.IsTested == true)
                            AND (kpi.isValid == true OR kpi.IsValid == true)
                          LET effectiveScore = kpi.score != null ? kpi.score : kpi.Score
                          SORT effectiveScore DESC
                          LIMIT @count
                          RETURN kpi",

                         "Schema" =>
                                @"FOR t IN 1..1 OUTBOUND @id HasTable
                          FOR kpi IN TableKpi
                          FILTER (kpi.tableId == t._key OR kpi.TableId == t._key)
                            AND (kpi.isTested == true OR kpi.IsTested == true)
                            AND (kpi.isValid == true OR kpi.IsValid == true)
                          LET effectiveScore = kpi.score != null ? kpi.score : kpi.Score
                          SORT effectiveScore DESC
                          LIMIT @count
                          RETURN kpi",

                         "Table" =>
                                @"FOR kpi IN TableKpi
                          FILTER (kpi.tableId == @tableKey OR kpi.TableId == @tableKey)
                            AND (kpi.isTested == true OR kpi.IsTested == true)
                            AND (kpi.isValid == true OR kpi.IsValid == true)
                          LET effectiveScore = kpi.score != null ? kpi.score : kpi.Score
                          SORT effectiveScore DESC
                          LIMIT @count
                          RETURN kpi",

                _ => throw new ArgumentException(
                        $"Unsupported collection: {collectionName}",
                        nameof(collectionName))
            };

            var bindVars = new Dictionary<string, object>
            {
                { "count", count }
            };

            if (upperCaseColName == "Table")
                bindVars.Add("tableKey", id);
            else
                bindVars.Add("id", fullId);

            var result = await _client.Cursor.PostCursorAsync<KPIVertex>(
                new PostCursorBody
                {
                    Query = query,
                    BindVars = bindVars
                });

            return result?.Result ?? Enumerable.Empty<KPIVertex>();
        }

        public async Task<IEnumerable<KPIVertex>> GetAllUntestedKpisAsync()
        {
            var traversal = new GraphTraversal<KPIVertex>
            {
                GraphName = "MetadataGraph",
                ReturnExpression = "kpi",
                VertexFilter = "(kpi.isTested == false OR kpi.IsTested == false)",
                CollectionName = "TableKpi"
            };
            return await TraverseGraphAsync(traversal);
        }

        /// <summary>
        /// KPIs that the validation background job has already processed (<c>isTested</c>) but marked invalid (<c>isValid == false</c>).
        /// </summary>
        public async Task<IEnumerable<KPIVertex>> GetValidationFailedKpisAsync()
        {
            var traversal = new GraphTraversal<KPIVertex>
            {
                GraphName = "MetadataGraph",
                ReturnExpression = "kpi",
                VertexFilter =
                    "(kpi.isTested == true OR kpi.IsTested == true) AND (kpi.isValid == false OR kpi.IsValid == false)",
                CollectionName = "TableKpi"
            };
            return await TraverseGraphAsync(traversal);
        }

        /// <summary>
        /// Valid KPIs not yet query-tested (original query-tester selection).
        /// </summary>
        public async Task<IEnumerable<KPIVertex>> GetAllValidUnqueryTestedKpisAsync()
        {
            var traversal = new GraphTraversal<KPIVertex>
            {
                GraphName = "MetadataGraph",
                ReturnExpression = "kpi",
                VertexFilter =
                    "(kpi.isValid == true OR kpi.IsValid == true) AND (kpi.queryTested == false OR kpi.QueryTested == false)",
                CollectionName = "TableKpi"
            };
            return await TraverseGraphAsync(traversal);
        }

        public async Task<IEnumerable<ProfilingTaskVertex>> GetPendingProfilingTasksAsync()
        {
            var traversal = new GraphTraversal<ProfilingTaskVertex>
            {
                GraphName = "MetadataGraph",
                ReturnExpression = "task",
                VertexFilter = "task.status == 'Pending'",
                CollectionName = "ProfilingTask"
            };
            return await TraverseGraphAsync(traversal);
        }

        public async Task<string> FindColumnIdByNameAsync(string tableId, string columnName)
        {
            var traversal = new GraphTraversal<string>
            {
                StartVertexId = tableId,
                GraphName = "MetadataGraph",
                Direction = "OUTBOUND",
                EdgeCollections = new[] { "HasColumn" },
                VertexFilter = @"
                    (HAS(v, 'name') AND v.name == @columnName) OR
                    (HAS(v, 'Name') AND v.Name == @columnName)
                ",
                Limit = 1,
                ReturnExpression = "v._id",
                BindVars = new Dictionary<string, object>
                {
                    { "columnName", columnName }
                }
            };
            return (await TraverseGraphAsync(traversal)).FirstOrDefault();
        }

        public async Task<TableWithColumnsDto?> GetTableWithColumnsByIdAsync(string tableId)
        {
            var query = @"LET table = DOCUMENT(@tableId) LET columns = (FOR col IN 1..1 OUTBOUND @tableId HasColumn RETURN col) RETURN { Table: table, Columns: columns }";
            var response = await _client.Cursor.PostCursorAsync<TableWithColumnsDto>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["tableId"] = tableId } });
            return response.Result.FirstOrDefault();
        }

        public async Task<IEnumerable<TableEmbeddingDto>> GetTablesWithFullContextByAnyIdAsync(string id, string collectionName)
        {
            var upperCaseColName = char.ToUpper(collectionName[0]) + collectionName.Substring(1);
            var fullId = $"{upperCaseColName}/{id}";
            var query = upperCaseColName switch
            {
                "Database" => "FOR s IN 1..1 OUTBOUND @id HasSchema FOR t IN 1..1 OUTBOUND s._id HasTable LET stats = FIRST(FOR st IN 1..1 OUTBOUND t._id HasStats RETURN st) LET cwp = (FOR col IN 1..1 OUTBOUND t._id HasColumn LET lp = FIRST(FOR ps IN 1..1 INBOUND col._id PROFILE_OF SORT ps.ProfiledAt DESC LIMIT 1 RETURN ps) RETURN { column: col, profile: lp }) RETURN { TableVertex: t, TableStatsVertex: stats, ColumnsWithProfiles: cwp }",
                "Schema" => "FOR t IN 1..1 OUTBOUND @id HasTable LET stats = FIRST(FOR st IN 1..1 OUTBOUND t._id HasStats RETURN st) LET cwp = (FOR col IN 1..1 OUTBOUND t._id HasColumn LET lp = FIRST(FOR ps IN 1..1 INBOUND col._id PROFILE_OF SORT ps.ProfiledAt DESC LIMIT 1 RETURN ps) RETURN { column: col, profile: lp }) RETURN { TableVertex: t, TableStatsVertex: stats, ColumnsWithProfiles: cwp }",
                "Table" => "LET t = DOCUMENT(@id) RETURN { TableVertex: t, TableStatsVertex: FIRST(FOR s IN 1..1 OUTBOUND t._id HasStats RETURN s), ColumnsWithProfiles: (FOR col IN 1..1 OUTBOUND t._id HasColumn LET lp = FIRST(FOR ps IN 1..1 INBOUND col._id PROFILE_OF SORT ps.ProfiledAt DESC LIMIT 1 RETURN ps) RETURN { column: col, profile: lp }) }",
                _ => throw new NotSupportedException($"The collection name '{collectionName}' is not supported.")
            };
            var response = await _client.Cursor.PostCursorAsync<TableEmbeddingDto>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { { "id", fullId } } });
            return response.Result;
        }

        public async Task<bool> TableHasRulesAsync(string tableId)
        {
            var query = "FOR c IN 1..1 OUTBOUND @tableId HasColumn FOR r IN 1..1 INBOUND c._id APPLIES_TO FILTER IS_SAME_COLLECTION('DQRule', r) LIMIT 1 RETURN true";
            var response = await _client.Cursor.PostCursorAsync<bool>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["tableId"] = tableId } });
            return response.Result.Any();
        }

        public async Task<UnifiedTable> GetUnifiedTableByIdAsync(string tableId)
        {
            var query = @"LET table = DOCUMENT(@tableId) FILTER table != null LET columns = (FOR c IN 1..1 OUTBOUND table._id HasColumn RETURN c) RETURN { Table: table, Columns: columns }";
            var response = await _client.Cursor.PostCursorAsync<TableWithColumnsGraphResult>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["tableId"] = tableId } });
            var graphResult = response.Result.FirstOrDefault();
            if (graphResult?.Table == null) return null;
            var unifiedTable = new UnifiedTable
            {
                Name = graphResult.Table.Name,
                Schema = graphResult.Table.SchemaName,
                Database = graphResult.Table.DataBaseName
            };
            foreach (var colVertex in graphResult.Columns)
            {
                unifiedTable.Columns.Add(new UnifiedColumn
                {
                    Name = colVertex.Name,
                    DataType = colVertex.DataType,
                    IsNullable = bool.TryParse(colVertex.IsNullable, out var isNullable) ? isNullable : (bool?)null,
                    IsPrimaryKey = colVertex.IsPrimaryKey,
                    IsForeignKey = colVertex.IsForeignKey,
                    Description = colVertex.Description,
                    BusinessRole = colVertex.BusinessRole,
                    BusinessMeaning = colVertex.BusinessMeaning,
                    Sensitivity = colVertex.Sensitivity
                });
            }
            return unifiedTable;
        }

        public async Task<List<DQRuleVertex>> GetRulesForColumnAsync(string columnId)
        {
            var traversal = new GraphTraversal<DQRuleVertex>
            {
                StartVertexId = columnId,
                GraphName = "MetadataGraph",
                Direction = "INBOUND",
                EdgeCollections = new[] { "APPLIES_TO" },
                VertexFilter = "IS_SAME_COLLECTION('DQRule', v)"
            };
            return (await TraverseGraphAsync(traversal)).ToList();
        }

        /// <summary>
        /// Rules that belong to a quality profile (PART_OF_PROFILE from the profile root) and apply to the column.
        /// Resolves the profile root: if <paramref name="qualityProfileRunId"/> is a child execution run, follows RESULT_OF to the parent profile.
        /// Returns an empty list when no PART_OF_PROFILE rules exist (caller may fall back to <see cref="GetRulesForColumnAsync"/>).
        /// </summary>
        public async Task<List<DQRuleVertex>> GetRulesForColumnForProfileAsync(string columnId, string qualityProfileRunId)
        {
            var query = @"
                LET run = DOCUMENT(@runId)
                FILTER run != null
                LET parent = FIRST(FOR p IN 1 OUTBOUND run._id RESULT_OF RETURN p)
                LET profileRoot = parent != null ? parent : run
                FOR rule IN 1 OUTBOUND profileRoot._id PART_OF_PROFILE
                    FILTER IS_SAME_COLLECTION('DQRule', rule)
                    LET col = FIRST(FOR c IN 1 OUTBOUND rule._id APPLIES_TO FILTER IS_SAME_COLLECTION('Column', c) RETURN c)
                    FILTER col != null AND col._id == @columnId
                    RETURN rule";

            var bindVars = new Dictionary<string, object>
            {
                ["runId"] = qualityProfileRunId.Contains("/") ? qualityProfileRunId : $"QualityProfileRun/{qualityProfileRunId}",
                ["columnId"] = columnId
            };

            var response = await _client.Cursor.PostCursorAsync<DQRuleVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<DQRuleVertex>();
        }

        public async Task<GlossaryVertex> FindGlossaryForTableAsync(string tableId)
        {
            var traversal = new GraphTraversal<GlossaryVertex>
            {
                StartVertexId = tableId,
                GraphName = "MetadataGraph",
                Direction = "OUTBOUND",
                EdgeCollections = new[] { "DESCRIBED_BY" },
                VertexFilter = "IS_SAME_COLLECTION('Glossary', v)",
                Limit = 1
            };
            return (await TraverseGraphAsync(traversal)).FirstOrDefault();
        }

        public async Task<UnifiedAssetData> GetUnifiedAssetDataForGlossaryAsync(string tableId)
        {
            var query = @"LET table = DOCUMENT(@tableId) FILTER table != null LET stats = FIRST(FOR s IN 1..1 OUTBOUND table._id HasStats RETURN s) LET cwp = (FOR col IN 1..1 OUTBOUND table._id HasColumn LET lp = FIRST(FOR p IN 1..1 INBOUND col._id PROFILE_OF SORT p.ProfiledAt DESC LIMIT 1 RETURN p) RETURN { column: col, latestProfile: lp }) RETURN { table: table, stats: stats, columns: cwp }";
            var response = await _client.Cursor.PostCursorAsync<UnifiedAssetData>(
                new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["tableId"] = tableId } });
            return response.Result.FirstOrDefault();
        }



        public async Task<List<TableWithColumnsDto>> GetTablesWithSemanticFlagAsync()
        {
            // This query fetches tables where HasSemantic is true, 
            // and joins their columns immediately to avoid N+1 queries later.
            var query = @"
                        FOR t IN Table 
                            FILTER t.HasSemantic == true
                            LET columns = (FOR c IN 1..1 OUTBOUND t._id HasColumn RETURN c)
                            RETURN {
                                Table: t,
                                Columns: columns
                            }";

            var response = await _client.Cursor.PostCursorAsync<TableWithColumnsDto>(new PostCursorBody
            {
                Query = query
            });

            return response.Result.ToList();
        }

        // Add these methods to ArangoGraphService.cs

        /// <summary>
        /// Fetches the list of summary-level profile runs for a specific table.
        /// </summary>
        public async Task<IEnumerable<QualityProfileRunVertex>> GetProfileRunsForTableAsync(string tableId)
        {
            // The query is updated to filter directly on the 'TargetTableId' property
            // of the documents in the 'QualityProfileRun' vertex collection.
            var query = @"
                            FOR run IN QualityProfileRun
                                FILTER run.targetTableId == @tableId
                                SORT run.createdAt DESC
                                RETURN run";

            var response = await _client.Cursor.PostCursorAsync<QualityProfileRunVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = new Dictionary<string, object> { ["tableId"] = tableId }
            });

            return response.Result;
        }


        public async Task<ArangoQualityProfileRunDto?> GetFullProfileRunAsync(string profileRunId)
        {
            // This revised query starts the rule traversal directly from the execution run,
            // removing the fragile dependency on the RESULT_OF edge.
            var query = @"
                    LET executionRun = DOCUMENT(@profileRunId)
                    FILTER executionRun != null

                    // 1. From the execution run, find all the rules that are part of it.
                    // This assumes the 'PART_OF_PROFILE' edge originates from the run document itself.
                    LET rules = (
                        FOR rule IN 1..1 OUTBOUND executionRun._id PART_OF_PROFILE
                            LET columns = (
                                FOR col IN 1..1 OUTBOUND rule._id APPLIES_TO
                                    FILTER IS_SAME_COLLECTION('Column', col)
                
                                    // 2. Find the snapshot for the column created during this specific execution.
                                    // Note: This time-based filter is strict. If profiling and execution are decoupled,
                                    // you may need a more explicit link between a run and a snapshot.
                                    LET snapshot = FIRST(
                                        FOR snap IN 1..1 INBOUND col._id PROFILE_OF
                                            FILTER ABS(DATE_DIFF(snap.ProfiledAt, executionRun.CreatedAt, 's')) < 600
                                            SORT snap.ProfiledAt DESC
                                            RETURN snap
                                    )
                                    RETURN {
                                        id: col._id,
                                        name: col.Name, // Ensure property names match your C# DTOs
                                        dataType: col.DataType,
                                        snapshot: snapshot
                                    }
                            )
                            RETURN {
                                key: rule._key,
                                id: rule.RuleDefinitionId,
                                name: rule.Description, // Or rule.Name depending on your vertex property
                                description: rule.Description,
                                columns: columns
                            }
                    )

                    // 3. The table is linked directly to the execution run
                    LET table = DOCUMENT(executionRun.TargetTableId) // Using TargetTableId from your schema

                    RETURN {
                        profileRun: executionRun,
                        rules: rules,
                        table: table
                    }";

            var bindVars = new Dictionary<string, object>
            {
                ["profileRunId"] = profileRunId
            };

            var response = await _client.Cursor.PostCursorAsync<ArangoQualityProfileRunDto>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result.FirstOrDefault();
        }

        public async Task<DQExecutionVertex?> GetExecutionByRuleAndSnapshotAsync(string ruleId, string snapshotId)
        {
            // This query finds the Execution vertex that links to both the specific Rule and the specific Snapshot
            var query = @"
        FOR exec IN DQExecution
            FILTER (FOR rule IN 1..1 OUTBOUND exec._id EXECUTION_OF FILTER rule._id == @ruleId RETURN 1)
            FILTER (FOR snap IN 1..1 OUTBOUND exec._id BASED_ON FILTER snap._id == @snapshotId RETURN 1)
            LIMIT 1
            RETURN exec";

            var bindVars = new Dictionary<string, object>
            {
                { "ruleId", ruleId },
                { "snapshotId", snapshotId }
            };

            var response = await _client.Cursor.PostCursorAsync<DQExecutionVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result.FirstOrDefault();
        }



        /// <summary>
        /// Retrieves all DQViolation vertices for a specific column that were detected within a given time window.
        /// This method works by traversing the graph backwards from a Column, through its Snapshot and Execution, 
        /// to find any Violation vertices created as part of a specific run.
        /// </summary>
        /// <param name="columnId">The full ID of the column (e.g., "Column/12345").</param>
        /// <param name="runTimestamp">The UTC timestamp of the profile run execution.</param>
        /// <param name="window">The time window (e.g., 10 minutes) around the timestamp to search within.</param>
        /// <returns>A list of violation vertices found for that column in that time frame.</returns>
        public async Task<List<DQViolationVertex>> GetViolationsForColumnByTimeAsync(string columnId, DateTime runTimestamp, TimeSpan window)
        {
            // 1. Calculate the start and end timestamps for the query window.
            // ArangoDB's C# driver will correctly serialize these DateTime objects into ISO 8601 strings.
            var startTime = runTimestamp.Subtract(window);
            var endTime = runTimestamp.Add(window);

            // 2. Define the AQL query.
            // This query traverses the graph from the specified column to find linked violations
            // and then filters them by the time they were detected.
            var query = @"
                        /*
                         * This query finds violations for a specific column that occurred within a given time window.
                         * It starts at the @columnId and traverses the graph INBOUND (backwards) following the
                         * data creation path: Violation -> Execution -> Snapshot -> Column.
                         */
                        FOR violation IN 2..4 INBOUND @columnId GRAPH 'MetadataGraph'
                          // Option 1 (Recommended): Filter to ensure we only process vertices from the DQViolation collection.
                          FILTER IS_SAME_COLLECTION(violation, 'DQViolation')

                          // Option 2 (Alternative): If you have a 'type' field, you could use:
                          // FILTER violation.type == 'DQViolation'

                          // Filter the found violations to only include those detected within our specific time window.
                          FILTER violation.DetectedAt >= @startTime AND violation.DetectedAt <= @endTime
          
                          // Return the full violation document.
                          RETURN violation
                    ";

            // 3. Set up the bind parameters for the AQL query to prevent injection and handle types correctly.
            var bindVars = new Dictionary<string, object>
            {
                { "columnId", columnId },
                { "startTime", startTime },
                { "endTime", endTime }
            };

            try
            {
                _logger.LogInformation("Executing GetViolationsForColumnByTimeAsync for column {ColumnId}", columnId);

                // 4. Execute the query against the ArangoDB database.
                // The driver will deserialize the JSON results directly into a list of DQViolationVertex objects.
                var response = await _client.Cursor.PostCursorAsync<DQViolationVertex>(query, bindVars);

                // 5. Return the list of results.
                return response.Result.ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to execute AQL query to get violations for column {ColumnId}", columnId);
                // In case of an error, return an empty list to prevent the calling service from crashing.
                return new List<DQViolationVertex>();
            }
        }

        /// <summary>
        /// Fetches all the detailed components needed to build a full QualityProfile API model.
        /// </summary>
        //public async Task<QualityProfile> GetFullProfileDetailsAsync(string qualityId)
        //{
        //    // This single, powerful query rehydrates the entire object from the graph.
        //    var query = @"
        //LET profileRun = DOCUMENT(@qualityId)
        //FILTER profileRun != null

        //LET table = FIRST(
        //    FOR t IN 1..1 INBOUND profileRun._id HAS_PROFILE_RUN
        //        RETURN t
        //)

        //LET columnsWithRulesAndExecutions = (
        //    FOR col IN 1..1 OUTBOUND table._id HasColumn
        //        LET rules = (
        //            FOR rule IN 1..1 INBOUND col._id APPLIES_TO
        //                LET execution = FIRST(
        //                    FOR exec IN 1..1 INBOUND rule._id EXECUTION_OF
        //                        // This assumes a direct link or a shared run ID. Let's use the snapshot's profile time.
        //                        LET snapshot = FIRST(FOR s IN 1..1 OUTBOUND exec._id BASED_ON RETURN s)
        //                        // A robust way is to link executions to the QualityProfileRun vertex.
        //                        // For now, we find executions close in time to the run.
        //                        FILTER ABS(DATE_DIFF(snapshot.profiledAt, profileRun.createdAt, 's')) < 600
        //                        RETURN exec
        //                )
        //                FILTER execution != null
        //                RETURN {
        //                    // Assembling the QualityRule portion of the API model
        //                    id: rule._key,
        //                    label: rule.name,
        //                    note: rule.description,
        //                    color: 'primary',
        //                    conditions: [], // This would require parsing ParametersJson and is complex here
        //                    // You would map execution status to condition results in the service layer
        //                    _execution: execution 
        //                }
        //        )
        //        LET latestSnapshot = FIRST(
        //            FOR s IN 1..1 INBOUND col._id PROFILE_OF
        //                FILTER ABS(DATE_DIFF(s.profiledAt, profileRun.createdAt, 's')) < 600
        //                LIMIT 1
        //                RETURN s
        //        )
        //        RETURN {
        //            // Assembling the 'Definition' portion of the API model
        //            id: col._id,
        //            type: col.dataType,
        //            name: col.name,
        //            note: col.description,
        //            ordinal: col.ordinalPosition,
        //            classification: { 
        //                semantic: { key: col.businessRole, label: col.businessRole },
        //                attribute: { key: '', label: '' }
        //            },
        //            score: 5, // Placeholder for score calculation
        //            rules: rules,
        //            _snapshot: latestSnapshot
        //        }
        //)

        //RETURN {
        //    // Assembling the top-level QualityProfile API model
        //    id: profileRun._key,
        //    name: profileRun.name,
        //    created: profileRun.createdAt,
        //    owner: null, // Owner info would need another graph traversal
        //    repository: {
        //        id: table._key,
        //        name: table.name,
        //        type: 'table',
        //        path: table.fullName,
        //        figure: { label: 'rows', value: table.rowCount },
        //        platform: null // Platform info needs to be joined
        //    },
        //    aggregated: {
        //        passed: profileRun.passedCount,
        //        failed: profileRun.failedCount,
        //        warning: profileRun.warningCount,
        //        suspicious: 0
        //    },
        //    checks: columnsWithRulesAndExecutions
        //}";

        //    var response = await _client.Cursor.PostCursorAsync<QualityProfile>(new PostCursorBody
        //    {
        //        Query = query,
        //        BindVars = new Dictionary<string, object> { ["qualityId"] = qualityId }
        //    });
        //    return response.Result.FirstOrDefault();
        //}

        /// <summary>
        /// Retrieves the full hierarchy (Database, Schema, and Table) for a given table ID.
        /// </summary>
        /// <param name="tableId">The full _id of the table vertex (e.g., 'Table/12345').</param>
        /// <returns>A DTO containing the table, its parent schema, and its parent database.</returns>
        public async Task<TableHierarchyDto> GetTableHierarchyByIdAsync(string tableId)
        {
            var query = @"
                LET table = DOCUMENT(@tableId)
                FILTER table != null
                LET schema = FIRST(
                    FOR s IN 1..1 INBOUND table._id HasTable
                        RETURN s
                )
                LET database = FIRST(
                    FOR d IN 1..1 INBOUND schema._id HasSchema
                        RETURN d
                )
                RETURN {
                    Table: table,
                    Schema: schema,
                    Database: database
                }";

            var response = await _client.Cursor.PostCursorAsync<TableHierarchyDto>(new PostCursorBody
            {
                Query = query,
                BindVars = new Dictionary<string, object> { ["tableId"] = tableId }
            });

            return response.Result.FirstOrDefault();
        }

        public enum TraversalDirection
        {
            Inbound,
            Outbound,
            Any
        }

        /// <summary>
        /// Performs a deep graph traversal to find all upstream or downstream lineage entities up to a specified depth.
        /// This method is optimized for lineage queries and correctly handles polymorphic vertex types.
        /// </summary>
        /// <param name="startNodeId">The full ID of the starting vertex (e.g., "Table/12345").</param>
        /// <param name="direction">The direction to traverse (Inbound for sources, Outbound for targets).</param>
        /// <param name="depth">The maximum depth of the traversal (e.g., 5 levels deep).</param>
        /// <returns>A list of unique repository entities found during the traversal.</returns>
        public async Task<IEnumerable<RepositoryBase>> TraverseDeepLineageAsync(string startNodeId, TraversalDirection direction, int depth)
        {
            // --- FIX: Replaced the generic GRAPH 'MetadataGraph' traversal ---
            // with a specific traversal over the 'HasLineage' edge collection.
            // This is more direct, efficient, and correctly targets only the lineage data.
            // Please verify 'HasLineage' is the exact name of your edge collection for lineage.
            var aql = $@"
                FOR vertex IN 1..@depth {direction.ToString().ToUpperInvariant()} @startNode
                HasLineage
                OPTIONS {{ uniqueVertices: 'global', bfs: true }}
                RETURN vertex";

            var bindVars = new Dictionary<string, object>
            {
                { "startNode", startNodeId },
                { "depth", depth }
            };

            var response = await _client.Cursor.PostCursorAsync<JsonDocument>(new PostCursorBody
            {
                Query = aql,
                BindVars = bindVars
            });

            if (response.Result == null || !response.Result.Any())
            {
                return Enumerable.Empty<RepositoryBase>();
            }

            var jsonArrayString = $"[{string.Join(",", response.Result.Select(doc => doc.RootElement.GetRawText()))}]";

            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                Converters = { new RepositoryBaseConverter() }
            };

            var repositories = JsonSerializer.Deserialize<List<RepositoryBase>>(jsonArrayString, options);

            return repositories ?? Enumerable.Empty<RepositoryBase>();
        }




        /// <summary>
        /// Deletes all DQRule vertices and their corresponding APPLIES_TO edges for a specific column.
        /// This is used for a 'delete and replace' update strategy.
        /// </summary>
        /// <param name="columnId">The full ID of the column (e.g., "Column/12345").</param>
        /// <summary>Removes one DQ rule and its APPLIES_TO edges (its past executions keep their own records).</summary>
        public async Task DeleteRuleAsync(string ruleId)
        {
            // the rule, its column link and its profile link (each in its own subquery so an empty one doesn't skip the rest)
            var query = @"
                LET a = (FOR e IN APPLIES_TO FILTER e._from == @ruleId REMOVE e IN APPLIES_TO OPTIONS { ignoreErrors: true })
                LET b = (FOR e IN PART_OF_PROFILE FILTER e._to == @ruleId REMOVE e IN PART_OF_PROFILE OPTIONS { ignoreErrors: true })
                REMOVE PARSE_IDENTIFIER(@ruleId).key IN DQRule OPTIONS { ignoreErrors: true }";
            await _client.Cursor.PostCursorAsync<object>(new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["ruleId"] = ruleId } });
        }

        public async Task DeleteRulesForColumnAsync(string columnId)
        {
            _logger.LogInformation("Deleting all existing DQ rules for column: {ColumnId}", columnId);

            // This AQL query collects all DQRule and APPLIES_TO edge keys associated with the column,
            // then deletes them safely. It avoids the 'collection or array expected' error
            // by using LET arrays instead of invalid COLLECT usage.
            var query = @"
                            LET ruleKeys = UNIQUE(
                                FOR rule, edge IN 1..1 INBOUND @columnId APPLIES_TO
                                    FILTER IS_SAME_COLLECTION('DQRule', rule)
                                    RETURN rule._key
                            )

                            LET edgeKeys = UNIQUE(
                                FOR rule, edge IN 1..1 INBOUND @columnId APPLIES_TO
                                    FILTER IS_SAME_COLLECTION('DQRule', rule)
                                    RETURN edge._key
                            )

                            FOR rKey IN ruleKeys
                                REMOVE { _key: rKey } IN DQRule OPTIONS { ignoreErrors: true }

                            FOR eKey IN edgeKeys
                                REMOVE { _key: eKey } IN APPLIES_TO OPTIONS { ignoreErrors: true }
                        ";

            try
            {
                await _client.Cursor.PostCursorAsync<object>(new PostCursorBody
                {
                    Query = query,
                    BindVars = new Dictionary<string, object>
                    {
                        ["columnId"] = columnId
                    }
                });

                _logger.LogInformation("Successfully deleted DQ rules and edges for column: {ColumnId}", columnId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete rules for column: {ColumnId}", columnId);
                throw;
            }
        }

        /// <summary>
        /// Retrieves all data quality rules linked to a specific owner entity (e.g., a Table or Column).
        /// </summary>
        /// <param name="ownerId">The full _id of the entity that owns the rules.</param>
        /// <returns>A collection of data quality rule vertices.</returns>
        public async Task<IEnumerable<DQRuleVertex>> GetRulesForOwnerAsync(string ownerId)
        {
            var traversal = new GraphTraversal<DQRuleVertex>
            {
                StartVertexId = ownerId,
                GraphName = "MetadataGraph",
                Direction = "INBOUND",
                EdgeCollections = new[] { "APPLIES_TO" },
                VertexFilter = "IS_SAME_COLLECTION('DQRule', v)"
            };
            return await TraverseGraphAsync(traversal);
        }


        /// <summary>
        /// Retrieves all quality profiles that are marked as 'Active'.
        /// These are the profiles that the scheduler service will evaluate for creating new profiling tasks.
        /// </summary>
        /// <returns>A collection of active QualityProfileRunVertex instances.</returns>
        //public async Task<IEnumerable<QualityProfileRunVertex>> GetActiveQualityProfilesAsync()
        //{
        //    // The traversal object is used here to scan a vertex collection with a specific filter.
        //    // While not a traditional edge traversal, this pattern is consistent with
        //    // other data retrieval methods in the service.
        //    var traversal = new GraphTraversal<QualityProfileRunVertex>
        //    {
        //        // The graph context is still required for traversal/query operations.
        //        GraphName = "MetadataGraph",

        //        // We are starting our "traversal" (in this case, a filtered scan)
        //        // from the QualityProfileRun collection.
        //        CollectionName = "QualityProfileRun",

        //        // The AQL filter condition to apply to each vertex in the collection.
        //        // We use 'profile' as the iterator variable for clarity. This will find
        //        // all vertices where the 'Status' attribute is exactly 'Active'.
        //        //VertexFilter = "profile.Status == 'Active'",
        //        VertexFilter = "",

        //        // The expression defining what to return for each matched vertex.
        //        // In this case, we return the entire document, which will be deserialized
        //        // into a QualityProfileRunVertex object.
        //        ReturnExpression = "profile"
        //    };

        //    // Execute the query using the generic traversal helper method.
        //    return await TraverseGraphAsync(traversal);
        //}

        /// <summary>Open quality issues owned by a person (their Inbox).</summary>
        public async Task<List<DQViolationVertex>> GetOpenViolationsForOwnerAsync(long ownerId)
        {
            var query = @"
                FOR v IN DQViolation
                    FILTER (v.OwnerId == @owner OR v.ownerId == @owner) AND (v.Status == 'Open' OR v.status == 'Open')
                    SORT v.LastSeenAt DESC
                    LIMIT 100
                    RETURN v";
            var response = await _client.Cursor.PostCursorAsync<DQViolationVertex>(new PostCursorBody { Query = query, BindVars = new Dictionary<string, object> { ["owner"] = ownerId } });
            return response.Result?.ToList() ?? new();
        }

        private static bool _reportCollectionReady;

        /// <summary>Stores a quality report (creating the collection the first time).</summary>
        public async Task<string> SaveQualityReportAsync(QualityReportVertex report)
        {
            if (!_reportCollectionReady)
            {
                try { await _client.Collection.GetCollectionAsync("QualityReport"); }
                catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1203)
                {
                    await _client.Collection.PostCollectionAsync(new PostCollectionBody { Name = "QualityReport", Type = ArangoDBNetStandard.CollectionApi.Models.CollectionType.Document });
                }
                _reportCollectionReady = true;
            }
            return string.IsNullOrEmpty(report.Key) ? await CreateVertexAsync("QualityReport", report) : await UpdateVertexAsync("QualityReport", report.Key, report);
        }

        /// <summary>A report definition's reports, newest first.</summary>
        public async Task<List<QualityReportVertex>> GetQualityReportsAsync(string definitionKey, int limit = 60, DateTime? since = null)
        {
            var query = @"
                FOR r IN QualityReport
                    FILTER (r.definitionKey == @d OR r.DefinitionKey == @d)
                    FILTER @since == null OR (r.createdAt || r.CreatedAt) >= @since
                    SORT (r.createdAt || r.CreatedAt) DESC
                    LIMIT @n
                    RETURN r";
            try
            {
                var response = await _client.Cursor.PostCursorAsync<QualityReportVertex>(new PostCursorBody
                {
                    Query = query,
                    BindVars = new Dictionary<string, object> { ["d"] = definitionKey, ["n"] = limit, ["since"] = since?.ToString("o")! }
                });
                return response.Result?.ToList() ?? new();
            }
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1203) { return new(); }
        }

        /// <summary>Retention: drops histogram detail past its date and deletes reports past theirs. Returns (trimmed, deleted).</summary>
        public async Task<(int trimmed, int deleted)> ApplyQualityReportRetentionAsync(DateTime now)
        {
            try
            {
                var del = await _client.Cursor.PostCursorAsync<int>(new PostCursorBody
                {
                    Query = "FOR r IN QualityReport FILTER (r.expiresAt || r.ExpiresAt) < @now REMOVE r IN QualityReport COLLECT WITH COUNT INTO n RETURN n",
                    BindVars = new Dictionary<string, object> { ["now"] = now.ToString("o") }
                });
                var trim = await _client.Cursor.PostCursorAsync<int>(new PostCursorBody
                {
                    // works whichever casing the documents were stored in
                    Query = @"FOR r IN QualityReport FILTER (r.detailUntil || r.DetailUntil) < @now AND !(r.detailDropped || r.DetailDropped)
                              UPDATE r WITH (HAS(r, 'Columns')
                                  ? { DetailDropped: true, Columns: (FOR c IN r.Columns RETURN MERGE(c, { HistogramEdges: null, HistogramCounts: null })) }
                                  : { detailDropped: true, columns: (FOR c IN (r.columns || []) RETURN MERGE(c, { histogramEdges: null, histogramCounts: null })) }) IN QualityReport
                              COLLECT WITH COUNT INTO n RETURN n",
                    BindVars = new Dictionary<string, object> { ["now"] = now.ToString("o") }
                });
                return (trim.Result?.FirstOrDefault() ?? 0, del.Result?.FirstOrDefault() ?? 0);
            }
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1203) { return (0, 0); }
        }

        public async Task<IEnumerable<QualityProfileRunVertex>> GetActiveQualityProfilesAsync()
        {
            var traversal = new GraphTraversal<QualityProfileRunVertex>
            {
                GraphName = "MetadataGraph",
                CollectionName = "QualityProfileRun",
                ReturnExpression = "profile",
                // Filters for both 'Status' (PascalCase) and 'status' (camelCase) 
                // to match how the property is stored in your database.
                VertexFilter = "(profile.Status == 'Active' OR profile.status == 'Active')"
            };

            return await TraverseGraphAsync(traversal);
        }


        /// <summary>
        /// Retrieves all unique Column vertices associated with a given Quality Profile
        /// by traversing from QualityProfileRun -> DQRule -> Column.
        /// </summary>
        /// <param name="profileId">The full ID or key of the QualityProfileRun vertex.</param>
        /// <returns>A collection of unique ColumnVertex instances linked to the profile.</returns>
        public async Task<IEnumerable<ColumnVertex>> GetColumnsForProfileAsync(string profileId)
        {
            if (!profileId.Contains("/"))
            {
                profileId = $"QualityProfileRun/{profileId}";
            }

            //var query = @"
            //                FOR rule IN 1..1 OUTBOUND @startVertex GRAPH 'MetadataGraph'
            //                    FILTER IS_SAME_COLLECTION('DQRule', rule)
            //                    FOR column IN 1..1 OUTBOUND rule GRAPH 'MetadataGraph'
            //                        FILTER IS_SAME_COLLECTION('Column', column)
            //                        RETURN DISTINCT column
            //            ";

            //var query = @"
            //                FOR v, e, p IN 1..3 OUTBOUND @startVertex GRAPH 'MetadataGraph'
            //                    FILTER IS_SAME_COLLECTION('Column', v)
            //                    RETURN DISTINCT {
            //                        id: v._id,
            //                        name: v.ame,
            //                        dataType: v.dataType,
            //                        createdAt: v.createdAt,
            //                        tableId: v.tableId
            //                    }
            //                ";

            // exactly profile -PART_OF_PROFILE-> rule -APPLIES_TO-> column, on the profile's own table. (A free 1..3 hop
            // walk reached other tables' columns through relationship edges, and a run then judged their rules.)
            var query = @"
    LET profile = DOCUMENT(@startVertex)
    LET tableKey = PARSE_IDENTIFIER(profile.targetTableId || profile.TargetTableId || '').key
    FOR rule IN 1..1 OUTBOUND @startVertex PART_OF_PROFILE
        FILTER IS_SAME_COLLECTION('DQRule', rule)
        FOR v IN 1..1 OUTBOUND rule APPLIES_TO
            FILTER IS_SAME_COLLECTION('Column', v)
            FILTER tableKey == '' OR LENGTH(FOR t IN 1..1 INBOUND v HasColumn FILTER t._key == tableKey LIMIT 1 RETURN 1) > 0
        RETURN DISTINCT {
            _id: v._id,
            _key: v._key,
            id: v._id,
            name: v.name || v.Name,
            dataType: v.dataType || v.DataType,
            createdAt: v.createdAt || v.CreatedAt,
            tableId: v.tableId || v.TableId
        }
";




            var bindVars = new Dictionary<string, object>
            {
                { "startVertex", profileId }
            };

            var response = await _client.Cursor.PostCursorAsync<ColumnVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result ?? Enumerable.Empty<ColumnVertex>();
        }


        /// <summary>
        /// Retrieves all column profile snapshots associated with a specific column
        /// by traversing the 'PROFILE_OF' edge.
        /// </summary>
        /// <param name="columnId">The full _id of the column vertex (e.g., "Column/12345").</param>
        /// <returns>A collection of column profile snapshot vertices linked to the column.</returns>
        public async Task<IEnumerable<ColumnProfileSnapshotVertex>> GetSnapshotsForColumnAsync(string columnId)
        {
            _logger.LogInformation("Fetching all profile snapshots for column: {ColumnId}", columnId);

            // This traversal object is configured to find snapshots related to a column.
            var traversal = new GraphTraversal<ColumnProfileSnapshotVertex>
            {
                // The starting point of our graph walk.
                StartVertexId = columnId,

                // The graph to operate on.
                GraphName = "MetadataGraph",

                // The direction to traverse. According to your schema, the PROFILE_OF edge
                // goes FROM a ColumnProfileSnapshot TO a Column. Therefore, to find the
                // snapshots from the column's perspective, we must look INBOUND.
                Direction = "INBOUND",

                // We are only interested in traversing this specific type of edge.
                EdgeCollections = new[] { "PROFILE_OF" },

                // A safety filter to ensure we only return vertices that are actually
                // from the 'ColumnProfileSnapshot' collection. 'v' is the default
                // iterator variable in the generated AQL query.
                VertexFilter = "IS_SAME_COLLECTION('ColumnProfileSnapshot', v)"
            };

            try
            {
                // Execute the query using the generic helper method.
                var snapshots = await TraverseGraphAsync(traversal);
                return snapshots ?? Enumerable.Empty<ColumnProfileSnapshotVertex>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to retrieve snapshots for column: {ColumnId}", columnId);
                throw; // Re-throw the exception to be handled by the calling service.
            }
        }


        /// <summary>
        /// Retrieves all SemanticView vertices that describe a specific table by traversing
        /// the graph backwards from the table.
        /// </summary>
        /// <param name="tableId">The full _id of the table vertex (e.g., 'Table/12345').</param>
        /// <returns>A collection of SemanticView vertices linked to the specified table.</returns>
        public async Task<IEnumerable<SemanticViewVertex>> GetSemanticViewsByTableIdAsync(string tableId)
        {
            _logger.LogInformation("Fetching semantic views for TableId: {TableId}", tableId);

            var traversal = new GraphTraversal<SemanticViewVertex>
            {
                StartVertexId = tableId,
                GraphName = "MetadataGraph",
                // The edge is defined as FROM 'SemanticView' TO 'Table' via 'DESCRIBES'.
                // Therefore, we must traverse INBOUND from the table to find the view.
                Direction = "INBOUND",
                EdgeCollections = new[] { "DESCRIBES" },
                // Ensure we only return vertices from the correct collection.
                VertexFilter = "IS_SAME_COLLECTION('SemanticView', v)"
            };

            try
            {
                return await TraverseGraphAsync(traversal);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to retrieve semantic views for TableId: {TableId}", tableId);
                // Return an empty list on failure to prevent downstream errors.
                return Enumerable.Empty<SemanticViewVertex>();
            }
        }

        /// <summary>
        /// Retrieves the SemanticView vertices for a given list of table IDs in a single, efficient query.
        /// </summary>
        /// <param name="tableIds">A list of full table IDs (e.g., ['Table/123', 'Table/456']).</param>
        /// <returns>A dictionary mapping each table ID to its list of associated SemanticView vertices.</returns>
        public async Task<Dictionary<string, List<SemanticViewVertex>>> GetSemanticViewsForTablesAsync(List<string> tableIds)
        {
            if (tableIds == null || !tableIds.Any())
            {
                return new Dictionary<string, List<SemanticViewVertex>>();
            }

            _logger.LogInformation("Fetching semantic views for {TableCount} tables.", tableIds.Count);

            // This AQL query iterates through the provided list of table IDs,
            // finds all associated semantic views for each, and returns them grouped by the table ID.
            var query = @"
                FOR tableId IN @tableIds
                  LET semanticViews = (
                      FOR sv IN 1..1 INBOUND tableId DESCRIBES
                          // This filter ensures that only vertices from the SemanticView collection are considered.
                          FILTER IS_SAME_COLLECTION('SemanticView', sv)
                          RETURN sv
                  )
                  // We only return entries for tables that actually have semantic views.
                  FILTER LENGTH(semanticViews) > 0
                  RETURN {
                      TableId: tableId,
                      SemanticViews: semanticViews
                  }
            ";

            var bindVars = new Dictionary<string, object>
            {
                { "tableIds", tableIds }
            };

            // A private DTO to structure the AQL query result for deserialization.
            var response = await _client.Cursor.PostCursorAsync<TableSemanticViewsDto>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            // Convert the list of DTOs into a more convenient dictionary for the caller.
            return response.Result.ToDictionary(r => r.TableId, r => r.SemanticViews);
        }

        /// <summary>
        /// A private helper DTO for deserializing the result of the batch semantic view query.
        /// </summary>
        private class TableSemanticViewsDto
        {
            public string TableId { get; set; }
            public List<SemanticViewVertex> SemanticViews { get; set; }
        }


        // ====================================================================
        // Board Management
        // ====================================================================

        public async Task<string> CreateBoardAsync(BoardVertex board)
        {
            // Matches your CreateVertexAsync pattern
            var response = await _client.Document.PostDocumentAsync<BoardVertex>("Board", board);
            return response._id;
        }

        /// <summary>
        /// Retrieves all boards (typically scoped by Tenant/Owner in a real scenario).
        /// Returns the full BoardVertex documents.
        /// </summary>
        public async Task<IEnumerable<BoardVertex>> GetBoardsAsync(long? companyId = null)
        {
            string query;
            Dictionary<string, object> bindVars;

            if (companyId.HasValue)
            {
                query = @"
                            FOR b IN Board
                                FILTER b.companyId == @companyId
                                SORT b.created DESC
                                RETURN b
                        ";
                bindVars = new Dictionary<string, object> { { "companyId", companyId.Value } };
            }
            else
            {
                query = @"
                            FOR b IN Board
                                SORT b.created DESC
                                RETURN b
                        ";
                bindVars = new Dictionary<string, object>();
            }

            var response = await _client.Cursor.PostCursorAsync<BoardVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result;
        }

        /// <summary>The board, or null when there is no such document. Other database errors throw.</summary>
        public async Task<BoardVertex?> GetBoardByIdAsync(string id)
        {
            // Matches your GetVertexByIdAsync pattern
            // Handles full ID "Board/123" if passed, or Key "123" if collection is implicit in GetDocumentAsync logic 
            // (usually safer to ensure it is the full ID if using the generic GetDocumentAsync(id) overload)
            if (!id.Contains("/")) id = $"Board/{id}";
            try { return await _client.Document.GetDocumentAsync<BoardVertex>(id); }
            catch (ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1202) { return null; } // document not found
        }

        public async Task<BoardVertex?> GetBoardByWidgetIdAsync(string widgetId)
        {
            var query = @"
                        FOR b IN Board
                            FILTER b.widgets != null
                            AND LENGTH(
                                FOR w IN b.widgets
                                    FILTER w.id == @widgetId
                                    RETURN 1
                            ) > 0
                            LIMIT 1
                            RETURN b
                    ";

            var response = await _client.Cursor.PostCursorAsync<BoardVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = new Dictionary<string, object>
                {
                    { "widgetId", widgetId }
                }
            });

            return response.Result.FirstOrDefault();
        }

        public async Task<string> UpdateBoardAsync(string id, BoardVertex board)
        {
            // Extract key if a full ID "Board/123" is passed, as PutDocumentAsync usually requires (collection, key, doc)
            string key = id.Contains("/") ? id.Split('/')[1] : id;

            // Matches your UpdateVertexAsync pattern using PutDocumentQuery for sync
            var response = await _client.Document.PutDocumentAsync<BoardVertex>(
                "Board",
                key,
                board,
                new ArangoDBNetStandard.DocumentApi.Models.PutDocumentQuery { ReturnNew = true, WaitForSync = true }
            );
            return response._id;
        }

        public async Task DeleteBoardAsync(string id)
        {
            string key = id.Contains("/") ? id.Split('/')[1] : id;
            await _client.Document.DeleteDocumentAsync("Board", key);
        }

        /// <summary>
        /// One-off migration: set companyId for all boards that do not have it yet.
        /// </summary>
        public async Task<int> SeedBoardCompanyIdAsync(long companyId)
        {
            var query = @"
                FOR b IN Board
                    FILTER b.companyId == null && b.CompanyId == null
                    UPDATE b WITH { companyId: @companyId } IN Board
                    RETURN NEW._key";

            var response = await _client.Cursor.PostCursorAsync<string>(new PostCursorBody
            {
                Query = query,
                BindVars = new Dictionary<string, object> { { "companyId", companyId } }
            });

            return response.Result?.Count() ?? 0;
        }


        /// <summary>
        /// Atomically creates the vertex if it does not exist, or updates (merges) it if it does.
        /// </summary>
        /// <typeparam name="T">The type of the document.</typeparam>
        /// <param name="collectionName">The name of the vertex collection.</param>
        /// <param name="key">The unique key (_key) of the vertex.</param>
        /// <param name="document">The document data to insert or merge.</param>
        /// <returns>The _id of the upserted vertex.</returns>
        /// <summary>Creates a document collection on first use (no-op when it exists).</summary>
        public async Task EnsureDocumentCollectionAsync(string collectionName)
        {
            try { await _client.Collection.GetCollectionAsync(collectionName); }
            catch
            {
                try { await _client.Collection.PostCollectionAsync(new PostCollectionBody { Name = collectionName, Type = ArangoDBNetStandard.CollectionApi.Models.CollectionType.Document }); }
                catch { /* created concurrently */ }
            }
        }

        /// <summary>Runs an AQL query and returns its results.</summary>
        public virtual async Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars)
        {
            var response = await _client.Cursor.PostCursorAsync<T>(new PostCursorBody { Query = aql, BindVars = bindVars });
            return response.Result.ToList();
        }

        /// <summary>Every row of the query, following the cursor past the first batch (QueryAsync returns the first batch only).</summary>
        public virtual async Task<List<T>> QueryAllAsync<T>(string aql, Dictionary<string, object> bindVars)
        {
            var response = await _client.Cursor.PostCursorAsync<T>(new PostCursorBody { Query = aql, BindVars = bindVars });
            var rows = response.Result.ToList();
            var more = response.HasMore;
            var id = response.Id;
            while (more && !string.IsNullOrEmpty(id))
            {
                var next = await _client.Cursor.PutCursorAsync<T>(id);
                rows.AddRange(next.Result);
                more = next.HasMore;
            }
            return rows;
        }

        /// <summary>Deletes one document by key (no error when it is gone).</summary>
        public async Task DeleteDocumentAsync(string collectionName, string key)
        {
            await _client.Cursor.PostCursorAsync<object>(new PostCursorBody
            {
                Query = "REMOVE { _key: @key } IN @@c OPTIONS { ignoreErrors: true }",
                BindVars = new Dictionary<string, object> { { "@c", collectionName }, { "key", key } },
            });
        }

        /// <summary>Deletes several documents in one query, which Arango runs as one transaction: all or none.</summary>
        public async Task DeleteDocumentsAsync(string collectionName, IReadOnlyCollection<string> keys)
        {
            await _client.Cursor.PostCursorAsync<object>(new PostCursorBody
            {
                Query = "FOR k IN @keys REMOVE { _key: k } IN @@c",
                BindVars = new Dictionary<string, object> { { "@c", collectionName }, { "keys", keys } },
            });
        }

        public virtual async Task<string> UpsertVertexAsync<T>(string collectionName, string key, T document)
        {
            // AQL UPSERT matches on the _key. 
            // INSERT: Merges the provided doc with the explicit key to ensure it is saved correctly.
            // UPDATE: Merges the provided doc into the existing one (Partial Update).
            // To completely replace the document on update, change 'UPDATE' to 'REPLACE'.
            var query = @"
                UPSERT { _key: @key }
                INSERT MERGE(@doc, { _key: @key })
                UPDATE MERGE(@doc, { lastUpdatedAt: DATE_ISO8601(DATE_NOW()) })
                IN @@collection
                RETURN NEW._id";

            var bindVars = new Dictionary<string, object>
            {
                { "@collection", collectionName },
                { "key", key },
                { "doc", document }
            };

            var response = await _client.Cursor.PostCursorAsync<string>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result.FirstOrDefault();
        }


        /// <summary>
        /// Retrieves the Ontology Vertex for a specific product ID.
        /// Uses the deterministic key 'ontology_{productId}' for fast lookup.
        /// </summary>
        public virtual async Task<OntologyVertex> GetOntologyByProductIdAsync(string productId)
        {
            var key = $"ontology_{productId}";
            return await GetVertexByKeyAsync<OntologyVertex>("Ontology", key);
        }

        public async Task<List<OntologyConceptVertex>> GetOntologyConceptsByProductIdAsync(string productId)
        {
            var query = @"
                FOR doc IN OntologyConcept
                    FILTER doc.productId == @productId OR doc.ProductId == @productId
                    RETURN doc";

            var bindVars = new Dictionary<string, object>
            {
                { "productId", productId }
            };

            var response = await _client.Cursor.PostCursorAsync<OntologyConceptVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<OntologyConceptVertex>();
        }

        public async Task<List<OntologyPropertyVertex>> GetOntologyPropertiesByProductIdAsync(string productId)
        {
            var query = @"
                FOR doc IN OntologyProperty
                    FILTER doc.productId == @productId OR doc.ProductId == @productId
                    RETURN doc";

            var bindVars = new Dictionary<string, object>
            {
                { "productId", productId }
            };

            var response = await _client.Cursor.PostCursorAsync<OntologyPropertyVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<OntologyPropertyVertex>();
        }

        public async Task DeleteOntologyNodesByProductIdAsync(string productId)
        {
            var bindVars = new Dictionary<string, object>
            {
                { "productId", productId }
            };

            // Robustly handle missing collections (first run)
            foreach (var collection in new[] { "OntologyConcept", "OntologyProperty" })
            {
                try
                {
                    var query = $@"
                        FOR doc IN {collection}
                            FILTER doc.productId == @productId OR doc.ProductId == @productId
                            REMOVE doc IN {collection}";

                    await _client.Cursor.PostCursorAsync<object>(new PostCursorBody
                    {
                        Query = query,
                        BindVars = bindVars
                    });
                }
                catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorMessage?.Contains("collection or view not found") == true)
                {
                    _logger.LogWarning("Collection {Collection} does not exist yet, skipping cleanup", collection);
                }
            }

            // Also clean up edges that reference ontology nodes for this product
            var edgeCollections = new[] { "OBJECT_PROPERTY", "SUB_CLASS_OF", "DOMAIN_OF", "RANGE_OF", "INVERSE_OF", "MAPS_TO", "VALIDATES" };
            foreach (var edgeColl in edgeCollections)
            {
                try
                {
                    var edgeQuery = $@"
                        FOR e IN {edgeColl}
                            FILTER STARTS_WITH(e._from, 'OntologyConcept/') OR STARTS_WITH(e._to, 'OntologyConcept/')
                                OR STARTS_WITH(e._from, 'OntologyProperty/') OR STARTS_WITH(e._to, 'OntologyProperty/')
                            REMOVE e IN {edgeColl}";

                    await _client.Cursor.PostCursorAsync<object>(new PostCursorBody
                    {
                        Query = edgeQuery,
                        BindVars = new Dictionary<string, object>()
                    });
                }
                catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorMessage?.Contains("collection or view not found") == true)
                {
                    // Edge collection doesn't exist yet, skip
                }
            }
        }

        /// <summary>
        /// Fetches all relevant metadata, data quality, and the latest column profile vertices for a given tenant as an asynchronous stream.
        /// This method is highly memory-efficient as it does not load the entire dataset into memory.
        /// It uses a single, comprehensive AQL query to traverse the graph and collect all related entities,
        /// deserializing them into a unified, type-safe DTO.
        /// </summary>
        /// <param name="tenantId">The identifier for the tenant, which maps to the Database's ConnectionId.</param>
        /// <returns>An asynchronous stream of UnifiedMetadataDto objects.</returns>
        public async IAsyncEnumerable<UnifiedMetadataDto> GetFullMetadataForTenantStreamAsync(string tenantId)
        {
            // This query now includes the traversal to find the TableStats vertex for each table.
            string query = @"
                    LET tenantDatabases = (
                        FOR db IN Database
                            FILTER db.ConnectionId == @tenantId
                            RETURN db
                    )

                    FOR db IN tenantDatabases
                        LET dbSchemas = (
                            FOR schema IN 1..1 OUTBOUND db HasSchema
                                RETURN schema
                        )
                        LET dbTables = (
                            FOR schema IN dbSchemas
                                FOR table IN 1..1 OUTBOUND schema HasTable
                                    RETURN table
                        )
                        LET dbColumns = (
                            FOR table IN dbTables
                                FOR column IN 1..1 OUTBOUND table HasColumn
                                    RETURN column
                        )
             
                        // For each table, find its associated stats document.
                        LET dbTableStats = (
                            FOR table IN dbTables
                                FOR stats IN 1..1 OUTBOUND table HasStats
                                    RETURN stats
                        )
             
                        LET dbProfiles = (
                            FOR column IN dbColumns
                                LET latestProfile = FIRST(
                                    FOR profile IN 1..1 INBOUND column PROFILE_OF
                                        SORT profile.ProfiledAt DESC
                                        LIMIT 1
                                        RETURN profile
                                )
                                FILTER latestProfile != null
                                RETURN latestProfile
                        )
                        LET dbRules = (
                            FOR asset IN UNION(dbTables, dbColumns)
                                FOR rule IN 1..1 INBOUND asset APPLIES_TO
                                    RETURN rule
                        )
                        LET dbExecutions = (
                            FOR rule IN dbRules
                                FOR execution IN 1..1 INBOUND rule EXECUTION_OF
                                    RETURN execution
                        )
                        LET dbViolations = (
                            FOR execution IN dbExecutions
                                FOR violation IN 1..1 INBOUND execution TRIGGERED_BY
                                    RETURN violation
                        )

                    // Union all document types,
                    FOR doc IN UNION(tenantDatabases, dbSchemas, dbTables, dbColumns, dbTableStats, dbProfiles, dbRules, dbExecutions, dbViolations)
                        LET collectionName = PARSE_IDENTIFIER(doc._id).collection
             
                        // This RETURN block is updated to handle the TableStats collection.
                        RETURN {
                            collectionName: collectionName,
                            Database:      collectionName == 'Database' ? doc : null,
                            Table:         collectionName == 'Table' ? doc : null, 
                            Column:        collectionName == 'Column' ? doc : null,
                            TableStats:    collectionName == 'TableStats' ? doc : null, // Corrected mapping
                            ColumnProfile: collectionName == 'ColumnProfileSnapshot' ? doc : null,
                            DQRule:        collectionName == 'DQRule' ? doc : null,
                            DQExecution:   collectionName == 'DQExecution' ? doc : null,
                            DQViolation:   collectionName == 'DQViolation' ? doc : null
                        }
                ";

            var bindVars = new Dictionary<string, object>
            {
                { "tenantId", tenantId }
            };

            _logger.LogInformation("Executing full metadata, profile, and DQ graph traversal for tenant: {TenantId}", tenantId);

            // Using the more memory-efficient streaming pattern
            List<UnifiedMetadataDto> results = new List<UnifiedMetadataDto>();
            try
            {
                var postCursorBody = new PostCursorBody
                {
                    Query = query,
                    BindVars = bindVars
                };
                var response = await _client.Cursor.PostCursorAsync<UnifiedMetadataDto>(postCursorBody);
                results.AddRange(response.Result);
            }
            catch (System.Exception ex)
            {
                _logger.LogError(ex, "Failed to execute or stream full graph traversal query for tenant: {TenantId}", tenantId);
            }

            foreach (var item in results)
            {
                yield return item;
            }
        }



        // --- In ValuePulse.Backend.Repository.Graph.ArangoGraphService ---

        /// <summary>
        /// Fetches a list of all threads in a lightweight format from the 'Threads' collection.
        /// This is optimized to not pull the entire conversation history for the list view.
        /// </summary>
        /// <returns>A list of ThreadLightDto objects.</returns>
        public async Task<List<ThreadLightDto>> GetThreadsAsync(long? companyId = null)
        {
            var filterClause = companyId.HasValue
                ? "FILTER t.companyId == @companyId || t.CompanyId == @companyId"
                : "";

            var bindVars = companyId.HasValue
                ? new Dictionary<string, object> { { "companyId", companyId.Value } }
                : new Dictionary<string, object>();

            var query = $@"
                        FOR t IN Threads
                            {filterClause}
                            SORT t.created || t.Created DESC
        
                            // Safely grab the array regardless of case, fallback to empty array
                            LET convs = t.conversations || t.Conversations || []
        
                            LET total = LENGTH(convs)
                            LET prompts = LENGTH(FOR c IN convs FILTER c.type == 'prompt' OR c.Type == 'prompt' RETURN 1)
                            LET answers = LENGTH(FOR c IN convs FILTER c.type == 'response' OR c.Type == 'response' RETURN 1)
        
                            RETURN {{
                                Key: t._key,
                                Name: t.name || t.Name,
                                Note: t.note || t.Note,
                                Created: t.created || t.Created,
                                OwnerId: t.ownerId || t.OwnerId,
                                ConversationCount: total,
                                PromptCount: prompts,
                                AnswerCount: answers
                            }}";

            var response = await _client.Cursor.PostCursorAsync<ThreadLightDto>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result.ToList();
        }

        /// <summary>
        /// Counts thread documents for a tenant after optional Arango-side name search.
        /// </summary>
        public async Task<long> CountThreadsAsync(long? companyId, string? search, long? ownerId = null, long? sharedWith = null, bool? work = null)
        {
            var hasSearch = !string.IsNullOrWhiteSpace(search);
            var searchLower = hasSearch ? search!.Trim().ToLowerInvariant() : string.Empty;

            var query = @"
                RETURN LENGTH(
                    FOR t IN Threads
                        FILTER (@hasCompany == false OR t.companyId == @companyId OR t.CompanyId == @companyId)
                        FILTER (@hasSearch == false OR CONTAINS(LOWER(t.name || t.Name), @searchLower))
                        FILTER (@hasOwner == false OR t.ownerId == @ownerId OR t.OwnerId == @ownerId)
                        FILTER (@hasShared == false OR POSITION(t.sharedWith || t.SharedWith || [], @sharedWith))
                        FILTER (@work == null OR (CONTAINS(TO_STRING(t.conversations || t.Conversations || []), '""type"":""document""') == @work))
                        RETURN 1
                )";

            var bindVars = new Dictionary<string, object>
            {
                ["hasCompany"] = companyId.HasValue,
                ["companyId"] = companyId ?? 0L,
                ["hasSearch"] = hasSearch,
                ["searchLower"] = searchLower,
                ["hasOwner"] = ownerId.HasValue,
                ["ownerId"] = ownerId ?? 0L,
                ["hasShared"] = sharedWith.HasValue,
                ["sharedWith"] = sharedWith ?? 0L,
                ["work"] = work!
            };

            var response = await _client.Cursor.PostCursorAsync<long>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });
            return response.Result?.FirstOrDefault() ?? 0;
        }

        /// <summary>
        /// Server-side paginated, searchable, sortable fetch of lightweight thread documents.
        /// Sort value is resolved to a single precomputed LET alias so pagination is stable
        /// across pages (no row-by-row boolean ambiguity). Supports sortField "name" or "created".
        /// </summary>
        public async Task<List<ThreadLightDto>> GetThreadsPagedAsync(
            int skip,
            int limit,
            long? companyId,
            string? search,
            string sortField,
            bool descending,
            long? ownerId = null,
            long? sharedWith = null,
            bool pinnedOnly = false,
            bool? work = null)
        {
            var hasSearch = !string.IsNullOrWhiteSpace(search);
            var searchLower = hasSearch ? search!.Trim().ToLowerInvariant() : string.Empty;

            var sort = !string.IsNullOrEmpty(sortField) && sortField.Equals("name", StringComparison.OrdinalIgnoreCase)
                ? "sName"
                : !string.IsNullOrEmpty(sortField) && sortField.Equals("updated", StringComparison.OrdinalIgnoreCase)
                    ? "sUpdated"
                    : "sCreated";
            var dir = descending ? "DESC" : "ASC";

            var query = $@"
                FOR t IN Threads
                    FILTER (@hasCompany == false OR t.companyId == @companyId OR t.CompanyId == @companyId)
                    FILTER (@hasSearch == false OR CONTAINS(LOWER(t.name || t.Name), @searchLower))
                    FILTER (@hasOwner == false OR t.ownerId == @ownerId OR t.OwnerId == @ownerId)
                    FILTER (@hasShared == false OR POSITION(t.sharedWith || t.SharedWith || [], @sharedWith))
                    FILTER (@pinnedOnly == false OR (t.pinned || t.Pinned) == true)
                    FILTER (@work == null OR (CONTAINS(TO_STRING(t.conversations || t.Conversations || []), '""type"":""document""') == @work))

                    LET sName = t.name || t.Name
                    LET sCreated = t.created || t.Created
                    LET sUpdated = t.updated || t.Updated || t.created || t.Created

                    SORT {sort} {dir}
                    LIMIT @skip, @limit

                    LET convs = t.conversations || t.Conversations || []
                    LET total = LENGTH(convs)
                    LET prompts = LENGTH(FOR c IN convs FILTER c.type == 'prompt' OR c.Type == 'prompt' RETURN 1)
                    LET answers = LENGTH(FOR c IN convs FILTER c.type == 'response' OR c.Type == 'response' RETURN 1)
                    // Work threads (PulseIQ made a document, deck or workbook): the latest file's kind and the data
                    // product it was built from (a source linking to /products/ID); the sidebar files them by product
                    LET docs = (FOR c IN convs FOR k IN (c.chunks || c.Chunks || []) FILTER (k.type || k.Type) == 'document'
                                LET d = IS_STRING(k.data || k.Data) ? JSON_PARSE(k.data || k.Data) : (k.data || k.Data) RETURN d)
                    LET lastDoc = LAST(docs)
                    LET product = FIRST(FOR d IN REVERSE(docs) FOR s IN (d.sources || [])
                                  LET m = REGEX_MATCHES(s.url || '', '/products/([0-9]+)')
                                  FILTER LENGTH(m) > 1
                                  RETURN {{ id: m[1], name: REGEX_REPLACE(s.title || '', '\\s*\\([^)]*\\)\\s*$', '') }})

                    RETURN {{
                        Key: t._key,
                        Name: t.name || t.Name,
                        Note: t.note || t.Note,
                        Created: t.created || t.Created,
                        Updated: sUpdated,
                        Shared: LENGTH(t.sharedWith || t.SharedWith || []) > 0 OR (t.linkShared || t.LinkShared) == true,
                        Pinned: (t.pinned || t.Pinned) == true,
                        OwnerId: t.ownerId || t.OwnerId,
                        ConversationCount: total,
                        PromptCount: prompts,
                        AnswerCount: answers,
                        IsWork: LENGTH(docs) > 0,
                        WorkKind: lastDoc.kind,
                        WorkProductId: product.id,
                        WorkProduct: product.name
                    }}";

            var bindVars = new Dictionary<string, object>
            {
                ["hasCompany"] = companyId.HasValue,
                ["companyId"] = companyId ?? 0L,
                ["hasSearch"] = hasSearch,
                ["searchLower"] = searchLower,
                ["hasOwner"] = ownerId.HasValue,
                ["ownerId"] = ownerId ?? 0L,
                ["hasShared"] = sharedWith.HasValue,
                ["sharedWith"] = sharedWith ?? 0L,
                ["pinnedOnly"] = pinnedOnly,
                ["work"] = work!,
                ["skip"] = skip,
                ["limit"] = limit
            };

            var response = await _client.Cursor.PostCursorAsync<ThreadLightDto>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });
            return response.Result?.ToList() ?? new List<ThreadLightDto>();
        }


        /// <summary>
        /// Fetches a single, complete thread document by its ID (_key), including the full conversation history.
        /// </summary>
        /// <param name="threadId">The _key of the thread to retrieve.</param>
        /// <returns>A full ThreadVertex object or null if not found.</returns>
        public async Task<ThreadVertex> GetThreadByIdAsync(string threadId)
        {
            // This query uses a bind parameter (@threadId) for security to find a specific document by its key.
            // It returns the entire document, which directly maps to the ThreadVertex model.
            var query = @"
                FOR t IN Threads 
                    FILTER t._key == @threadId
                    RETURN t";

                    var bindVars = new Dictionary<string, object>
                    {
                        { "threadId", threadId }
                    };

            var response = await _client.Cursor.PostCursorAsync<ThreadVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            // The query returns a list, so we take the first result, which will be the desired document or null.
            return response.Result.FirstOrDefault();
        }

        private class TableWithColumnsGraphResult
        {
            public TableVertex Table { get; set; }
            public List<ColumnVertex> Columns { get; set; }
        }

        /// <summary>
        /// Traverses the ontology graph from the given concept IRIs via OBJECT_PROPERTY edges.
        /// Returns related concepts within the specified hop range.
        /// </summary>
        public async Task<List<OntologyTraversalResult>> TraverseOntologyAsync(List<string> conceptIds, int minHops = 1, int maxHops = 3)
        {
            if (conceptIds == null || !conceptIds.Any())
                return new List<OntologyTraversalResult>();

            var query = @"
                LET startNodes = (
                    FOR doc IN OntologyConcept
                        FILTER doc._id IN @conceptIds
                        RETURN doc._id
                )
                FOR startId IN startNodes
                    FOR v, e, p IN @minHops..@maxHops OUTBOUND startId GRAPH 'MetadataGraph'
                        FILTER IS_SAME_COLLECTION('OntologyConcept', v)
                        RETURN DISTINCT {
                            conceptId: v._id,
                            label: v.label != null ? v.label : v.Label,
                            iri: v.iri != null ? v.iri : v.Iri,
                            tableIds: v.mappedTableIds != null ? v.mappedTableIds : v.MappedTableIds,
                            path: (FOR ek IN p.edges[*].propertyKey LET pv = DOCUMENT(CONCAT('OntologyProperty/', ek)) RETURN pv != null ? (pv.verb != null ? pv.verb : pv.Verb) : null),
                            distance: LENGTH(p.edges)
                        }";

            var bindVars = new Dictionary<string, object>
            {
                { "conceptIds", conceptIds },
                { "minHops", minHops },
                { "maxHops", maxHops }
            };

            var response = await _client.Cursor.PostCursorAsync<OntologyTraversalResult>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<OntologyTraversalResult>();
        }

        public async Task<List<OntologyPropertyVertex>> GetDatatypePropertiesForConceptAsync(string conceptIri)
        {
            var query = @"
                FOR doc IN OntologyProperty
                    FILTER (doc.domainIri == @conceptIri OR doc.DomainIri == @conceptIri)
                       AND (doc.kind == @kind OR doc.Kind == @kind)
                    RETURN doc";

            var bindVars = new Dictionary<string, object>
            {
                { "conceptIri", conceptIri },
                { "kind", (int)PropertyKind.DatatypeProperty }
            };

            var response = await _client.Cursor.PostCursorAsync<OntologyPropertyVertex>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<OntologyPropertyVertex>();
        }

        public async Task<List<ObjectPropertyEdgeResult>> GetObjectPropertiesForConceptAsync(string conceptId)
        {
            var query = @"
                LET concept = DOCUMENT(@conceptId)
                FOR p IN OntologyProperty
                    FILTER concept != null
                       AND p.domainIri == concept.iri
                    LET targetConcept = FIRST(
                        FOR c IN OntologyConcept
                            FILTER c.iri == p.rangeIri
                            LIMIT 1
                            RETURN c
                    )
                    FILTER targetConcept != null
                    RETURN {
                        edgeId: p._id,
                        fromId: @conceptId,
                        toId: targetConcept._id,
                        verb: p.verb != null ? p.verb : p.Verb,
                        inverseVerb: p.label != null ? p.label : p.Label,
                        description: p.description != null ? p.description : p.Description,
                        cardinality: p.cardinality != null ? p.cardinality : p.Cardinality,
                        targetConceptKey: targetConcept._id,
                        targetConceptLabel: targetConcept.label != null ? targetConcept.label : targetConcept.Label,
                        propertyKey: p._key
                    }";

            var bindVars = new Dictionary<string, object>
            {
                { "conceptId", conceptId }
            };

            var response = await _client.Cursor.PostCursorAsync<ObjectPropertyEdgeResult>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<ObjectPropertyEdgeResult>();
        }

        public async Task<List<ObjectPropertyEdgeResult>> GetIncomingObjectPropertiesAsync(string conceptId)
        {
            var query = @"
                LET concept = DOCUMENT(@conceptId)
                FOR p IN OntologyProperty
                    FILTER concept != null
                       AND p.rangeIri == concept.iri
                    LET sourceConcept = FIRST(
                        FOR c IN OntologyConcept
                            FILTER c.iri == p.domainIri
                            LIMIT 1
                            RETURN c
                    )
                    FILTER sourceConcept != null
                    RETURN {
                        edgeId: p._id,
                        fromId: sourceConcept._id,
                        toId: @conceptId,
                        verb: p.verb != null ? p.verb : p.Verb,
                        inverseVerb: p.label != null ? p.label : p.Label,
                        description: p.description != null ? p.description : p.Description,
                        cardinality: p.cardinality != null ? p.cardinality : p.Cardinality,
                        targetConceptKey: sourceConcept._id,
                        targetConceptLabel: sourceConcept.label != null ? sourceConcept.label : sourceConcept.Label,
                        propertyKey: p._key
                    }";

            var bindVars = new Dictionary<string, object>
            {
                { "conceptId", conceptId }
            };

            var response = await _client.Cursor.PostCursorAsync<ObjectPropertyEdgeResult>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<ObjectPropertyEdgeResult>();
        }

        public async Task<List<MappedTableResult>> GetMappedTablesAsync(string conceptId)
        {
            var query = @"
                LET concept = DOCUMENT(@conceptId)
                LET mappedArray = concept != null ? (concept.mappedTableIds != null ? concept.mappedTableIds : (concept.MappedTableIds != null ? concept.MappedTableIds : [])) : []
                LET edgeIds = (FOR e IN MAPS_TO FILTER e._from == @conceptId RETURN e._to)
                LET arrayIds = (FOR k IN mappedArray FILTER k != null LET f = STARTS_WITH(k, 'Table/') ? k : CONCAT('Table/', k) RETURN f)
                FOR fullId IN UNIQUE(APPEND(edgeIds, arrayIds))
                    LET table = DOCUMENT(fullId)
                    FILTER table != null
                    LET columnCount = LENGTH(FOR c IN 1..1 OUTBOUND table._id HasColumn RETURN 1)
                    RETURN {
                        tableId: table._id,
                        tableName: table.name != null ? table.name : table.Name,
                        schema: table.schemaName != null ? table.schemaName : (table.SchemaName != null ? table.SchemaName : null),
                        database: table.dataBaseName != null ? table.dataBaseName : (table.DataBaseName != null ? table.DataBaseName : null),
                        columnCount: columnCount,
                        estimatedRows: table.rowCount != null ? table.rowCount : (table.RowCount != null ? table.RowCount : null)
                    }";

            var bindVars = new Dictionary<string, object>
            {
                { "conceptId", conceptId }
            };

            var response = await _client.Cursor.PostCursorAsync<MappedTableResult>(new PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });

            return response.Result?.ToList() ?? new List<MappedTableResult>();
        }
    }

    // ====================================================================
    // Supporting DTOs and Classes
    // ====================================================================

    public static class TableEmbeddingMapper
    {
        public static List<TableEmbeddingDto> MapFromRawDtos(List<TableColumnsRawDto> rawDtos)
        {
            if (rawDtos == null || !rawDtos.Any()) return new List<TableEmbeddingDto>();
            return rawDtos.Select(dto => new TableEmbeddingDto
            {
                TableVertex = new TableVertex { Name = dto.Name, FullName = dto.FullName },
                ColumnVertices = dto.Columns?.Select(c => new ColumnVertex { Name = c.Name, DataType = c.DataType }).ToList() ?? new List<ColumnVertex>(),
                TableStatsVertex = null
            }).ToList();
        }
    }

    public class SiblingTableDto
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string FullName { get; set; }
        public string Schema { get; set; }
    }

    public class TableColumnsRawDto
    {
        public string Name { get; set; }
        public string FullName { get; set; }
        public List<ColumnRawDto> Columns { get; set; }
    }

    public class ColumnRawDto
    {
        public string Name { get; set; }
        public string DataType { get; set; }
    }

    public class UnifiedAssetData
    {
        [JsonPropertyName("table")] public TableVertex Table { get; set; }
        [JsonPropertyName("stats")] public TableStatsVertex Stats { get; set; }
        [JsonPropertyName("columns")] public List<ColumnWithProfile> Columns { get; set; }
    }

    public class ColumnWithProfile
    {
        [JsonPropertyName("column")] public ColumnVertex Column { get; set; }
        [JsonPropertyName("latestProfile")] public ColumnProfileSnapshotVertex LatestProfile { get; set; }
    }

    public class ObjectPropertyEdgeResult
    {
        public string EdgeId { get; set; }
        public string FromId { get; set; }
        public string ToId { get; set; }
        public string Verb { get; set; }
        public string InverseVerb { get; set; }
        public string Description { get; set; }
        public string Cardinality { get; set; }
        public string TargetConceptKey { get; set; }
        public string TargetConceptLabel { get; set; }
        public string PropertyKey { get; set; }
    }

    public class MappedTableResult
    {
        public string TableId { get; set; }
        public string TableName { get; set; }
        public string Schema { get; set; }
        public string Database { get; set; }
        public int ColumnCount { get; set; }
        public long? EstimatedRows { get; set; }
    }


}