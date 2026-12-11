using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public class OntologyPersistService
    {
        private readonly ArangoGraphService _arango;
        private readonly IOntologyIriService _iri;
        private readonly ILogger<OntologyPersistService> _logger;

        public OntologyPersistService(
            ArangoGraphService arango,
            IOntologyIriService iriService,
            ILogger<OntologyPersistService> logger)
        {
            _arango = arango;
            _iri = iriService;
            _logger = logger;
        }

        public async Task PersistLegacyBlobAsync(string productId, OntologyGenerationResult result)
        {
            var entities = result.Concepts.Select(c =>
            {
                var slug = _iri.Slugify(c.Name);
                var kebab = SlugToKebab(c.Name);
                return new BusinessEntity
                {
                Id = $"products.ontology.data.{kebab}.json",
                ShortId = kebab,
                Name = c.Name,
                Description = c.Description,
                Type = c.Type,
                Color = c.Color,
                Symbol = c.Symbol,
                MappedTableIds = c.SourceTableIds ?? new List<string>(),
                KeyAttributes = c.Attributes?.Select(a => new EntityAttribute
                {
                    Name = a.Name,
                    DataType = a.DataType ?? "string",
                    Description = a.Description,
                    Column = a.Column
                }).ToList() ?? new List<EntityAttribute>()
            };
            }).ToList();

            var entityByName = entities.ToDictionary(e => e.Name, e => e, StringComparer.OrdinalIgnoreCase);

            var relationships = result.Relationships
                .Where(r => entityByName.ContainsKey(r.FromConcept) && entityByName.ContainsKey(r.ToConcept))
                .Select(r => new SemanticEdge
                {
                    SourceEntityId = entityByName[r.FromConcept].Id,
                    TargetEntityId = entityByName[r.ToConcept].Id,
                    RelationshipVerb = r.Verb,
                    InverseVerb = r.InverseType,
                    Description = r.Description,
                    Cardinality = NormalizeCardinality(r.Cardinality)
                }).ToList();

            var ontology = new OntologyVertex
            {
                Key = $"ontology_{productId}",
                ProductId = productId,
                Domain = result.Domain ?? "General",
                Content = new BusinessOntology
                {
                    Domain = result.Domain ?? "General",
                    Description = result.BusinessDescription,
                    Entities = entities,
                    Relationships = relationships
                },
                TypeColors = result.TypeColors,
                Status = "Active",
                CreatedAt = DateTime.UtcNow
            };

            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
            _logger.LogInformation("Legacy blob persisted for Product {ProductId}.", productId);
        }

        public async Task PersistGraphNodesAsync(string productId, OntologyGenerationResult result)
        {
            _logger.LogInformation("Persisting graph nodes for Product {ProductId}...", productId);

            // Ensure ontology collections exist before any operations
            await EnsureCollectionExistsAsync("OntologyConcept");
            await EnsureCollectionExistsAsync("OntologyProperty");
            await EnsureCollectionExistsAsync("OntologyConstraint");
            await EnsureCollectionExistsAsync("OBJECT_PROPERTY");
            await EnsureCollectionExistsAsync("SUB_CLASS_OF");
            await EnsureCollectionExistsAsync("DOMAIN_OF");
            await EnsureCollectionExistsAsync("RANGE_OF");
            await EnsureCollectionExistsAsync("INVERSE_OF");
            await EnsureCollectionExistsAsync("MAPS_TO");
            await EnsureCollectionExistsAsync("VALIDATES");

            await _arango.DeleteOntologyNodesByProductIdAsync(productId);

            var conceptKeyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var conceptIriMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var concept in result.Concepts)
            {
                var iri = _iri.MintClassIri(productId, concept.Name);
                var conceptKey = $"concept_{productId}_{_iri.Slugify(concept.Name)}";

                var vertex = new OntologyConceptVertex
                {
                    Key = conceptKey,
                    Iri = iri,
                    ProductId = productId,
                    Label = concept.Name,
                    Description = concept.Description,
                    Type = concept.Type,
                    Color = concept.Color,
                    Symbol = concept.Symbol,
                    MappedTableIds = concept.SourceTableIds ?? new List<string>(),
                    Synonyms = concept.Synonyms ?? new List<string>(),
                    Keywords = concept.Keywords ?? new List<string>()
                };

                if (!string.IsNullOrWhiteSpace(concept.ParentConcept))
                {
                    vertex.SubClassOfIris = new List<string> { _iri.MintClassIri(productId, concept.ParentConcept) };
                }

                await _arango.UpsertVertexAsync("OntologyConcept", conceptKey, vertex);
                conceptKeyMap[concept.Name] = conceptKey;
                conceptIriMap[concept.Name] = iri;

                foreach (var tableId in concept.SourceTableIds ?? Enumerable.Empty<string>())
                {
                    var resolvedTableId = tableId.StartsWith("Table/") ? tableId : $"Table/{tableId}";
                    await _arango.UpsertEdgeAsync("MAPS_TO",
                        $"OntologyConcept/{conceptKey}",
                        resolvedTableId);
                }

                if (!string.IsNullOrWhiteSpace(concept.ParentConcept))
                {
                    var parentKey = $"concept_{productId}_{_iri.Slugify(concept.ParentConcept)}";
                    await _arango.UpsertEdgeAsync("SUB_CLASS_OF",
                        $"OntologyConcept/{conceptKey}",
                        $"OntologyConcept/{parentKey}");
                }

                foreach (var attr in concept.Attributes ?? Enumerable.Empty<DiscoveredAttribute>())
                {
                    var attrIri = _iri.MintAttributeIri(productId, concept.Name, attr.Name);
                    var attrKey = $"attr_{productId}_{_iri.Slugify(concept.Name)}_{_iri.Slugify(attr.Name)}";

                    var prop = new OntologyPropertyVertex
                    {
                        Key = attrKey,
                        Iri = attrIri,
                        ProductId = productId,
                        Kind = PropertyKind.DatatypeProperty,
                        Label = attr.Name,
                        Description = attr.Description,
                        DomainIri = iri,
                        XsdRange = MapXsdType(attr.DataType)
                    };

                    await _arango.UpsertVertexAsync("OntologyProperty", attrKey, prop);
                    await _arango.UpsertEdgeAsync("DOMAIN_OF",
                        $"OntologyProperty/{attrKey}",
                        $"OntologyConcept/{conceptKey}");
                }
            }

            foreach (var rel in result.Relationships)
            {
                if (!conceptKeyMap.TryGetValue(rel.FromConcept, out var sourceKey) ||
                    !conceptKeyMap.TryGetValue(rel.ToConcept, out var targetKey))
                    continue;

                var sourceIri = conceptIriMap.TryGetValue(rel.FromConcept, out var sIri) ? sIri : "";
                var targetIri = conceptIriMap.TryGetValue(rel.ToConcept, out var tIri) ? tIri : "";

                var verbSlug = _iri.Slugify(rel.Verb ?? "relatedTo");
                var propKey = $"prop_{productId}_{_iri.Slugify(rel.FromConcept)}_{verbSlug}_{_iri.Slugify(rel.ToConcept)}";
                var propIri = _iri.MintPropertyIri(productId, rel.Verb);

                var objProp = new OntologyPropertyVertex
                {
                    Key = propKey,
                    Iri = propIri,
                    ProductId = productId,
                    Kind = PropertyKind.ObjectProperty,
                    Label = rel.Verb,
                    Verb = rel.Verb,
                    Description = rel.Description,
                    DomainIri = sourceIri,
                    RangeIri = targetIri,
                    Cardinality = NormalizeCardinality(rel.Cardinality)
                };

                await _arango.UpsertVertexAsync("OntologyProperty", propKey, objProp);

                await _arango.UpsertEdgeAsync("OBJECT_PROPERTY",
                    $"OntologyConcept/{sourceKey}",
                    $"OntologyConcept/{targetKey}",
                    new { propertyKey = propKey });

                await _arango.UpsertEdgeAsync("DOMAIN_OF",
                    $"OntologyProperty/{propKey}",
                    $"OntologyConcept/{sourceKey}");

                await _arango.UpsertEdgeAsync("RANGE_OF",
                    $"OntologyProperty/{propKey}",
                    $"OntologyConcept/{targetKey}");

                if (!string.IsNullOrWhiteSpace(rel.InverseType))
                {
                    var inverseVerbSlug = _iri.Slugify(rel.InverseType);
                    var inversePropKey = $"prop_{productId}_{_iri.Slugify(rel.ToConcept)}_{inverseVerbSlug}_{_iri.Slugify(rel.FromConcept)}";
                    var inversePropIri = _iri.MintPropertyIri(productId, rel.InverseType);

                    var inverseProp = new OntologyPropertyVertex
                    {
                        Key = inversePropKey,
                        Iri = inversePropIri,
                        ProductId = productId,
                        Kind = PropertyKind.ObjectProperty,
                        Label = rel.InverseType,
                        Verb = rel.InverseType,
                        Description = $"Inverse of {rel.Verb}. {rel.Description}",
                        DomainIri = targetIri,
                        RangeIri = sourceIri,
                        Cardinality = InvertCardinality(rel.Cardinality),
                        InverseIri = propIri
                    };

                    await _arango.UpsertVertexAsync("OntologyProperty", inversePropKey, inverseProp);

                    await _arango.UpsertEdgeAsync("OBJECT_PROPERTY",
                        $"OntologyConcept/{targetKey}",
                        $"OntologyConcept/{sourceKey}",
                        new { propertyKey = inversePropKey });

                    await _arango.UpsertEdgeAsync("DOMAIN_OF",
                        $"OntologyProperty/{inversePropKey}",
                        $"OntologyConcept/{targetKey}");

                    await _arango.UpsertEdgeAsync("RANGE_OF",
                        $"OntologyProperty/{inversePropKey}",
                        $"OntologyConcept/{sourceKey}");

                    await _arango.UpsertEdgeAsync("INVERSE_OF",
                        $"OntologyProperty/{propKey}",
                        $"OntologyProperty/{inversePropKey}");

                    var fwdProp = objProp;
                    fwdProp.InverseIri = inversePropIri;
                    await _arango.UpsertVertexAsync("OntologyProperty", propKey, fwdProp);
                }
            }

            _logger.LogInformation(
                "Graph nodes persisted for Product {ProductId}: {ConceptCount} concepts, {RelCount} relationships.",
                productId, result.Concepts.Count, result.Relationships.Count);
        }

        private static string NormalizeCardinality(string raw) =>
            raw?.Trim().ToUpperInvariant() switch
            {
                "1:1" or "ONE-TO-ONE" or "ONE_TO_ONE" => "1:1",
                "1:N" or "ONE-TO-MANY" or "ONE_TO_MANY" => "1:N",
                "N:1" or "MANY-TO-ONE" or "MANY_TO_ONE" => "N:1",
                "N:M" or "N:N" or "MANY-TO-MANY" => "N:M",
                _ => "1:N"
            };

        private static string InvertCardinality(string raw) =>
            raw?.Trim().ToUpperInvariant() switch
            {
                "1:1" => "1:1",
                "1:N" => "N:1",
                "N:1" => "1:N",
                "N:M" => "N:M",
                _ => "N:1"
            };

        private static string MapXsdType(string dataType) =>
            dataType?.Trim().ToLowerInvariant() switch
            {
                "int" or "integer" or "long" => "xsd:integer",
                "decimal" or "double" or "float" or "numeric" => "xsd:decimal",
                "bool" or "boolean" => "xsd:boolean",
                "date" => "xsd:date",
                "datetime" or "timestamp" => "xsd:dateTime",
                _ => "xsd:string"
            };

        private static string SlugToKebab(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "unnamed";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < input.Length; i++)
            {
                var c = input[i];
                if (char.IsUpper(c) && i > 0)
                    sb.Append('-');
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString().Replace(" ", "-").Replace("_", "-");
        }

        private async Task EnsureCollectionExistsAsync(string collectionName)
        {
            try
            {
                await _arango._client.Collection.GetCollectionAsync(collectionName);
            }
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1203)
            {
                await _arango._client.Collection.PostCollectionAsync(new ArangoDBNetStandard.CollectionApi.Models.PostCollectionBody
                {
                    Name = collectionName,
                    Type = ArangoDBNetStandard.CollectionApi.Models.CollectionType.Document
                });
                _logger.LogInformation("Created collection {Collection}", collectionName);
            }
        }
    }
}
