using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Base;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.Linq; // Added for Select/ToList
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic; // For Vertex models
using ValuePulse.Backend.API.ControllerModels;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using System.Text.Json; // Assuming you placed the Semantic class here

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [Route("/semantic-views")]
    [TypeFilter(typeof(ValuePulse.Backend.API.Services.ResourceGrants.SemanticAccessFilter))]
    public class SemanticViewController : ControllerBase
    {
        private static readonly ConcurrentDictionary<string, (string Status, string ResultId)> _jobStatuses = new();
        private readonly IBackgroundTaskQueue _queue;
        private readonly ISemanticViewRepository _repository;
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoService;
        private readonly IOntologySerializationService _ontologySerialization;
        private readonly IOntologySparqlService _ontologySparql;
        private readonly IOntologyShaclService _ontologyShacl;
        private readonly IOntologyReasoningService _ontologyReasoning;
        private readonly IOntologyGraphExplorerService _graphExplorer;
        private readonly OpenAIService _openAIService;

        public SemanticViewController(
            IBackgroundTaskQueue queue,
            ISemanticViewRepository repository,
            AppDbContext context,
            ArangoGraphService arangoService,
            IOntologySerializationService ontologySerialization,
            IOntologySparqlService ontologySparql,
            IOntologyShaclService ontologyShacl,
            IOntologyReasoningService ontologyReasoning,
            IOntologyGraphExplorerService graphExplorer,
            OpenAIService openAIService)
        {
            _queue = queue;
            _repository = repository;
            _context = context;
            _arangoService = arangoService;
            _ontologySerialization = ontologySerialization;
            _ontologySparql = ontologySparql;
            _ontologyShacl = ontologyShacl;
            _ontologyReasoning = ontologyReasoning;
            _graphExplorer = graphExplorer;
            _openAIService = openAIService;
        }

        [HttpPost("generate")]
        public IActionResult CreateSemanticView([FromQuery] string id)
        {
            // ... existing implementation ...
            if (string.IsNullOrEmpty(id))
                return BadRequest("TableId and EnrichedColumns are required.");

            var jobId = System.Guid.NewGuid().ToString();
            _jobStatuses[jobId] = ("Pending", null);

            _queue.QueueBackgroundWorkItem(async (sp, token) =>
            {
                _jobStatuses[jobId] = ("Processing", null);
                var service = sp.GetRequiredService<ISemanticViewService>();
                try
                {
                    var result = await service.BuildForTableAsync(id, true);
                    _jobStatuses[jobId] = ("Completed", result.Id);
                }
                catch (System.Exception ex)
                {
                    _jobStatuses[jobId] = ("Failed", ex.Message);
                }
            });

            return Accepted(new { JobId = jobId, StatusUrl = $"/api/semantic-views/jobs/{jobId}" });
        }


        [HttpGet("jobs/{jobId}")]
        public IActionResult GetJobStatus(string jobId)
        {
            if (_jobStatuses.TryGetValue(jobId, out var result))
                return Ok(new { JobId = jobId, Status = result.Status, ResultId = result.ResultId });

            return NotFound();
        }


        [HttpGet("tables/{tableKey}/latest")]
        public async Task<IActionResult> GetLatestViewForTable(string tableKey)
        {
            var view = await _repository.GetLatestViewForTableAsync($"Table/{tableKey}");
            if (view == null)
                return NotFound($"No semantic view found for table key: {tableKey}");

            return Ok(view);
        }

        // --- NEW ROUTE ADDED HERE ---

        [HttpGet("/products/{id}/semantics")]
        public async Task<IActionResult> GetProductSemantics(long id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product == null) return NotFound($"Product {id} not found");

            // 1. Resolve Repository IDs (Asset vs 360)
            var repoIds = new List<string>();
            if (product.Kit == "asset")
            {
                repoIds.Add(product.RepositoryId);
            }
            else if (product.Assets != null)
            {
                foreach (var assetId in product.Assets)
                {
                    var asset = await _context.Products.FindAsync(assetId);
                    if (asset != null) repoIds.Add(asset.RepositoryId);
                }
            }

            // 2. Fetch Views
            var semanticViews = new List<SemanticViewVertex>();
            foreach (var repoId in repoIds)
            {
                if (string.IsNullOrEmpty(repoId)) continue;
                var view = await _repository.GetLatestViewForTableAsync($"Table/{repoId}");
                if (view != null) semanticViews.Add(view);
            }

            if (semanticViews.Count == 0)
                return NotFound($"No semantics found for product ID: {id}");

            var response = new SemanticResponse();

            // 3. Map & Unwrap JSON
            foreach (var view in semanticViews)
            {
                // --- MAP DIMENSIONS ---
                if (view.Dimensions != null)
                {
                    response.Dimensions.AddRange(view.Dimensions.Select((d, index) => new Semantic
                    {
                        Id = (index + 1).ToString(),
                        Name = d.Name,
                        Display = d.Label,
                        Description = d.Description,
                        Flag = "dimension",
                        Type = d.DataType, 
                        Expression = ExtractSafeExpression(d.Expression) ?? d.Name,
                        Synonym = d.Synonyms != null ? string.Join(", ", d.Synonyms) : null
                    }));
                }

                // --- MAP MEASURES ---
                if (view.Measures != null)
                {
                    response.Measures.AddRange(view.Measures.Select((m, index) => new Semantic
                    {
                        Id = (index + 1).ToString(),
                        Name = m.Name,
                        Display = m.Label,
                        Description = m.Description,
                        Flag = "measure",
                        Type = m.DataType, 
                        Expression = ExtractSafeExpression(m.Expression) ?? m.Name,
                        Synonym = m.Synonyms != null ? string.Join(", ", m.Synonyms) : null
                    }));
                }

                // --- MAP RELATIONSHIPS ---
                if (view.Relationships != null)
                { 
                    var mappedRels = view.Relationships.Select(r => new SemanticRelationshipDto
                    {
                        Name = r.Name,
                        TargetTableId = r.TargetTableId, 
                        Expression = ExtractSafeExpression(r.JoinExpression),
                        Confidence = r.Confidence,
                        Description = r.Description,
                        OverlapScore = r.OverlapScore,
                        Cardinality = r.Cardinality
                    }).ToList();

                    
                    response.Relationships.AddRange(mappedRels);
                }
            }

            return Ok(response);
        }

        [ValuePulse.Backend.API.Services.ResourceGrants.TableAccess("repositorySemanticsRead")]
        [HttpGet("/repository/{id}/semantics")]
        public async Task<IActionResult> GetRepositorySemantics(string id)
        { 
            var semanticViews = new List<SemanticViewVertex>();

           
            var repoView = await _repository.GetLatestViewForTableAsync($"Table/{id}");
            if (repoView != null) semanticViews.Add(repoView);

            if (semanticViews.Count == 0)
                return NotFound($"No semantics found for product ID: {id}");

            var response = new SemanticResponse();

            // 3. Map & Unwrap JSON
            foreach (var view in semanticViews)
            {
                // --- MAP DIMENSIONS ---
                if (view.Dimensions != null)
                {
                    response.Dimensions.AddRange(view.Dimensions.Select((d, index) => new Semantic
                    {
                        Id = (index + 1).ToString(),
                        Name = d.Name,
                        Display = d.Label,
                        Description = d.Description,
                        Flag = "dimension",
                        Type = d.DataType, 
                        Expression = ExtractSafeExpression(d.Expression) ?? d.Name,
                        Synonym = d.Synonyms != null ? string.Join(", ", d.Synonyms) : null
                    }));
                }

                // --- MAP MEASURES ---
                if (view.Measures != null)
                {
                    response.Measures.AddRange(view.Measures.Select((m, index) => new Semantic
                    {
                        Id = (index + 1).ToString(),
                        Name = m.Name,
                        Display = m.Label,
                        Description = m.Description,
                        Flag = "measure",
                        Type = m.DataType, 
                        Expression = ExtractSafeExpression(m.Expression) ?? m.Name,
                        Synonym = m.Synonyms != null ? string.Join(", ", m.Synonyms) : null
                    }));
                }

                // --- MAP RELATIONSHIPS ---
                if (view.Relationships != null)
                {
                    
                    var mappedRels = view.Relationships.Select(r => new SemanticRelationshipDto
                    {
                        Name = r.Name,
                        TargetTableId = r.TargetTableId, 
                        Expression = ExtractSafeExpression(r.JoinExpression),
                        Confidence = r.Confidence,
                        Description = r.Description,
                        OverlapScore = r.OverlapScore,
                        Cardinality = r.Cardinality
                    }).ToList();

                    
                    response.Relationships.AddRange(mappedRels);
                }
            }

            return Ok(response);
        }

        // GET: /explorer/{id}/semantics
        [HttpGet("/explorer/{id}/semantics")]
        public async Task<IActionResult> GetExplorerSemantics(long id)
        {
            // 1. Fetch the Explorer entity
            var explorer = await _context.Explorers.FindAsync(id);

            if (explorer == null)
            {
                return NotFound($"Explorer with ID {id} not found.");
            }

            // 2. Check if Semantics exist (JSONB column)
            if (explorer.Semantic == null)
            {
                return NotFound($"No semantics generated for Explorer ID {id}.");
            }

            var response = new SemanticResponse();

            // 3. Map Dimensions
            if (explorer.Semantic.Dimensions != null)
            {
                response.Dimensions.AddRange(explorer.Semantic.Dimensions.Select(d => new Semantic
                {
                    // Id is removed as requested
                    Name = d.Name,
                    Display = d.Label, // Mapping Label -> Display
                    Description = d.Description,
                    Flag = "dimension",
                    Type = d.DataType,
                    Expression = d.Expression ?? d.Name, // Fallback to Name if Expression is null
                    Synonym = d.Synonyms != null ? string.Join(", ", d.Synonyms) : null
                }));
            }

            // 4. Map Measures
            if (explorer.Semantic.Measures != null)
            {
                response.Measures.AddRange(explorer.Semantic.Measures.Select(m => new Semantic
                {
                    // Id is removed as requested
                    Name = m.Name,
                    Display = m.Label, // Mapping Label -> Display
                    Description = m.Description,
                    Flag = "measure",
                    Type = m.DataType,
                    Expression = m.Expression ?? m.Name,
                    Synonym = m.Synonyms != null ? string.Join(", ", m.Synonyms) : null
                }));
            }

            // 5. Explorer semantic layer usually doesn't store relationships explicitly in the JSONB,
            // but if you add them later, map them here.

            return Ok(response);
        }

        /// <summary>
        /// Retrieves the semantic business ontology for a specific product.
        /// Performs a model conversion from the internal Graph storage format to the API DTO format.
        /// </summary>
        /// <param name="id">The Product ID.</param>
        /// <returns>The formatted Ontology JSON.</returns>
        [HttpGet("/products/{id}/ontology")]
        [ProducesResponseType(typeof(OntologyEntitiesGraph), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> GetProductOntology(long id, [FromServices] OntologyGrounding grounding)
        {
            var internalOntology = await _arangoService.GetOntologyByProductIdAsync(id.ToString());

            if (internalOntology == null || internalOntology.Content == null)
                return NotFound($"No active ontology found for Product ID '{id}'. Please run generation first.");

            // Flags attributes that match no real column so reviewers see hallucinated ones.
            var response = await grounding.DecorateAsync(OntologyEditService.ToGraph(internalOntology), internalOntology);

            return Ok(response);
        }

        // ------------------------------------------------------------------ human review & certification

        /// <summary>Save edits to the ontology (whole entity/relationship list plus the version it was based on).</summary>
        [HttpPut("/products/{id}/ontology")]
        public Task<IActionResult> SaveOntology(long id, [FromBody] OntologySaveRequest request, [FromServices] OntologyEditService edits, CancellationToken ct) =>
            RunOntologyEdit("productUpdate", () => edits.SaveAsync(id, request, ct));

        /// <summary>Replace the ontology's decision rules (crew duty limits, driver hours, labor rules).</summary>
        [HttpPut("/products/{id}/ontology/rules")]
        public Task<IActionResult> SaveOntologyRules(long id, [FromBody] OntologyRulesSaveRequest request, [FromServices] OntologyEditService edits, CancellationToken ct) =>
            RunOntologyEdit("productUpdate", () => edits.SaveRulesAsync(id, request, ct));

        /// <summary>Draft decision rules from a company policy document (WorkIQ file or uploaded PDF / Word); nothing is saved.</summary>
        [HttpPost("/products/{id}/ontology/rules/extract")]
        [RequestSizeLimit(40 * 1024 * 1024)]
        public async Task<IActionResult> ExtractPolicyRules(long id, [FromBody] PolicyExtractRequest request, [FromServices] PolicyRuleExtractor extractor, CancellationToken ct)
        {
            if (!ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "products", "productUpdate"))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
            try { return Ok(await extractor.ExtractAsync(id, request, ct)); }
            catch (OntologyEditException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
            catch (ValuePulse.Backend.API.Services.WorkIq.WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        }

        /// <summary>Rule shapes the DecisionIQ solver enforces and the rule packs (FAA Part 117, FMCSA Hours of Service).</summary>
        [HttpGet("/ontology/rule-catalog")]
        public async Task<IActionResult> RuleCatalog([FromServices] ValuePulse.Backend.API.Services.DecisionIq.DecisionIqClient diq, CancellationToken ct)
        {
            try { return Ok(await diq.GetRuleCatalogAsync(ct)); }
            catch (Exception ex) { return StatusCode(StatusCodes.Status502BadGateway, new { message = "The DecisionIQ service is not reachable: " + ex.Message }); }
        }

        /// <summary>Preview building this product's ontology from an ontology file (ValuePulse JSON, Turtle, OWL, JSON-LD).</summary>
        [HttpPost("/products/{id}/ontology/template/preview")]
        public async Task<IActionResult> PreviewOntologyTemplate(long id, [FromBody] OntologyTemplateRequest request, [FromServices] OntologyEditService edits, CancellationToken ct)
        {
            if (!ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "products", "productUpdate"))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
            try { return Ok(await edits.PreviewTemplateAsync(id, request, ct)); }
            catch (OntologyEditException ex) { return StatusCode(ex.Status, new { message = ex.Message, details = ex.Details }); }
        }

        /// <summary>Build this product's ontology from an ontology file on its tables (saved as a draft to review and certify).</summary>
        [HttpPost("/products/{id}/ontology/template/apply")]
        public Task<IActionResult> ApplyOntologyTemplate(long id, [FromBody] OntologyTemplateRequest request, [FromServices] OntologyEditService edits, CancellationToken ct) =>
            RunOntologyEdit("productUpdate", () => edits.ApplyTemplateAsync(id, request, ct));

        /// <summary>Mark entities as reviewed (or not reviewed).</summary>
        [HttpPost("/products/{id}/ontology/review")]
        public Task<IActionResult> ReviewOntology(long id, [FromBody] OntologyReviewRequest request, [FromServices] OntologyEditService edits, CancellationToken ct) =>
            RunOntologyEdit("productUpdate", () => edits.ReviewAsync(id, request, ct));

        /// <summary>Certify the ontology: every entity reviewed and validation passes.</summary>
        [HttpPost("/products/{id}/ontology/certify")]
        public Task<IActionResult> CertifyOntology(long id, [FromBody] OntologyVersionRequest request, [FromServices] OntologyEditService edits, CancellationToken ct) =>
            RunOntologyEdit("productCertify", () => edits.CertifyAsync(id, request, ct));

        /// <summary>Return a certified ontology to draft so it can be changed.</summary>
        [HttpPost("/products/{id}/ontology/uncertify")]
        public Task<IActionResult> UncertifyOntology(long id, [FromBody] OntologyVersionRequest request, [FromServices] OntologyEditService edits, CancellationToken ct) =>
            RunOntologyEdit("productCertify", () => edits.UncertifyAsync(id, request, ct));

        private async Task<IActionResult> RunOntologyEdit(string permission, Func<Task<OntologyEntitiesGraph>> action)
        {
            if (!ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "products", permission))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
            try
            {
                return Ok(await action());
            }
            catch (OntologyEditException ex)
            {
                return StatusCode(ex.Status, new { message = ex.Message, details = ex.Details });
            }
        }

        [HttpGet("/products/{id}/ontology/graph")]
        [ProducesResponseType(typeof(OntologyGraphResponseDto), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> GetOntologyGraph(long id)
        {
            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            var response = await _graphExplorer.GetFullGraphAsync(id.ToString());
            return Ok(response);
        }

        [HttpPost("/products/{id}/ontology/graph/traverse")]
        [ProducesResponseType(typeof(GraphTraverseResponseDto), 200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> TraverseOntologyGraph(long id, [FromBody] GraphTraverseRequest request)
        {
            if (string.IsNullOrWhiteSpace(request?.ConceptId))
                return BadRequest("conceptId is required.");

            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                var response = await _graphExplorer.TraverseAsync(id.ToString(), request);
                return Ok(response);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpPost("/products/{id}/ontology/graph/query")]
        [ProducesResponseType(typeof(GraphQueryResponseDto), 200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> QueryOntologyGraph(long id, [FromBody] GraphQueryRequest request, [FromQuery] int limit = 50)
        {
            if (string.IsNullOrWhiteSpace(request?.Query))
                return BadRequest("query is required.");

            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                var response = await _graphExplorer.QueryAsync(id.ToString(), request.Query, limit);
                return Ok(response);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpGet("/products/{id}/ontology/graph/concept/{conceptKey}")]
        [ProducesResponseType(typeof(ConceptDetailDto), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> GetConceptDetail(long id, string conceptKey)
        {
            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                var detail = await _graphExplorer.GetConceptDetailAsync(id.ToString(), conceptKey);
                if (detail == null)
                    return NotFound($"Concept '{conceptKey}' not found.");
                return Ok(detail);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        /// <summary>
        /// The engine the person picked for this ontology (?engine=key): data is read from the Iceberg tables by that
        /// engine instead of the source. Absent or "source" = compute pushdown on the source (the default).
        /// </summary>
        private void UseEngine()
        {
            var e = Request.Query["engine"].ToString();
            _graphExplorer.EngineKey = string.IsNullOrWhiteSpace(e) || e == "source" ? null : e;
        }

        /// <summary>Which columns join two entities, judged by how many values match in the data (relationship editor).</summary>
        [HttpGet("/products/{id}/ontology/joins/suggest")]
        public async Task<IActionResult> SuggestJoins(long id, [FromQuery] string source, [FromQuery] string target, CancellationToken ct)
        {
            UseEngine();
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target)) return BadRequest(new { error = "source and target are required" });
            return Ok(await _graphExplorer.SuggestJoinsAsync(id.ToString(), source, target, ct));
        }

        /// <summary>Engines whose Iceberg catalog serves this product's data (the Ontology engine choice).</summary>
        [HttpGet("/products/{id}/ontology/engines")]
        public async Task<IActionResult> OntologyEngines(long id, [FromServices] ValuePulse.Backend.API.Services.Engines.ComposableEngineService engines, CancellationToken ct)
        {
            var ontology = await _arangoService.GetOntologyByProductIdAsync(id.ToString());
            var tableId = ontology?.Content?.Entities?.SelectMany(e => e.MappedTableIds ?? new()).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            if (tableId == null) return Ok(Array.Empty<object>());
            try { return Ok(await engines.AvailableForTableAsync(tableId.Split('/').Last(), ct)); }
            catch (Exception) { return Ok(Array.Empty<object>()); }
        }

        [HttpGet("/products/{id}/ontology/data/{key}")]
        [ProducesResponseType(typeof(CollectionApiResponse<OntologyItemRow>), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> GetOntologyData(long id, string key, [FromQuery] string concept = null, [FromQuery] string item = null, [FromQuery] int skip = 0, [FromQuery] int limit = 50)
        {
            UseEngine();
            var ontology = await _arangoService.GetOntologyByProductIdAsync(id.ToString());
            if (ontology?.Content == null)
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                var (rows, total, notice) = await _graphExplorer.GetConceptDataAsync(id.ToString(), key, concept, item, skip, limit);
                if (rows == null)
                    return NotFound($"Concept '{key}' not found.");

                // Same shape as CollectionApiResponse, plus meta.notice explaining empty/ambiguous linked lists.
                return Ok(new
                {
                    meta = new { total = (int)total, limit, skip, notice },
                    data = rows
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        /// <summary>
        /// Answers a business question as an investigation path through the ontology
        /// (e.g. disruptions at SLC → flights hit → bookings → passengers) with counts,
        /// measures, breakdowns and examples per step, plus a business-ready summary.
        /// </summary>
        [HttpPost("/products/{id}/ontology/investigate")]
        [ProducesResponseType(typeof(InvestigationResult), 200)]
        public async Task<IActionResult> InvestigateOntology(long id, [FromBody] InvestigationRequest request, CancellationToken ct)
        {
            UseEngine();
            try
            {
                return Ok(await _graphExplorer.InvestigateAsync(id.ToString(), request, ct));
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        /// <summary>Pages through the full list behind one investigation step (opens it like the Data tab).</summary>
        [HttpGet("/products/{id}/ontology/investigations/{investigation}/steps/{step:int}")]
        public async Task<IActionResult> GetInvestigationStep(long id, string investigation, int step, [FromQuery] int skip = 0, [FromQuery] int limit = 50)
        {
            UseEngine();
            var (rows, total, notice) = await _graphExplorer.GetInvestigationStepRowsAsync(id.ToString(), investigation, step, skip, limit);
            if (rows == null)
                return notice != null ? StatusCode(StatusCodes.Status410Gone, new { message = notice.Message, meta = new { notice } }) : NotFound();
            return Ok(new { meta = new { total = (int)total, limit, skip, notice }, data = rows });
        }

        [HttpGet("/products/{id}/ontology/graph/{key}")]
        [ProducesResponseType(typeof(OntologyItemsGraph), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> GetOntologyGraphByKey(
            long id,
            string key,
            [FromQuery] string query = null,
            [FromQuery] int limitroot = 10,
            [FromQuery] int limitbranch = 10,
            [FromQuery] string summary = "ai")
        {
            UseEngine();
            var ontology = await _arangoService.GetOntologyByProductIdAsync(id.ToString());
            if (ontology?.Content == null)
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                var wantsSummary = !string.Equals(summary, "none", StringComparison.OrdinalIgnoreCase);
                var result = await _graphExplorer.GetConceptGraphAsync(id.ToString(), key, query, limitroot, limitbranch, includeScope: wantsSummary);
                if (result == null)
                    return NotFound($"Concept '{key}' not found.");

                if (!string.Equals(summary, "none", StringComparison.OrdinalIgnoreCase))
                {
                    var summaryText = await GenerateGraphSummaryAsync(result, ontology.Content, key, query, summary);
                    result.Summary = summaryText;
                }

                return Ok(result);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        private async Task<string> GenerateGraphSummaryAsync(OntologyItemsGraph graph, BusinessOntology content, string key, string query, string mode)
        {
            var markdownFallback = BuildSimpleGraphSummary(graph, content, key, query);

            if (!string.Equals(mode, "ai", StringComparison.OrdinalIgnoreCase) || _openAIService == null)
                return markdownFallback;

            try
            {
                var payload = BuildGraphNarrativePayload(graph, content, key, query);
                var physicsJson = JsonSerializer.Serialize(payload, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = false
                });

                var rootName = ResolveEntityName(content, key);
                var prompt = BuildGraphNarrativePrompt(rootName, query, physicsJson);
                var response = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "ontology-graph-summary", ComponentName = "Ontology Graph Summary", TierKey = "tier2" });
                var clean = StripCodeFences(response);

                return string.IsNullOrWhiteSpace(clean) ? markdownFallback : clean;
            }
            catch
            {
                return markdownFallback;
            }
        }

        private static string BuildSimpleGraphSummary(OntologyItemsGraph graph, BusinessOntology content, string key, string query)
        {
            var rootName = ResolveEntityName(content, key);
            if (graph?.Nodes == null || !graph.Nodes.Any())
                return string.IsNullOrWhiteSpace(query)
                    ? $"No {rootName} data was found."
                    : $"Nothing in the {rootName} data matches “{query}”.";

            var scope = graph.Scope;
            var sb = new System.Text.StringBuilder();
            if (scope?.Total is long total && total > scope.Shown)
                sb.Append($"**{total:N0} {rootName}** match. Showing {scope.Shown} examples.");
            else
                sb.Append($"**{graph.Nodes.Count(n => ResolveEntityName(content, n.Entity) == rootName):N0} {rootName}** match.");

            foreach (var b in scope?.Breakdowns ?? new())
                sb.Append($"\n\n**By {b.Attribute}:** " + string.Join(", ", b.Values.Select(v => $"{v.Value} {v.Count:N0}")));
            return sb.ToString();
        }

        private static string ResolveEntityName(BusinessOntology content, string idOrKey)
        {
            if (string.IsNullOrWhiteSpace(idOrKey)) return idOrKey;
            var entities = content?.Entities ?? new List<BusinessEntity>();
            var match = entities.FirstOrDefault(e =>
                string.Equals(e.Id, idOrKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.ShortId, idOrKey, StringComparison.OrdinalIgnoreCase));
            return match?.Name ?? idOrKey;
        }

        private const int MaxNarrativeExamples = 10;

        /// <summary>
        /// What the summary is written from: the question, the FULL answer size and breakdowns
        /// (graph.Scope, counted in the database), and concrete examples -- each root item with
        /// the business facts it is linked to (its disruption, route, aircraft...). Deliberately
        /// no graph structure (degrees, edge counts): those produced "most connected entity"
        /// prose that means nothing to a business reader.
        /// </summary>
        private static object BuildGraphNarrativePayload(OntologyItemsGraph graph, BusinessOntology content, string key, string query)
        {
            var entities = content?.Entities ?? new List<BusinessEntity>();
            var entityById = entities.Where(e => e.Id != null).ToDictionary(e => e.Id, e => e, StringComparer.OrdinalIgnoreCase);
            var rootEntity = entities.FirstOrDefault(e =>
                string.Equals(e.Id, key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.ShortId, key, StringComparison.OrdinalIgnoreCase));
            var nodes = graph.Nodes ?? new List<OntologyItemNode>();
            var nodeByKey = nodes.GroupBy(n => n.Key).ToDictionary(g => g.Key, g => g.First());
            var edges = graph.Edges ?? new List<OntologyEdge>();

            Dictionary<string, object> Facts(OntologyItemNode n, int max = 6)
            {
                var facts = new Dictionary<string, object>();
                if (!entityById.TryGetValue(n.Entity ?? "", out var ent)) return facts;
                var attrs = ent.KeyAttributes ?? new List<EntityAttribute>();
                for (int i = 0; i < attrs.Count && i < (n.Values?.Count ?? 0) && facts.Count < max; i++)
                {
                    var v = n.Values[i];
                    if (v != null && !string.IsNullOrWhiteSpace(v.ToString())) facts[attrs[i].Name] = v;
                }
                return facts;
            }

            string RelationText(OntologyEdge e)
            {
                var src = nodeByKey.TryGetValue(e.Source, out var sn) && entityById.TryGetValue(sn.Entity ?? "", out var se) ? se.Name : "?";
                var tgt = nodeByKey.TryGetValue(e.Target, out var tn) && entityById.TryGetValue(tn.Entity ?? "", out var te) ? te.Name : "?";
                return $"{src} {e.Label?.Replace('_', ' ').ToLowerInvariant()} {tgt}";
            }

            var roots = nodes.Where(n => rootEntity != null && string.Equals(n.Entity, rootEntity.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            var examples = roots.Take(MaxNarrativeExamples).Select(r =>
            {
                var linked = edges
                    .Where(e => e.Source == r.Key || e.Target == r.Key)
                    .Select(e => (Edge: e, Other: nodeByKey.TryGetValue(e.Source == r.Key ? e.Target : e.Source, out var o) ? o : null))
                    .Where(x => x.Other != null)
                    .GroupBy(x => x.Other.Entity)
                    .Select(g =>
                    {
                        var name = entityById.TryGetValue(g.Key ?? "", out var oe) ? oe.Name : g.Key;
                        var items = g.Select(x => x.Other).DistinctBy(o => o.Key).ToList();
                        return new
                        {
                            What = name,
                            Relationship = RelationText(g.First().Edge),
                            Count = items.Count,
                            // A few is a detail; many is a number (5 bookings, not 5 lines of bookings).
                            Items = items.Count <= 3 ? items.Select(o => Facts(o, 5)).ToList() : null,
                        };
                    })
                    .ToList();
                return new { Facts = Facts(r), Linked = linked };
            }).ToList();

            var scope = graph.Scope;
            return new
            {
                Question = string.IsNullOrWhiteSpace(query) ? null : query,
                Subject = new { Name = rootEntity?.Name ?? key, rootEntity?.Description },
                Answer = new
                {
                    // Counted in the database over everything that matches -- the real size of the answer.
                    TotalMatching = scope?.Total,
                    ExamplesShown = examples.Count,
                    ExamplesAreTheWholeAnswer = scope?.Total is long t && t <= examples.Count,
                    Breakdowns = scope?.Breakdowns?.Select(b => new
                    {
                        b.Attribute,
                        Values = b.Values.Select(v => new { v.Value, v.Count }),
                    }),
                },
                Examples = examples,
            };
        }

        private static string BuildGraphNarrativePrompt(string rootName, string query, string factsJson)
        {
            var ask = string.IsNullOrWhiteSpace(query)
                ? $"The user opened {rootName} without a question. Give them the most useful business overview."
                : $"The user asked: \"{query}\" (about {rootName}). Answer exactly that.";

            return $@"You are a senior business analyst answering a colleague in an operations team.
They are not technical. They want the answer, the numbers that matter, and what to do next.

# THE ASK
{ask}

# FACTS (the only source of truth — use nothing else)
- Answer.TotalMatching: how many {rootName} match in the full database. Null means unknown.
- Answer.Breakdowns: how that full set splits (e.g. by Status), counted in the database.
- Examples: up to {MaxNarrativeExamples} concrete {rootName} items with their own facts and what they are linked to
  (e.g. the disruption behind a flight). Examples are a SAMPLE unless Answer.ExamplesAreTheWholeAnswer is true.

# WRITE EXACTLY THIS (Markdown, no code fences, under 180 words)
**Answer:** one or two sentences that directly answer the ask with the headline number from Answer.TotalMatching
and the most important split from Answer.Breakdowns (e.g. ""1,240 orders shipped late last month: 860 by 1-2 days, 310 by 3-7 days and 70 by more than a week."").
If TotalMatching is null, say how many examples you can see and that this is a sample — never imply it is everything.

**What stands out**
- 2 to 3 bullets. Each is one concrete, useful fact drawn from the examples or breakdowns (a severe event, a date
  cluster, a cause, an affected route), with its number. Mention the business consequence (cancellations, delays, passengers).

**Examples**
A Markdown table of up to 6 examples with 3-5 business columns that answer the ask (for flights with disruptions:
Flight, Date, Route, Status, Disruption). Put the linked fact that the ask is about in its own column.
Use human values only: flight numbers, routes, airport names, dates written like Jan 8, 2024.

**Next:** one sentence with a concrete next step, then 2 follow-up questions in italics the user could ask.

# RULES
- Use only numbers that appear in FACTS. Never estimate, never add numbers together unless you show the parts.
- Plain business language. NEVER use these words: record, records, instance, node, edge, link, links, linked,
  connection, connections, connected, entity, entities, concept, graph, view, dataset, sample size, payload, JSON.
- Never call anything ""most connected"". Never mention internal ids or keys (e.g. FLT-0000004, DIS-00021, BKG-...).
- Never claim something is the only one, all of them, or complete unless ExamplesAreTheWholeAnswer is true.
- If the facts do not answer the ask, say so in the first sentence and say what is available instead.

# FACTS
{factsJson}
";
        }

        private static string StripCodeFences(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return raw;
            return raw.Replace("```markdown", "")
                      .Replace("```json", "")
                      .Replace("```", "")
                      .Trim();
        }

        /// <summary>
        /// Exports the ontology for a specific product in standard W3C format (Turtle, OWL, or JSON-LD).
        /// </summary>
        /// <param name="id">The Product ID.</param>
        /// <param name="format">Export format: ttl (default), owl, jsonld.</param>
        /// <returns>The ontology serialized in the requested format.</returns>
        [HttpGet("/products/{id}/ontology/export")]
        [ProducesResponseType(typeof(string), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> ExportOntology(long id, [FromQuery] string format = "ttl")
        {
            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            var result = await _ontologySerialization.ExportAsync(id.ToString(), format);
            var contentType = format?.ToLowerInvariant() switch
            {
                "owl" or "rdfxml" => "application/rdf+xml",
                "jsonld" or "json-ld" => "application/ld+json",
                "vp" or "json" or "valuepulse" => "application/json",
                _ => "text/turtle"
            };

            return Content(result, contentType);
        }

        /// <summary>
        /// Imports an ontology from Turtle/OWL data for a specific product.
        /// </summary>
        /// <param name="id">The Product ID.</param>
        /// <param name="request">The import request containing the Turtle/OWL data.</param>
        /// <returns>Import result with counts.</returns>
        [HttpPost("/products/{id}/ontology/import")]
        [ProducesResponseType(typeof(OntologyImportResult), 200)]
        [ProducesResponseType(400)]
        public async Task<IActionResult> ImportOntology(long id, [FromBody] OntologyImportRequest request)
        {
            if (string.IsNullOrWhiteSpace(request?.Data))
                return BadRequest("Ontology data is required.");

            var result = await _ontologySerialization.ImportAsync(id.ToString(), request.Data);
            if (!result.Success)
                return BadRequest(result);

            return Ok(result);
        }

        /// <summary>
        /// Executes a SPARQL query against the ontology graph.
        /// </summary>
        /// <param name="id">The Product ID.</param>
        /// <param name="request">The SPARQL query request.</param>
        /// <returns>SPARQL results in JSON format.</returns>
        [HttpPost("/products/{id}/ontology/sparql")]
        [ProducesResponseType(typeof(SparqlQueryResult), 200)]
        [ProducesResponseType(400)]
        public async Task<IActionResult> ExecuteSparql(long id, [FromBody] SparqlQueryRequest request)
        {
            if (string.IsNullOrWhiteSpace(request?.Query))
                return BadRequest("SPARQL query is required.");

            // only the parsed and re-written query is run, never the raw text (see SparqlGuard.Prepare)
            var (query, refused) = ValuePulse.Backend.API.Services.GovernanceGraph.SparqlGuard.Prepare(request.Query);
            if (refused != null || query == null)
                return BadRequest(new { error = refused ?? "The query could not be read." });

            var services = HttpContext.RequestServices;
            var me = services.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
            var graph = services.GetRequiredService<ValuePulse.Backend.API.Services.GovernanceGraph.GovernanceGraphService>();
            try
            {
                VDS.RDF.Query.SparqlResultSet? resultSet = null;
                try { resultSet = await graph.SparqlAsync(me.CompanyId, me.UserId, id, query, User, HttpContext.RequestAborted); }
                catch (HttpRequestException) { /* the sidecar went away: memory answers */ }
                var source = resultSet == null ? "memory" : "sidecar";
                resultSet ??= await _ontologySparql.ExecuteQueryAsync(id.ToString(), query);
                const int limit = ValuePulse.Backend.API.Services.GovernanceGraph.SparqlGuard.RowLimit;
                var response = new SparqlQueryResult
                {
                    Variables = resultSet.Variables.ToList(),
                    Results = resultSet.Take(limit).Select(r => r.Variables.ToDictionary(
                        v => v,
                        v => r.HasBoundValue(v) ? r[v]?.ToString() ?? "" : ""
                    )).ToList()
                };
                Response.Headers["X-Graph-Source"] = source;
                if (resultSet.Count > limit) Response.Headers["X-Graph-Truncated"] = $"first {limit} rows";
                await services.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog>()
                    .WriteAsync(me.CompanyId, "Product", id.ToString(), me.UserId, "graph.sparql", true, source,
                        detail: request.Query.Length > 200 ? request.Query[..200] + "…" : request.Query, collapse: false);

                return Ok(response);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpPost("/products/{id}/ontology/validate")]
        [ProducesResponseType(typeof(ShaclValidationReport), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> ValidateOntology(long id)
        {
            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                var report = await _ontologyShacl.ValidateAsync(id.ToString());
                return Ok(report);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpPost("/products/{id}/ontology/reason")]
        [ProducesResponseType(typeof(ReasoningResult), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> RunReasoning(long id, [FromQuery] string tier = "all")
        {
            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                ReasoningResult result = tier?.ToLowerInvariant() switch
                {
                    "a" => await _ontologyReasoning.RunTierAAsync(id.ToString()),
                    "b" => await _ontologyReasoning.RunTierBAsync(id.ToString()),
                    _ => await _ontologyReasoning.RunReasoningAsync(id.ToString())
                };
                // with the sidecar up, the whole-product run also carries the rule engine's facts, each naming its rule
                if (string.IsNullOrEmpty(tier) || tier.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    var me = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
                    var graph = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.GovernanceGraph.GovernanceGraphService>();
                    try
                    {
                        if (await graph.ReasonAsync(me.CompanyId, me.UserId, id, User, HttpContext.RequestAborted) is { } made)
                        {
                            result.DerivedEdges.AddRange(made.Select(i => new DerivedEdge
                            {
                                From = i.Fact.S, To = i.Fact.O.Value, EdgeCollection = "GovernanceRule",
                                Label = $"{i.Rule}: {i.Fact.P.Split('#').Last()}", Inferred = true,
                            }));
                            result.DerivedTriplesCount += made.Count;
                            result.Summary = $"{result.Summary} {made.Count} facts inferred by the governance rules.".Trim();
                        }
                    }
                    catch (HttpRequestException) { /* the sidecar went away: today's result stands */ }
                }
                return Ok(result);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpGet("/products/{id}/ontology/constraints")]
        [ProducesResponseType(typeof(List<OntologyConstraintDto>), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> GetConstraints(long id)
        {
            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            var constraints = await _ontologyShacl.GetConstraintsAsync(id.ToString());
            var dtos = constraints.Select(c => new OntologyConstraintDto
            {
                Key = c.Key,
                TargetClassIri = c.TargetClassIri,
                PropertyIri = c.PropertyIri,
                ConstraintType = c.ConstraintType,
                MinCount = c.MinCount,
                MaxCount = c.MaxCount,
                MinInclusive = c.MinInclusive,
                MaxInclusive = c.MaxInclusive,
                Pattern = c.Pattern,
                Severity = c.Severity,
                Source = c.Source,
                SourceRuleId = c.SourceRuleId
            }).ToList();

            return Ok(dtos);
        }

        [HttpPost("/products/{id}/ontology/constraints/generate")]
        [ProducesResponseType(typeof(List<OntologyConstraintDto>), 200)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> GenerateConstraints(long id)
        {
            var concepts = await _arangoService.GetOntologyConceptsByProductIdAsync(id.ToString());
            if (!concepts.Any())
                return NotFound($"No ontology found for Product ID '{id}'.");

            try
            {
                var constraints = await _ontologyShacl.GenerateConstraintsFromDqRulesAsync(id.ToString());
                var dtos = constraints.Select(c => new OntologyConstraintDto
                {
                    Key = c.Key,
                    TargetClassIri = c.TargetClassIri,
                    PropertyIri = c.PropertyIri,
                    ConstraintType = c.ConstraintType,
                    MinCount = c.MinCount,
                    MaxCount = c.MaxCount,
                    MinInclusive = c.MinInclusive,
                    MaxInclusive = c.MaxInclusive,
                    Pattern = c.Pattern,
                    Severity = c.Severity,
                    Source = c.Source,
                    SourceRuleId = c.SourceRuleId
                }).ToList();

                return Ok(dtos);
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpPost("regenerate-all")]
        public IActionResult RegenerateAllSemanticViews()
        {
            var jobId = System.Guid.NewGuid().ToString();
            _jobStatuses[jobId] = ("Pending", null);

            _queue.QueueBackgroundWorkItem(async (sp, token) =>
            {
                _jobStatuses[jobId] = ("Processing", null);

                try
                {
                    // Resolve the service inside the background thread
                    var service = sp.GetRequiredService<ISemanticViewService>();

                    // Call the new method we created to process all tables with HasSemantic=true
                    await service.RegenerateAllActiveViewsAsync();

                    _jobStatuses[jobId] = ("Completed", "All active views have been regenerated successfully.");
                }
                catch (System.Exception ex)
                {
                    _jobStatuses[jobId] = ("Failed", ex.Message);
                }
            });

            return Accepted(new
            {
                JobId = jobId,
                Message = "Mass regeneration started. Check status via the job URL.",
                StatusUrl = $"/semantic-views/jobs/{jobId}"
            });
        }

        public class CreateViewRequest
        {
            public string TableId { get; set; }
            public List<ColumnVertex> EnrichedColumns { get; set; }
        }

        /// <summary>
        /// Helper to extract the actual SQL/Value if the Expression is stored as a JSON string.
        /// Checks keys: "value", "sql", "expression", "text".
        /// </summary>
        private string ExtractSafeExpression(string rawExpression)
        {
            if (string.IsNullOrWhiteSpace(rawExpression)) return null;

            var trimmed = rawExpression.Trim();

            // Only attempt JSON parsing if it looks like an object
            if (trimmed.StartsWith("{") && trimmed.EndsWith("}"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(trimmed);
                    var root = doc.RootElement;

                    // Priority order for extraction keys
                    if (root.TryGetProperty("value", out var val)) return val.ToString();
                    if (root.TryGetProperty("sql", out var sql)) return sql.ToString();
                    if (root.TryGetProperty("expression", out var expr)) return expr.ToString();
                    if (root.TryGetProperty("text", out var txt)) return txt.ToString();
                }
                catch
                {
                    // If parsing fails, it's likely just a SQL string that happens to start with {
                    // Return original string safely.
                }
            }

            // Return the raw string if it wasn't JSON
            return rawExpression;
        }

        public class OntologyImportRequest
        {
            public string Data { get; set; } = string.Empty;
        }

        public class SparqlQueryRequest
        {
            public string Query { get; set; } = string.Empty;
        }

        public class SparqlQueryResult
        {
            public List<string> Variables { get; set; } = new();
            public List<Dictionary<string, string>> Results { get; set; } = new();
        }

        public class OntologyConstraintDto
        {
            public string Key { get; set; }
            public string TargetClassIri { get; set; }
            public string PropertyIri { get; set; }
            public string ConstraintType { get; set; }
            public int? MinCount { get; set; }
            public int? MaxCount { get; set; }
            public double? MinInclusive { get; set; }
            public double? MaxInclusive { get; set; }
            public string Pattern { get; set; }
            public string Severity { get; set; }
            public string Source { get; set; }
            public string SourceRuleId { get; set; }
        }
    }
}