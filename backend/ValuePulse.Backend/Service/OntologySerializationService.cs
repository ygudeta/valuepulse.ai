using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Writing;
using VDS.RDF.Writing.Formatting;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologySerializationService
    {
        Task<string> ExportAsync(string productId, string format);
        Task<OntologyImportResult> ImportAsync(string productId, string turtleData);
    }

    public enum OntologyExportFormat
    {
        Turtle,
        Owl,
        JsonLd
    }

    public class OntologyImportResult
    {
        public bool Success { get; set; }
        public int ConceptsImported { get; set; }
        public int PropertiesImported { get; set; }
        public int EdgesImported { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public class OntologySerializationService : IOntologySerializationService
    {
        private readonly ArangoGraphService _arango;
        private readonly IOntologyIriService _iriService;
        private readonly ILogger<OntologySerializationService> _logger;

        public OntologySerializationService(
            ArangoGraphService arango,
            IOntologyIriService iriService,
            ILogger<OntologySerializationService> logger)
        {
            _arango = arango;
            _iriService = iriService;
            _logger = logger;
        }

        public async Task<string> ExportAsync(string productId, string format)
        {
            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var properties = await _arango.GetOntologyPropertiesByProductIdAsync(productId);
            var edges = await GetOntologyEdgesAsync(productId);

            var graph = BuildRdfGraph(productId, concepts, properties, edges);

            var exportFormat = ParseFormat(format);
            return SerializeGraph(graph, exportFormat);
        }

        public async Task<OntologyImportResult> ImportAsync(string productId, string turtleData)
        {
            var result = new OntologyImportResult();
            try
            {
                var graph = new Graph();
                var parser = new TurtleParser();
                using var reader = new StringReader(turtleData);
                parser.Load(graph, reader);

                // Extract concepts (owl:Class)
                var classNodes = graph.GetTriplesWithPredicateObject(
                    graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RdfType)),
                    graph.CreateUriNode(UriFactory.Create(NamespaceMapper.OwlClass)))
                    .Select(t => t.Subject)
                    .OfType<IUriNode>()
                    .ToList();

                var conceptMap = new Dictionary<string, OntologyConceptVertex>();
                foreach (var classNode in classNodes)
                {
                    var label = GetLiteralValue(graph, classNode.Uri, NamespaceMapper.RdfsLabel) ?? classNode.Uri.Segments.Last();
                    var description = GetLiteralValue(graph, classNode.Uri, NamespaceMapper.RdfsComment);
                    var color = GetLiteralValue(graph, classNode.Uri, VpNamespace("color"));
                    var symbol = GetLiteralValue(graph, classNode.Uri, VpNamespace("symbol"));

                    var conceptKey = $"concept_{productId}_{_iriService.Slugify(label)}";
                    var concept = new OntologyConceptVertex
                    {
                        Key = conceptKey,
                        Iri = classNode.Uri.ToString(),
                        ProductId = productId,
                        Label = label,
                        Description = description,
                        Color = color,
                        Symbol = symbol
                    };

                    // Check for subClassOf
                    var subClassOf = graph.GetTriplesWithSubjectPredicate(
                        classNode,
                        graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RdfsSubClassOf)))
                        .Select(t => (t.Object as IUriNode)?.Uri.ToString())
                        .Where(u => u != null)
                        .ToList();
                    if (subClassOf.Any())
                        concept.SubClassOfIris = subClassOf!;

                    await _arango.UpsertVertexAsync("OntologyConcept", conceptKey, concept);
                    conceptMap[classNode.Uri.ToString()] = concept;
                    result.ConceptsImported++;
                }

                // Extract properties (owl:ObjectProperty and owl:DatatypeProperty)
                var objectProps = graph.GetTriplesWithPredicateObject(
                    graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RdfType)),
                    graph.CreateUriNode(UriFactory.Create(NamespaceMapper.OwlObjectProperty)))
                    .Select(t => t.Subject)
                    .OfType<IUriNode>()
                    .ToList();

                var dataProps = graph.GetTriplesWithPredicateObject(
                    graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RdfType)),
                    graph.CreateUriNode(UriFactory.Create(NamespaceMapper.OwlDatatypeProperty)))
                    .Select(t => t.Subject)
                    .OfType<IUriNode>()
                    .ToList();

                var propMap = new Dictionary<string, OntologyPropertyVertex>();
                foreach (var propNode in objectProps.Concat(dataProps))
                {
                    var isObjectProp = objectProps.Contains(propNode);
                    var label = GetLiteralValue(graph, propNode.Uri, NamespaceMapper.RdfsLabel) ?? propNode.Uri.Segments.Last();
                    var description = GetLiteralValue(graph, propNode.Uri, NamespaceMapper.RdfsComment);
                    var domain = GetUriValue(graph, propNode.Uri, NamespaceMapper.RdfsDomain);
                    var range = GetUriValue(graph, propNode.Uri, NamespaceMapper.RdfsRange);

                    var propKey = $"prop_{productId}_{_iriService.Slugify(label)}";
                    var prop = new OntologyPropertyVertex
                    {
                        Key = propKey,
                        Iri = propNode.Uri.ToString(),
                        ProductId = productId,
                        Kind = isObjectProp ? PropertyKind.ObjectProperty : PropertyKind.DatatypeProperty,
                        Label = label,
                        Verb = label,
                        Description = description,
                        DomainIri = domain,
                        RangeIri = range
                    };

                    await _arango.UpsertVertexAsync("OntologyProperty", propKey, prop);
                    propMap[propNode.Uri.ToString()] = prop;
                    result.PropertiesImported++;
                }

                // Create edges from property domain/range and object property assertions
                foreach (var propKvp in propMap)
                {
                    var prop = propKvp.Value;
                    if (!string.IsNullOrEmpty(prop.DomainIri) && conceptMap.TryGetValue(prop.DomainIri, out var domainConcept))
                    {
                        await _arango.UpsertEdgeAsync("DOMAIN_OF",
                            $"OntologyProperty/{prop.Key}",
                            $"OntologyConcept/{domainConcept.Key}");
                        result.EdgesImported++;
                    }
                    if (!string.IsNullOrEmpty(prop.RangeIri))
                    {
                        var targetCollection = prop.Kind == PropertyKind.ObjectProperty ? "OntologyConcept" : "OntologyConcept";
                        if (conceptMap.TryGetValue(prop.RangeIri, out var rangeConcept))
                        {
                            await _arango.UpsertEdgeAsync("RANGE_OF",
                                $"OntologyProperty/{prop.Key}",
                                $"OntologyConcept/{rangeConcept.Key}");
                            result.EdgesImported++;
                        }
                    }
                    if (prop.Kind == PropertyKind.ObjectProperty && !string.IsNullOrEmpty(prop.DomainIri) && !string.IsNullOrEmpty(prop.RangeIri))
                    {
                        if (conceptMap.TryGetValue(prop.DomainIri, out var fromConcept) && conceptMap.TryGetValue(prop.RangeIri, out var toConcept))
                        {
                            await _arango.UpsertEdgeAsync("OBJECT_PROPERTY",
                                $"OntologyConcept/{fromConcept.Key}",
                                $"OntologyConcept/{toConcept.Key}",
                                new { propertyKey = prop.Key });
                            result.EdgesImported++;
                        }
                    }
                }

                // Handle inverseOf relationships
                var inverseTriples = graph.GetTriplesWithPredicate(
                    graph.CreateUriNode(UriFactory.Create(NamespaceMapper.OwlInverseOf)))
                    .ToList();
                foreach (var triple in inverseTriples)
                {
                    if (triple.Subject is IUriNode fwdNode && triple.Object is IUriNode invNode)
                    {
                        if (propMap.TryGetValue(fwdNode.Uri.ToString(), out var fwdProp) &&
                            propMap.TryGetValue(invNode.Uri.ToString(), out var invProp))
                        {
                            await _arango.UpsertEdgeAsync("INVERSE_OF",
                                $"OntologyProperty/{fwdProp.Key}",
                                $"OntologyProperty/{invProp.Key}");
                            fwdProp.InverseIri = invProp.Iri;
                            await _arango.UpsertVertexAsync("OntologyProperty", fwdProp.Key, fwdProp);
                            result.EdgesImported++;
                        }
                    }
                }

                // Handle subClassOf edges
                foreach (var conceptKvp in conceptMap)
                {
                    var concept = conceptKvp.Value;
                    foreach (var parentIri in concept.SubClassOfIris)
                    {
                        if (conceptMap.TryGetValue(parentIri, out var parentConcept))
                        {
                            await _arango.UpsertEdgeAsync("SUB_CLASS_OF",
                                $"OntologyConcept/{concept.Key}",
                                $"OntologyConcept/{parentConcept.Key}");
                            result.EdgesImported++;
                        }
                    }
                }

                result.Success = true;
                _logger.LogInformation(
                    "Imported ontology for product {ProductId}: {Concepts} concepts, {Properties} properties, {Edges} edges.",
                    productId, result.ConceptsImported, result.PropertiesImported, result.EdgesImported);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to import ontology for product {ProductId}", productId);
                result.Success = false;
                result.ErrorMessage = ex.Message;
            }
            return result;
        }

        private IGraph BuildRdfGraph(string productId,
            List<OntologyConceptVertex> concepts,
            List<OntologyPropertyVertex> properties,
            List<OntologyEdgeDocument> edges)
        {
            var graph = new Graph();
            var ns = $"https://valuepulse.ai/ont/{productId}/";
            graph.NamespaceMap.AddNamespace("vp", UriFactory.Create(ns));
            graph.NamespaceMap.AddNamespace("rdf", UriFactory.Create(NamespaceMapper.Rdf));
            graph.NamespaceMap.AddNamespace("rdfs", UriFactory.Create(NamespaceMapper.Rdfs));
            graph.NamespaceMap.AddNamespace("owl", UriFactory.Create(NamespaceMapper.Owl));
            graph.NamespaceMap.AddNamespace("xsd", UriFactory.Create(NamespaceMapper.Xsd));

            var rdfType = graph.CreateUriNode("rdf:type");
            var rdfsLabel = graph.CreateUriNode("rdfs:label");
            var rdfsComment = graph.CreateUriNode("rdfs:comment");
            var rdfsSubClassOf = graph.CreateUriNode("rdfs:subClassOf");
            var rdfsDomain = graph.CreateUriNode("rdfs:domain");
            var rdfsRange = graph.CreateUriNode("rdfs:range");
            var owlClass = graph.CreateUriNode("owl:Class");
            var owlObjectProperty = graph.CreateUriNode("owl:ObjectProperty");
            var owlDatatypeProperty = graph.CreateUriNode("owl:DatatypeProperty");
            var owlInverseOf = graph.CreateUriNode("owl:inverseOf");
            var vpColor = graph.CreateUriNode("vp:color");
            var vpSymbol = graph.CreateUriNode("vp:symbol");

            // Add concepts as owl:Class
            foreach (var concept in concepts)
            {
                var conceptUri = graph.CreateUriNode(UriFactory.Create(concept.Iri));
                graph.Assert(new Triple(conceptUri, rdfType, owlClass));
                graph.Assert(new Triple(conceptUri, rdfsLabel, graph.CreateLiteralNode(concept.Label)));

                if (!string.IsNullOrWhiteSpace(concept.Description))
                    graph.Assert(new Triple(conceptUri, rdfsComment, graph.CreateLiteralNode(concept.Description)));

                if (!string.IsNullOrWhiteSpace(concept.Color))
                    graph.Assert(new Triple(conceptUri, vpColor, graph.CreateLiteralNode(concept.Color)));

                if (!string.IsNullOrWhiteSpace(concept.Symbol))
                    graph.Assert(new Triple(conceptUri, vpSymbol, graph.CreateLiteralNode(concept.Symbol)));

                // subClassOf
                foreach (var parentIri in concept.SubClassOfIris)
                {
                    var parentUri = graph.CreateUriNode(UriFactory.Create(parentIri));
                    graph.Assert(new Triple(conceptUri, rdfsSubClassOf, parentUri));
                }
            }

            // Add properties
            foreach (var prop in properties)
            {
                var propUri = graph.CreateUriNode(UriFactory.Create(prop.Iri));
                var propType = prop.Kind == PropertyKind.ObjectProperty ? owlObjectProperty : owlDatatypeProperty;
                graph.Assert(new Triple(propUri, rdfType, propType));
                graph.Assert(new Triple(propUri, rdfsLabel, graph.CreateLiteralNode(prop.Label)));

                if (!string.IsNullOrWhiteSpace(prop.Description))
                    graph.Assert(new Triple(propUri, rdfsComment, graph.CreateLiteralNode(prop.Description)));

                if (!string.IsNullOrWhiteSpace(prop.DomainIri))
                {
                    var domainUri = graph.CreateUriNode(UriFactory.Create(prop.DomainIri));
                    graph.Assert(new Triple(propUri, rdfsDomain, domainUri));
                }

                if (!string.IsNullOrWhiteSpace(prop.RangeIri))
                {
                    var rangeUri = graph.CreateUriNode(UriFactory.Create(prop.RangeIri));
                    graph.Assert(new Triple(propUri, rdfsRange, rangeUri));
                }

                if (!string.IsNullOrWhiteSpace(prop.InverseIri))
                {
                    var inverseUri = graph.CreateUriNode(UriFactory.Create(prop.InverseIri));
                    graph.Assert(new Triple(propUri, owlInverseOf, inverseUri));
                }

                if (!string.IsNullOrWhiteSpace(prop.XsdRange))
                {
                    var xsdTypeUri = graph.CreateUriNode(UriFactory.Create(MapXsdToUri(prop.XsdRange)));
                    graph.Assert(new Triple(propUri, rdfsRange, xsdTypeUri));
                }
            }

            // Add object property edges (domain → range via the property IRI)
            var objectPropertyEdges = edges.Where(e => e.Collection == "OBJECT_PROPERTY").ToList();
            foreach (var edge in objectPropertyEdges)
            {
                var fromConcept = concepts.FirstOrDefault(c => $"OntologyConcept/{c.Key}" == edge.From);
                var toConcept = concepts.FirstOrDefault(c => $"OntologyConcept/{c.Key}" == edge.To);
                var prop = properties.FirstOrDefault(p => p.Key == edge.PropertyKey);

                if (fromConcept != null && toConcept != null && prop != null)
                {
                    var fromUri = graph.CreateUriNode(UriFactory.Create(fromConcept.Iri));
                    var toUri = graph.CreateUriNode(UriFactory.Create(toConcept.Iri));
                    var propUri = graph.CreateUriNode(UriFactory.Create(prop.Iri));
                    graph.Assert(new Triple(fromUri, propUri, toUri));
                }
            }

            return graph;
        }

        private string SerializeGraph(IGraph graph, OntologyExportFormat format)
        {
            IRdfWriter writer = format switch
            {
                OntologyExportFormat.Turtle => new CompressingTurtleWriter(),
                OntologyExportFormat.Owl => new RdfXmlWriter(),
                _ => new CompressingTurtleWriter()
            };

            using var sw = new System.IO.StringWriter();
            writer.Save(graph, sw);
            return sw.ToString();
        }

        private async Task<List<OntologyEdgeDocument>> GetOntologyEdgesAsync(string productId)
        {
            var edgeCollections = new[] { "OBJECT_PROPERTY", "SUB_CLASS_OF", "DOMAIN_OF", "RANGE_OF", "INVERSE_OF", "MAPS_TO" };
            var allEdges = new List<OntologyEdgeDocument>();

            foreach (var collection in edgeCollections)
            {
                try
                {
                    var query = $@"
                        FOR e IN {collection}
                            FILTER STARTS_WITH(e._from, 'OntologyConcept/') OR STARTS_WITH(e._to, 'OntologyConcept/')
                                OR STARTS_WITH(e._from, 'OntologyProperty/') OR STARTS_WITH(e._to, 'OntologyProperty/')
                            RETURN {{
                                from: e._from,
                                to: e._to,
                                collection: '{collection}',
                                propertyKey: e.propertyKey
                            }}";

                    var response = await _arango._client.Cursor.PostCursorAsync<OntologyEdgeDocument>(new ArangoDBNetStandard.CursorApi.Models.PostCursorBody
                    {
                        Query = query
                    });

                    if (response.Result != null)
                        allEdges.AddRange(response.Result);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to query edge collection {Collection}", collection);
                }
            }

            return allEdges;
        }

        private static OntologyExportFormat ParseFormat(string? format)
        {
            if (string.IsNullOrWhiteSpace(format)) return OntologyExportFormat.Turtle;
            return format.ToLowerInvariant() switch
            {
                "ttl" or "turtle" => OntologyExportFormat.Turtle,
                "owl" or "rdfxml" or "rdf-xml" => OntologyExportFormat.Owl,
                "jsonld" or "json-ld" => OntologyExportFormat.JsonLd,
                _ => OntologyExportFormat.Turtle
            };
        }

        private static string MapXsdToUri(string xsdType)
        {
            return xsdType?.Trim().ToLowerInvariant() switch
            {
                "xsd:integer" or "integer" => "http://www.w3.org/2001/XMLSchema#integer",
                "xsd:decimal" or "decimal" => "http://www.w3.org/2001/XMLSchema#decimal",
                "xsd:boolean" or "boolean" => "http://www.w3.org/2001/XMLSchema#boolean",
                "xsd:date" or "date" => "http://www.w3.org/2001/XMLSchema#date",
                "xsd:datetime" or "datetime" => "http://www.w3.org/2001/XMLSchema#dateTime",
                _ => "http://www.w3.org/2001/XMLSchema#string"
            };
        }

        private static string VpNamespace(string property) => $"https://valuepulse.ai/ont#{property}";

        private static string? GetLiteralValue(IGraph graph, Uri subjectUri, string predicateUri)
        {
            var triple = graph.GetTriplesWithSubjectPredicate(
                graph.CreateUriNode(subjectUri),
                graph.CreateUriNode(UriFactory.Create(predicateUri)))
                .FirstOrDefault();
            return (triple?.Object as ILiteralNode)?.Value;
        }

        private static string? GetUriValue(IGraph graph, Uri subjectUri, string predicateUri)
        {
            var triple = graph.GetTriplesWithSubjectPredicate(
                graph.CreateUriNode(subjectUri),
                graph.CreateUriNode(UriFactory.Create(predicateUri)))
                .FirstOrDefault();
            return (triple?.Object as IUriNode)?.Uri.ToString();
        }
    }

    public class OntologyEdgeDocument
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Collection { get; set; } = string.Empty;
        public string? PropertyKey { get; set; }
    }

    public static class NamespaceMapper
    {
        public const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        public const string Rdfs = "http://www.w3.org/2000/01/rdf-schema#";
        public const string Owl = "http://www.w3.org/2002/07/owl#";
        public const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        public const string RdfType = Rdf + "type";
        public const string RdfsLabel = Rdfs + "label";
        public const string RdfsComment = Rdfs + "comment";
        public const string RdfsSubClassOf = Rdfs + "subClassOf";
        public const string RdfsDomain = Rdfs + "domain";
        public const string RdfsRange = Rdfs + "range";
        public const string OwlClass = Owl + "Class";
        public const string OwlObjectProperty = Owl + "ObjectProperty";
        public const string OwlDatatypeProperty = Owl + "DatatypeProperty";
        public const string OwlInverseOf = Owl + "inverseOf";
    }
}
