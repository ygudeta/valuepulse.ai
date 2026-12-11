using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;
using Valuepulse.Backend.Agents.Tools.Helpers;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologyAgent
    {
        Task<OntologyGenerationResult> ExecuteAsync(string productId, List<string> repositoryIds);
    }

    public class OntologyAgent : IOntologyAgent
    {
        private readonly OpenAIService _openAi;
        private readonly ArangoGraphService _arango;
        private readonly OntologyPersistService _persistService;
        private readonly IOntologyIriService _iriService;
        private readonly OntologyGrounding _grounding;
        private readonly ILogger<OntologyAgent> _logger;
        private readonly AiModelRequestContext _llmContext;

        private static readonly string[] _colorPalette = new[]
        {
            "#3B82F6", "#EF4444", "#10B981", "#F59E0B", "#8B5CF6",
            "#EC4899", "#F97316", "#14B8A6", "#6366F1", "#84CC16"
        };

        private static readonly string CompactIconList = IconLibrary.GetCompactIconListForPrompt();

        public OntologyAgent(
            OpenAIService openAi,
            ArangoGraphService arango,
            OntologyPersistService persistService,
            IOntologyIriService iriService,
            IConfiguration configuration,
            OntologyGrounding grounding,
            ILogger<OntologyAgent> logger)
        {
            _grounding = grounding;
            _openAi = openAi;
            _arango = arango;
            _persistService = persistService;
            _iriService = iriService;
            _logger = logger;

            // Model is chosen by Ai:Routing (component "ontology-agent", tier1) or the company's AI Models settings.
            _llmContext = new AiModelRequestContext
            {
                ComponentId = "ontology-agent",
                ComponentName = "Ontology Agent",
                TierKey = "tier1",
            };

            _logger.LogInformation("OntologyAgent uses AI component {Component} ({Tier}).", _llmContext.ComponentId, _llmContext.TierKey);
        }

        public async Task<OntologyGenerationResult> ExecuteAsync(string productId, List<string> repositoryIds)
        {
            _logger.LogInformation("OntologyAgent started for Product {ProductId} with {Count} tables.", productId, repositoryIds.Count);

            var schemaContext = await LoadSchemaContextAsync(repositoryIds);
            if (!schemaContext.Any())
            {
                _logger.LogWarning("No schema context for Product {ProductId}. Aborting.", productId);
                return new OntologyGenerationResult();
            }

            var inputTableCount = schemaContext.Count;

            // Data-validated (proven) table pairs from the SemanticViews. Used to
            // ground relationship discovery so the ontology only declares joins that
            // are physically realizable in the data.
            var joinablePairs = BuildJoinableTablePairs(schemaContext);

            DiscoveredConceptsResponse conceptsResponse = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                conceptsResponse = await DiscoverClassesAsync(schemaContext, inputTableCount, productId);
                var validation = ValidateConcepts(conceptsResponse, inputTableCount);
                if (validation.IsValid)
                    break;

                _logger.LogWarning("Concept discovery attempt {Attempt} failed validation: {Errors}",
                    attempt + 1, string.Join("; ", validation.Errors));

                if (attempt == 2)
                    _logger.LogWarning("Max retries reached for concept discovery. Proceeding with best effort.");
            }

            var concepts = MapToDiscoveredConcepts(conceptsResponse.Concepts);
            var typeColors = BuildTypeColorMap(concepts);

            // Concept pairs that have at least one proven join between their tables.
            // Fed to the LLM so it only proposes relationships backed by real joins.
            var joinableConceptPairs = BuildJoinableConceptPairs(concepts, joinablePairs);

            DiscoveredRelationshipsResponse relationshipsResponse = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                relationshipsResponse = await DiscoverRelationshipsAsync(concepts, joinableConceptPairs, productId);
                var validation = ValidateRelationships(relationshipsResponse, concepts);
                if (validation.IsValid)
                    break;

                _logger.LogWarning("Relationship discovery attempt {Attempt} failed validation: {Errors}",
                    attempt + 1, string.Join("; ", validation.Errors));

                if (attempt == 2)
                    _logger.LogWarning("Max retries reached for relationship discovery. Proceeding with best effort.");
            }

            var relationships = MapToDiscoveredRelationships(relationshipsResponse.Relations);

            // POST-FILTER: keep only relationships backed by a proven physical join.
            // Safety valve: if no proven joins were available at all (e.g. SemanticView
            // relationship discovery hasn't run yet), skip filtering to avoid wiping the
            // ontology — better to emit unverified relationships than none.
            if (joinablePairs.Count > 0)
            {
                var before = relationships.Count;
                relationships = FilterToPhysicallyJoinable(relationships, concepts, joinablePairs);
                _logger.LogInformation("Post-filtered relationships to proven joins: {Kept}/{Total} kept for Product {ProductId}.",
                    relationships.Count, before, productId);
            }
            else
            {
                _logger.LogWarning("No proven SemanticView joins found for Product {ProductId}; skipping physical-join filter.", productId);
            }

            await EnrichAttributesAsync(concepts, relationships, schemaContext, productId);

            // GUARDRAIL: the LLM's attributes are proposals. Keep only those that resolve to a
            // real column of the concept's table, pinned to that column; drop the rest.
            await GroundAttributesAsync(concepts, productId);

            var result = new OntologyGenerationResult
            {
                Domain = conceptsResponse.PrimaryDomain ?? "General",
                BusinessDescription = conceptsResponse.BusinessDescription,
                TypeDefinitions = conceptsResponse.TypeDefinitions ?? new Dictionary<string, string>(),
                Concepts = concepts,
                Relationships = relationships,
                TypeColors = typeColors
            };

            _logger.LogInformation(
                "OntologyAgent completed for Product {ProductId}: {ConceptCount} concepts, {RelCount} relationships.",
                productId, result.Concepts.Count, result.Relationships.Count);

            return result;
        }

        private async Task<List<SchemaTableContext>> LoadSchemaContextAsync(List<string> repositoryIds)
        {
            var views = new List<SemanticViewVertex>();
            foreach (var repoId in repositoryIds)
            {
                var tableId = repoId.StartsWith("Table/") ? repoId : $"Table/{repoId}";
                var viewList = await _arango.GetSemanticViewsByTableIdAsync(tableId);
                if (viewList != null)
                    views.AddRange(viewList);
            }

            return views
                .GroupBy(v => v.TableId)
                .Select(g =>
                {
                    var v = g.First();
                    return new SchemaTableContext
                    {
                        Id = v.TableId,
                        Name = v.Label ?? v.Provenance?.SourceTable ?? v.TableId,
                        Description = v.Description,
                        Attributes = v.Dimensions?.Take(80).Select(d => new SchemaAttr { Name = d.Name, DataType = NormalizeColumnType(d.DataType), Label = d.Label }).ToList() ?? new(),
                        ColumnNameSample = v.Dimensions?.Select(d => d.Name.ToLower()).Take(30).ToList() ?? new(),
                        JoinTargetTableIds = v.Relationships
                            ?.Where(r => !string.IsNullOrWhiteSpace(r.TargetTableId))
                            .Select(r => r.TargetTableId).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new()
                    };
                })
                .ToList();
        }

        private async Task<DiscoveredConceptsResponse> DiscoverClassesAsync(List<SchemaTableContext> schema, int inputCount, string productId)
        {
            var schemaJson = JsonSerializer.Serialize(schema);
            var prompt = BuildClassDiscoveryPrompt(schemaJson, inputCount);

            var raw = await _openAi.GetChatCompletionAsync(prompt, _llmContext);
            var json = ExtractJsonBlock(raw);

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };
            var response = JsonSerializer.Deserialize<DiscoveredConceptsResponse>(json, options);

            if (response?.Concepts == null)
            {
                _logger.LogWarning("LLM returned null concepts for Product {ProductId}.", productId);
                return new DiscoveredConceptsResponse { Concepts = new List<DiscoveredConceptAi>() };
            }

            _logger.LogInformation("Class discovery: {Count} concepts for Product {ProductId} (input: {InputCount}).",
                response.Concepts.Count, productId, inputCount);

            return response;
        }

        private async Task<DiscoveredRelationshipsResponse> DiscoverRelationshipsAsync(List<DiscoveredConcept> concepts, List<string> joinableConceptPairs, string productId)
        {
            var conceptsJson = JsonSerializer.Serialize(concepts.Select(c => new { c.Name, c.Description, c.Type, c.ParentConcept, c.SourceTableIds }));
            var prompt = BuildRelationshipDiscoveryPrompt(conceptsJson, concepts.Count, joinableConceptPairs);

            var raw = await _openAi.GetChatCompletionAsync(prompt, _llmContext);
            var json = ExtractJsonBlock(raw);

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };
            var response = JsonSerializer.Deserialize<DiscoveredRelationshipsResponse>(json, options);

            if (response?.Relations == null)
            {
                _logger.LogWarning("LLM returned null relationships for Product {ProductId}.", productId);
                return new DiscoveredRelationshipsResponse { Relations = new List<DiscoveredRelationshipAi>() };
            }

            _logger.LogInformation("Relationship discovery: {Count} relationships for Product {ProductId}.",
                response.Relations.Count, productId);

            return response;
        }

        private async Task EnrichAttributesAsync(List<DiscoveredConcept> concepts, List<DiscoveredRelationship> relationships, List<SchemaTableContext> schema, string productId)
        {
            var conceptsJson = JsonSerializer.Serialize(concepts.Select(c => new { c.Name, c.Description, c.Type, c.SourceTableIds }));
            var schemaJson = JsonSerializer.Serialize(schema);
            var prompt = BuildAttributeExtractionPrompt(conceptsJson, schemaJson);

            try
            {
                var raw = await _openAi.GetChatCompletionAsync(prompt, _llmContext);
                var json = ExtractJsonBlock(raw);

                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };
                var enrichment = JsonSerializer.Deserialize<AttributeEnrichmentResponse>(json, options);

                if (enrichment?.Concepts != null)
                {
                    foreach (var enriched in enrichment.Concepts)
                    {
                        var concept = concepts.FirstOrDefault(c =>
                            string.Equals(c.Name, enriched.Name, StringComparison.OrdinalIgnoreCase));
                        if (concept != null && enriched.Attributes?.Any() == true)
                        {
                            concept.Attributes = enriched.Attributes.Select(a => new DiscoveredAttribute
                            {
                                Name = a.Name,
                                DataType = a.DataType ?? "string",
                                Description = a.Description,
                                Role = a.Role,
                                Column = a.Column
                            }).ToList();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Attribute enrichment failed for Product {ProductId}. Using existing attributes.", productId);
            }
        }

        /// <summary>
        /// Deterministic post-check of LLM attributes against the column metadata of each concept's table.
        /// Grounded attributes are pinned to their physical column; ungrounded ones are dropped and logged.
        /// If nothing survives, the concept is backfilled from real columns so it never ships empty.
        /// Concepts whose table metadata can't be loaded are left untouched (they get flagged later instead).
        /// </summary>
        private async Task GroundAttributesAsync(List<DiscoveredConcept> concepts, string productId)
        {
            int kept = 0, dropped = 0;
            foreach (var concept in concepts)
            {
                var tableId = concept.SourceTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                if (tableId == null) continue;
                var columns = await _grounding.ColumnsForTableAsync(tableId);
                if (columns == null) continue;

                var grounded = new List<DiscoveredAttribute>();
                var usedColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in concept.Attributes ?? new())
                {
                    var physical = OntologyGrounding.Resolve(a.Name, a.Column, columns);
                    if (physical == null)
                    {
                        dropped++;
                        _logger.LogWarning("Ontology grounding: dropped attribute \"{Attribute}\" (column \"{Column}\") of concept {Concept} for Product {ProductId}; it matches no column of {Table}.",
                            a.Name, a.Column, concept.Name, productId, tableId);
                        continue;
                    }
                    if (!usedColumns.Add(physical)) continue; // two attributes on one column: keep the first
                    a.Column = physical;
                    grounded.Add(a);
                    kept++;
                }

                if (grounded.Count == 0)
                {
                    grounded = BackfillAttributes(columns);
                    _logger.LogWarning("Ontology grounding: no attribute of {Concept} matched a column; backfilled {Count} from {Table}.",
                        concept.Name, grounded.Count, tableId);
                }
                concept.Attributes = grounded;
                var before = grounded.Count;
                CompleteAttributes(concept, columns);
                if (concept.Attributes.Count > before)
                    _logger.LogInformation("Ontology grounding: added {Added} more columns of {Table} to {Concept} ({Total} attributes).",
                        concept.Attributes.Count - before, tableId, concept.Name, concept.Attributes.Count);
            }
            _logger.LogInformation("Ontology grounding for Product {ProductId}: {Kept} attributes kept, {Dropped} dropped.", productId, kept, dropped);
        }

        /// <summary>
        /// The LLM is asked for the key attributes only, so entities came out thin (3-5 of 20+ columns) and
        /// questions about the remaining columns hit "Not in the data". After grounding, add every remaining
        /// business column of the concept's table from its real metadata (name, type, description, role),
        /// keeping the LLM's curated attributes first. Technical load columns are left out.
        /// </summary>
        public const int MaxAttributesPerConcept = 60;

        public static void CompleteAttributes(DiscoveredConcept concept, IReadOnlyList<ValuePulse.Backend.Models.Graph.ColumnVertex> columns)
        {
            concept.Attributes ??= new();
            var used = new HashSet<string>(concept.Attributes.Where(a => a.Column != null).Select(a => a.Column), StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(concept.Attributes.Where(a => a.Name != null).Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var c in columns.Where(c => !string.IsNullOrEmpty(c.Name))
                                     .OrderByDescending(c => c.IsPrimaryKey)
                                     .ThenBy(c => c.OrdinalPosition ?? int.MaxValue))
            {
                if (concept.Attributes.Count >= MaxAttributesPerConcept) break;
                if (used.Contains(c.Name) || IsTechnicalColumn(c.Name)) continue;
                var name = !string.IsNullOrWhiteSpace(c.SemanticProfile?.DisplayName) ? c.SemanticProfile.DisplayName : Humanize(c.Name);
                if (!names.Add(name))
                {
                    name = $"{name} ({c.Name})";
                    names.Add(name);
                }
                var type = NormalizeColumnType(c.DataType);
                concept.Attributes.Add(new DiscoveredAttribute
                {
                    Name = name,
                    DataType = type,
                    Description = c.SemanticProfile?.Description ?? c.BusinessMeaning ?? c.Description ?? c.Comment,
                    Role = InferRole(c.Name, type, c.IsPrimaryKey || c.IsForeignKey, c.BusinessRole),
                    Column = c.Name,
                });
                used.Add(c.Name);
            }
        }

        public static bool IsTechnicalColumn(string name) =>
            TechnicalColumnHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase)) || name.StartsWith("_");

        public static string InferRole(string column, string type, bool isKey, string? businessRole)
        {
            var br = (businessRole ?? "").ToLowerInvariant();
            if (br is "measure" or "dimension" or "identifier" or "temporal") return br;
            var n = column.ToLowerInvariant();
            if (isKey || n == "id" || n.EndsWith("_id") || n.EndsWith("_key") || n.EndsWith("_uuid") || n.EndsWith("_number") && type == "string") return "identifier";
            if (type is "date" or "datetime" || n.EndsWith("_at") || n.EndsWith("_date") || n.EndsWith("_time") || n.EndsWith("_ts")) return "temporal";
            if (type is "decimal" || type == "integer" && !n.StartsWith("is_") && !n.StartsWith("has_") && !n.EndsWith("_flag") && !n.EndsWith("_year") && n != "year" && !n.EndsWith("_rank") && !n.EndsWith("_seq")) return "measure";
            return "dimension";
        }

        public static string Humanize(string column)
        {
            var parts = System.Text.RegularExpressions.Regex.Replace(column, "([a-z0-9])([A-Z])", "$1 $2")
                .Split(new[] { '_', ' ', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", parts.Select(p => p.Length <= 3 && p.ToUpperInvariant() == p && p.Any(char.IsLetter) ? p
                : char.ToUpperInvariant(p[0]) + p.Substring(1).ToLowerInvariant()));
        }

        private static readonly string[] TechnicalColumnHints = { "ingest", "source_file", "etl", "_load", "batch_id", "_hash", "_rev" };

        private static List<DiscoveredAttribute> BackfillAttributes(IReadOnlyList<ValuePulse.Backend.Models.Graph.ColumnVertex> columns) =>
            columns
                .Where(c => !string.IsNullOrEmpty(c.Name) && !TechnicalColumnHints.Any(h => c.Name.Contains(h, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(c => c.IsPrimaryKey)
                .ThenBy(c => c.OrdinalPosition ?? int.MaxValue)
                .Take(5)
                .Select(c => new DiscoveredAttribute
                {
                    Name = !string.IsNullOrWhiteSpace(c.SemanticProfile?.DisplayName) ? c.SemanticProfile.DisplayName : c.Name,
                    DataType = NormalizeColumnType(c.DataType),
                    Description = c.SemanticProfile?.Description ?? c.Description,
                    Column = c.Name,
                })
                .ToList();

        public static string NormalizeColumnType(string t)
        {
            t = (t ?? "").Trim();
            // Snowflake stores the column type as JSON: {"type":"FIXED","precision":10,"scale":0,...}
            if (t.StartsWith("{"))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(t);
                    var root = doc.RootElement;
                    var sfType = root.TryGetProperty("type", out var tp) ? (tp.GetString() ?? "") : "";
                    var scale = root.TryGetProperty("scale", out var sc) && sc.ValueKind == System.Text.Json.JsonValueKind.Number ? sc.GetInt32() : 0;
                    switch (sfType.ToUpperInvariant())
                    {
                        case "FIXED": return scale == 0 ? "integer" : "decimal";
                        case "REAL": case "FLOAT": case "DOUBLE": return "decimal";
                        case "TEXT": case "VARCHAR": case "STRING": return "string";
                        case "BOOLEAN": return "boolean";
                        case "DATE": return "date";
                    }
                    if (sfType.StartsWith("TIMESTAMP", StringComparison.OrdinalIgnoreCase)) return "datetime";
                    t = sfType;
                }
                catch (System.Text.Json.JsonException) { /* fall through to the name rules */ }
            }
            t = t.ToLowerInvariant();
            if (t.Contains("int") || t == "long" || t == "short") return "integer";
            if (t.Contains("dec") || t.Contains("num") || t.Contains("float") || t.Contains("double") || t.Contains("real")) return "decimal";
            if (t.Contains("timestamp") || t.Contains("datetime")) return "datetime";
            if (t.Contains("date")) return "date";
            if (t.Contains("bool")) return "boolean";
            return "string";
        }

        private OntologyValidationResult ValidateConcepts(DiscoveredConceptsResponse response, int expectedCount)
        {
            var result = new OntologyValidationResult { IsValid = true };

            if (response.Concepts == null || !response.Concepts.Any())
            {
                result.IsValid = false;
                result.Errors.Add("No concepts returned.");
                return result;
            }

            if (response.Concepts.Count != expectedCount)
            {
                result.IsValid = false;
                result.Errors.Add($"Concept count {response.Concepts.Count} != expected {expectedCount}.");
            }

            var distinctTypes = response.Concepts.Select(c => c.Type).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinctTypes.Count < 4)
                result.Warnings.Add($"Only {distinctTypes.Count} distinct types (minimum 4 recommended).");
            if (distinctTypes.Count > 7)
                result.Warnings.Add($"{distinctTypes.Count} distinct types (maximum 7 recommended).");

            var emptyNames = response.Concepts.Count(c => string.IsNullOrWhiteSpace(c.Name));
            if (emptyNames > 0)
            {
                result.IsValid = false;
                result.Errors.Add($"{emptyNames} concepts have empty names.");
            }

            return result;
        }

        private OntologyValidationResult ValidateRelationships(DiscoveredRelationshipsResponse response, List<DiscoveredConcept> concepts)
        {
            var result = new OntologyValidationResult { IsValid = true };
            var conceptNames = concepts.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (response.Relations == null || !response.Relations.Any())
            {
                result.Warnings.Add("No relationships returned.");
                return result;
            }

            foreach (var rel in response.Relations)
            {
                if (!conceptNames.Contains(rel.FromConcept))
                    result.Warnings.Add($"Relationship references unknown concept: {rel.FromConcept}");
                if (!conceptNames.Contains(rel.ToConcept))
                    result.Warnings.Add($"Relationship references unknown concept: {rel.ToConcept}");
            }

            var conceptsInRelationships = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rel in response.Relations)
            {
                if (conceptNames.Contains(rel.FromConcept)) conceptsInRelationships.Add(rel.FromConcept);
                if (conceptNames.Contains(rel.ToConcept)) conceptsInRelationships.Add(rel.ToConcept);
            }

            var orphans = conceptNames.Except(conceptsInRelationships).ToList();
            if (orphans.Any())
            {
                // Not an error: a concept with no proven physical join is legitimately
                // isolated. Treating this as an error forced the LLM to fabricate
                // relationships (e.g. flight->route) that have no real join.
                result.Warnings.Add($"{orphans.Count} concept(s) not in any relationship: {string.Join(", ", orphans)}.");
            }

            var missingInverse = response.Relations.Count(r => string.IsNullOrWhiteSpace(r.InverseType));
            if (missingInverse > 0)
                result.Warnings.Add($"{missingInverse} relationship(s) missing InverseType.");

            return result;
        }

        private Dictionary<string, string> BuildTypeColorMap(List<DiscoveredConcept> concepts)
        {
            return concepts
                .Select(c => NormalizeType(c.Type))
                .Where(t => !string.IsNullOrEmpty(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t)
                .Select((type, index) => new { type, index })
                .ToDictionary(
                    x => x.type,
                    x => _colorPalette[x.index % _colorPalette.Length],
                    StringComparer.OrdinalIgnoreCase);
        }

        // ═════════════════════════════════════════════════════════════════════════════
        // PROMPTS
        // ═════════════════════════════════════════════════════════════════════════════

        private static string BuildClassDiscoveryPrompt(string schemaJson, int inputTableCount)
        {
            return $@"You are a Senior Enterprise Data Architect.
Your task: discover business concepts from the physical database schema below.

CRITICAL: Respond with ONLY a valid JSON object. No markdown, no backticks, no explanation.
Start your response with '{{' and end with '}}'.

### INPUT DATA — {inputTableCount} tables:
{schemaJson}

### AVAILABLE ICONS (use the short name as VisualIconHint):
{CompactIconList}

### INSTRUCTIONS:

1. **BusinessDescription** (MAX 500 characters):
   - State the line of business and describe real-world workflows, business value, decisions, and outcomes.

2. **TypeDefinitions** — YOU define the taxonomy:
   - Propose between 4 and 7 Types. Short, title-case, single words.
   - Every Concept MUST use one of these Types.
   - Provide a one-sentence definition for each type.

3. **Concepts**:
   - The input has exactly {inputTableCount} tables. You MUST produce exactly {inputTableCount} Concepts.
   - ONE Concept per input table. Do NOT merge or skip tables.
   - **ParentConcept**: If a concept is a specialization of another (e.g. OrderLine specializes Order), name the parent concept. Otherwise null.
   - **VisualIconHint**: The single most relevant short icon name from AVAILABLE ICONS.
   - **SourceTableIds**: Must contain the exact 'Id' value of the input table.
   - **Attributes**: Extract 3-5 key business attributes with DataType and Description. Each attribute MUST name its ""Column"": the exact physical column 'Name' from that table's Attributes in the input. Never invent an attribute that has no column.
   - **Synonyms**: List 3-6 common synonyms, abbreviations, or business jargon for this concept (e.g., for ""Customer"": ""Client"", ""Account"", ""Buyer""). These power fuzzy search recall, so be generous and include informal/technical terms users might type.
   - **Keywords**: 2-4 short keywords users would type when asking about this concept (e.g., for ""Revenue"": ""sales"", ""income"", ""earnings"").

4. **PrimaryDomain**: The overall business domain name (e.g. ""Healthcare"", ""Cybersecurity"").

### OUTPUT FORMAT:
{{
  ""BusinessDescription"": ""..."",
  ""PrimaryDomain"": ""..."",
  ""TypeDefinitions"": {{ ""Type1"": ""definition..."", ""Type2"": ""definition..."" }},
  ""Concepts"": [
    {{
      ""Name"": ""Order Line"",
      ""Description"": ""..."",
      ""VisualIconHint"": ""format-list-bulleted"",
      ""Type"": ""Event"",
      ""ParentConcept"": ""Order"",
      ""SourceTableIds"": [ ""Table/abc"" ],
      ""Synonyms"": [""Line Item"", ""Order Item"", ""Line""],
      ""Keywords"": [""items"", ""lines"", ""details""],
      ""Attributes"": [
        {{ ""Name"": ""Amount"", ""Column"": ""line_amount"", ""DataType"": ""decimal"", ""Description"": ""Line total"", ""Role"": ""measure"" }}
      ]
    }}
  ]
}}";
        }

        private static string BuildRelationshipDiscoveryPrompt(string conceptsJson, int conceptCount, List<string> joinableConceptPairs)
        {
            var provenJoins = joinableConceptPairs != null && joinableConceptPairs.Count > 0
                ? string.Join("\n", joinableConceptPairs.Select(p => $"- {p}"))
                : "- (none available)";

            return $@"You are a Senior Enterprise Data Architect.
Your task: discover meaningful business relationships between the ontology concepts below.

CRITICAL: Respond with ONLY a valid JSON object. No markdown, no backticks, no explanation.
Start your response with '{{' and end with '}}'.

### CONCEPTS ({conceptCount}):
{conceptsJson}

### PROVEN JOINS (concept pairs validated against the physical data):
{provenJoins}

### INSTRUCTIONS:

1. ONLY create relationships between concept pairs listed in PROVEN JOINS. Those are the pairs whose tables share a validated physical key. Do NOT invent relationships for pairs that are not listed.
2. Name each relationship with a business verb (e.g., PLACES, CONTAINS, LOCATED_IN).
3. It is EXPECTED and CORRECT that some concepts have NO relationship when they have no proven join — do NOT force a relationship just for coverage.
4. For EACH relationship, provide:
   - **FromConcept**: Source concept name.
   - **ToConcept**: Target concept name.
   - **Verb**: The forward relationship verb (UPPER_SNAKE_CASE).
   - **InverseType**: The inverse verb (UPPER_SNAKE_CASE). REQUIRED for every relationship.
   - **Description**: A one-sentence business description of this relationship.
   - **Cardinality**: Exactly one of: ""1:1"", ""1:N"", ""N:1"", ""N:M"".
   - **MinCount**: Minimum number of target instances (integer or null).
   - **MaxCount**: Maximum number of target instances (integer or null).

### OUTPUT FORMAT:
{{
  ""Relations"": [
    {{
      ""FromConcept"": ""Customer"",
      ""ToConcept"": ""Order"",
      ""Verb"": ""PLACES"",
      ""InverseType"": ""IS_PLACED_BY"",
      ""Description"": ""A customer places one or more sales orders."",
      ""Cardinality"": ""1:N"",
      ""MinCount"": 0,
      ""MaxCount"": null
    }}
  ]
}}";
        }

        private static string BuildAttributeExtractionPrompt(string conceptsJson, string schemaJson)
        {
            return $@"You are a Senior Enterprise Data Architect.
Your task: refine the key attributes for each business concept based on the actual column data below.

CRITICAL: Respond with ONLY a valid JSON object. No markdown, no backticks, no explanation.
Start your response with '{{' and end with '}}'.

### CONCEPTS:
{conceptsJson}

### SOURCE SCHEMA (actual columns):
{schemaJson}

### INSTRUCTIONS:

For each concept, provide its business attributes: every business-meaningful column of its table (typically 8-25; include ALL measures, dates, statuses/categories and keys; skip only technical load columns such as ingest timestamps, hashes, batch ids):
- **Column**: REQUIRED. The exact physical column name, copied character-for-character from the SOURCE SCHEMA
  Attributes of a table in that concept's SourceTableIds. Every attribute must be backed by exactly one existing column.
  Do NOT invent, rename, combine or derive columns (e.g. no ""Delay Category"" when only ""delay_reason"" exists —
  use ""Delay Reason"" on column ""delay_reason"" instead). Attributes whose Column is missing or not in the schema are discarded.
- **Name**: Human-readable attribute name describing that column.
- **DataType**: Map to a standard type (string, integer, decimal, boolean, date, datetime).
- **Description**: One-sentence business description.
- **Role**: Exactly one of:
  - ""measure"" — numeric columns that get aggregated (SUM, AVG, COUNT, MIN, MAX). e.g., revenue, amount, quantity, price, count, total.
  - ""dimension"" — categorical columns used for GROUP BY / filtering. e.g., region, status, category, type.
  - ""identifier"" — primary/foreign keys and unique IDs. e.g., customer_id, order_number, email.
  - ""temporal"" — date/time columns used for trend analysis. e.g., created_at, order_date, timestamp.

Pay special attention to numeric columns that represent business metrics (revenue, sales, cost, profit, quantity, etc.) — these MUST be included and tagged as ""measure"".

### OUTPUT FORMAT:
{{
  ""Concepts"": [
    {{
      ""Name"": ""Customer"",
      ""Attributes"": [
        {{ ""Name"": ""Customer Key"", ""Column"": ""customer_key"", ""DataType"": ""integer"", ""Description"": ""Unique identifier"", ""Role"": ""identifier"" }},
        {{ ""Name"": ""Segment"", ""Column"": ""mkt_segment"", ""DataType"": ""string"", ""Description"": ""Market segment classification"", ""Role"": ""dimension"" }},
        {{ ""Name"": ""Lifetime Value"", ""Column"": ""ltv_amount"", ""DataType"": ""decimal"", ""Description"": ""Total spend to date"", ""Role"": ""measure"" }}
      ]
    }}
  ]
}}";
        }

        // ═════════════════════════════════════════════════════════════════════════════
        // MAPPING
        // ═════════════════════════════════════════════════════════════════════════════

        private List<DiscoveredConcept> MapToDiscoveredConcepts(List<DiscoveredConceptAi> aiConcepts)
        {
            var typeColorMap = BuildTypeColorMap(
                aiConcepts.Select(c => new DiscoveredConcept { Type = NormalizeType(c.Type) }).ToList());

            return aiConcepts.Select(c =>
            {
                var normalizedType = NormalizeType(c.Type);
                var color = typeColorMap.TryGetValue(normalizedType, out var mappedColor)
                    ? mappedColor
                    : _colorPalette[0];
                var symbol = IconLibrary.FindIconByHint(c.VisualIconHint);
                return new DiscoveredConcept
                {
                    Name = c.Name,
                    Description = c.Description,
                    Type = normalizedType,
                    Color = color,
                    Symbol = symbol,
                    ParentConcept = c.ParentConcept,
                    SourceTableIds = c.SourceTableIds ?? new List<string>(),
                    Synonyms = c.Synonyms ?? new List<string>(),
                    Keywords = c.Keywords ?? new List<string>(),
                    Attributes = c.Attributes?.Select(a => new DiscoveredAttribute
                    {
                        Name = a.Name,
                        DataType = a.DataType ?? "string",
                        Description = a.Description,
                        Role = a.Role,
                        Column = a.Column
                    }).ToList() ?? new List<DiscoveredAttribute>()
                };
            }).ToList();
        }

        private List<DiscoveredRelationship> MapToDiscoveredRelationships(List<DiscoveredRelationshipAi> aiRels)
        {
            return aiRels.Select(r => new DiscoveredRelationship
            {
                FromConcept = r.FromConcept,
                ToConcept = r.ToConcept,
                Verb = r.Verb,
                InverseType = r.InverseType,
                Description = r.Description,
                Cardinality = r.Cardinality,
                MinCount = r.MinCount,
                MaxCount = r.MaxCount
            }).ToList();
        }

        // ═════════════════════════════════════════════════════════════════════════════
        // HELPERS
        // ═════════════════════════════════════════════════════════════════════════════

        // Normalizes a table id for matching: strips a leading "Table/" prefix and trims.
        private static string NormTable(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId)) return string.Empty;
            const string prefix = "Table/";
            if (tableId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                tableId = tableId.Substring(prefix.Length);
            return tableId.Trim();
        }

        // Direction-agnostic key for a table pair so A->B and B->A compare equal.
        private static string PairKey(string tableA, string tableB)
        {
            var a = NormTable(tableA);
            var b = NormTable(tableB);
            return string.CompareOrdinal(a, b) <= 0 ? $"{a}|{b}" : $"{b}|{a}";
        }

        // Builds the set of table pairs that have at least one proven SemanticView join.
        private static HashSet<string> BuildJoinableTablePairs(List<SchemaTableContext> schema)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ctx in schema)
            {
                foreach (var tgt in ctx.JoinTargetTableIds)
                {
                    if (!string.IsNullOrWhiteSpace(tgt))
                        set.Add(PairKey(ctx.Id, tgt));
                }
            }
            return set;
        }

        // True if any table from `leftTableIds` has a proven join to any table from `rightTableIds`.
        private static bool HasProvenJoin(List<string> leftTableIds, List<string> rightTableIds, HashSet<string> joinablePairs)
        {
            if (leftTableIds == null || rightTableIds == null || joinablePairs == null || joinablePairs.Count == 0)
                return false;

            foreach (var l in leftTableIds)
            {
                if (string.IsNullOrWhiteSpace(l)) continue;
                foreach (var r in rightTableIds)
                {
                    if (string.IsNullOrWhiteSpace(r)) continue;
                    if (joinablePairs.Contains(PairKey(l, r))) return true;
                }
            }
            return false;
        }

        // Human-readable list of concept pairs that have a proven join, used to ground
        // the LLM relationship-discovery prompt.
        private static List<string> BuildJoinableConceptPairs(List<DiscoveredConcept> concepts, HashSet<string> joinablePairs)
        {
            var pairs = new List<string>();
            for (var i = 0; i < concepts.Count; i++)
            {
                for (var j = i + 1; j < concepts.Count; j++)
                {
                    if (HasProvenJoin(concepts[i].SourceTableIds, concepts[j].SourceTableIds, joinablePairs))
                        pairs.Add($"{concepts[i].Name} <-> {concepts[j].Name}");
                }
            }
            return pairs;
        }

        // Keeps only LLM-discovered relationships whose two concepts have a proven
        // physical join. Prevents the ontology from declaring relationships that
        // can't be realized in the data (e.g. flight -> route with no shared key).
        private List<DiscoveredRelationship> FilterToPhysicallyJoinable(
            List<DiscoveredRelationship> relationships, List<DiscoveredConcept> concepts, HashSet<string> joinablePairs)
        {
            var conceptByName = concepts.ToDictionary(c => c.Name, c => c, StringComparer.OrdinalIgnoreCase);
            var kept = new List<DiscoveredRelationship>();

            foreach (var rel in relationships)
            {
                if (!conceptByName.TryGetValue(rel.FromConcept ?? string.Empty, out var from)
                    || !conceptByName.TryGetValue(rel.ToConcept ?? string.Empty, out var to))
                {
                    _logger.LogWarning("Dropping relationship {From}->{To}: references unknown concept.", rel.FromConcept, rel.ToConcept);
                    continue;
                }

                if (HasProvenJoin(from.SourceTableIds, to.SourceTableIds, joinablePairs))
                {
                    kept.Add(rel);
                }
                else
                {
                    _logger.LogInformation("Dropping unjoinable relationship {From}->{To}: no proven join between their tables.",
                        rel.FromConcept, rel.ToConcept);
                }
            }

            return kept;
        }

        private static string NormalizeType(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Entity";
            var trimmed = raw.Trim();
            return char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1).ToLowerInvariant();
        }

        private static string ExtractJsonBlock(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "{}";

            var fenceStart = text.IndexOf("```json", StringComparison.OrdinalIgnoreCase);
            if (fenceStart != -1)
            {
                fenceStart += 7;
                var fenceEnd = text.LastIndexOf("```");
                if (fenceEnd > fenceStart)
                    return text.Substring(fenceStart, fenceEnd - fenceStart).Trim();
            }

            var firstBrace = text.IndexOf('{');
            var lastBrace = text.LastIndexOf('}');
            if (firstBrace != -1 && lastBrace > firstBrace)
                return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();

            return text;
        }

        private class SchemaTableContext
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Description { get; set; }
            public List<SchemaAttr> Attributes { get; set; } = new();
            public List<string> ColumnNameSample { get; set; } = new();
            // Tables this table has a data-validated (proven) join to, from the
            // SemanticView relationships. Used to ground LLM relationship discovery
            // so the ontology only declares physically realizable relationships.
            public List<string> JoinTargetTableIds { get; set; } = new();
        }

        private class SchemaAttr
        {
            public string Name { get; set; }
            public string DataType { get; set; }
            public string Label { get; set; }
        }

        private class DiscoveredConceptsResponse
        {
            public string PrimaryDomain { get; set; }
            public string BusinessDescription { get; set; }
            public Dictionary<string, string> TypeDefinitions { get; set; }
            public List<DiscoveredConceptAi> Concepts { get; set; } = new();
        }

        private class DiscoveredConceptAi
        {
            public string Name { get; set; }
            public string Description { get; set; }
            public string Type { get; set; }
            public string VisualIconHint { get; set; }
            public string ParentConcept { get; set; }
            public List<string> SourceTableIds { get; set; } = new();
            public List<DiscoveredAttributeAi> Attributes { get; set; } = new();
            public List<string> Synonyms { get; set; } = new();
            public List<string> Keywords { get; set; } = new();
        }

        private class DiscoveredAttributeAi
        {
            public string Name { get; set; }
            public string DataType { get; set; }
            public string Description { get; set; }
            public string Role { get; set; }
            public string Column { get; set; }
        }

        private class DiscoveredRelationshipsResponse
        {
            public List<DiscoveredRelationshipAi> Relations { get; set; } = new();
        }

        private class DiscoveredRelationshipAi
        {
            public string FromConcept { get; set; }
            public string ToConcept { get; set; }
            public string Verb { get; set; }
            public string InverseType { get; set; }
            public string Description { get; set; }
            public string Cardinality { get; set; }
            public int? MinCount { get; set; }
            public int? MaxCount { get; set; }
        }

        private class AttributeEnrichmentResponse
        {
            public List<AttributeEnrichmentConcept> Concepts { get; set; }
        }

        private class AttributeEnrichmentConcept
        {
            public string Name { get; set; }
            public List<DiscoveredAttributeAi> Attributes { get; set; }
        }
    }
}
