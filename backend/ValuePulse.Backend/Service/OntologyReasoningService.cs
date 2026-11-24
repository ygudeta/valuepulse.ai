using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VDS.RDF;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Query.Inference;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologyReasoningService
    {
        Task<ReasoningResult> RunReasoningAsync(string productId);
        Task<ReasoningResult> RunTierAAsync(string productId);
        Task<ReasoningResult> RunTierBAsync(string productId);
    }

    public class ReasoningResult
    {
        public string Tier { get; set; }
        public int DerivedTriplesCount { get; set; }
        public List<DerivedEdge> DerivedEdges { get; set; } = new();
        public string Summary { get; set; }
    }

    public class DerivedEdge
    {
        public string From { get; set; }
        public string To { get; set; }
        public string EdgeCollection { get; set; }
        public string Label { get; set; }
        public bool Inferred { get; set; }
    }

    public class OntologyReasoningService : IOntologyReasoningService
    {
        private readonly ArangoGraphService _arango;
        private readonly IOntologySerializationService _serialization;
        private readonly IOntologyIriService _iri;
        private readonly ILogger<OntologyReasoningService> _logger;

        public OntologyReasoningService(
            ArangoGraphService arango,
            IOntologySerializationService serialization,
            IOntologyIriService iri,
            ILogger<OntologyReasoningService> logger)
        {
            _arango = arango;
            _serialization = serialization;
            _iri = iri;
            _logger = logger;
        }

        public async Task<ReasoningResult> RunReasoningAsync(string productId)
        {
            var tierA = await RunTierAAsync(productId);
            var tierB = await RunTierBAsync(productId);

            return new ReasoningResult
            {
                Tier = "Combined",
                DerivedTriplesCount = tierA.DerivedTriplesCount + tierB.DerivedTriplesCount,
                DerivedEdges = tierA.DerivedEdges.Concat(tierB.DerivedEdges).ToList(),
                Summary = $"Tier A: {tierA.DerivedTriplesCount} edges, Tier B: {tierB.DerivedTriplesCount} triples."
            };
        }

        public async Task<ReasoningResult> RunTierAAsync(string productId)
        {
            var result = new ReasoningResult { Tier = "A" };
            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var properties = await _arango.GetOntologyPropertiesByProductIdAsync(productId);

            var transitiveEdges = await InferSubClassOfClosureAsync(productId, concepts);
            result.DerivedEdges.AddRange(transitiveEdges);

            var inverseEdges = await InferInverseMaterializationAsync(productId, concepts, properties);
            result.DerivedEdges.AddRange(inverseEdges);

            result.DerivedTriplesCount = result.DerivedEdges.Count;
            result.Summary = $"Inferred {transitiveEdges.Count} transitive SUB_CLASS_OF edges and {inverseEdges.Count} inverse OBJECT_PROPERTY edges.";

            _logger.LogInformation(
                "Tier A reasoning for product {ProductId}: {TransitiveCount} transitive, {InverseCount} inverse edges.",
                productId, transitiveEdges.Count, inverseEdges.Count);

            return result;
        }

        public async Task<ReasoningResult> RunTierBAsync(string productId)
        {
            var result = new ReasoningResult { Tier = "B" };
            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var properties = await _arango.GetOntologyPropertiesByProductIdAsync(productId);

            if (!concepts.Any())
                return result;

            var graph = await BuildReasoningGraphAsync(productId, concepts, properties);

            var tripleCountBefore = graph.Triples.Count;

            var reasoner = new StaticRdfsReasoner();
            reasoner.Initialise(graph);
            reasoner.Apply(graph);

            var newTriples = graph.Triples.Skip(tripleCountBefore).ToList();
            var derivedEdges = new List<DerivedEdge>();

            foreach (var triple in newTriples)
            {
                var edge = TripleToDerivedEdge(triple, productId, concepts, properties);
                if (edge != null)
                {
                    await PersistInferredEdgeAsync(edge, productId);
                    derivedEdges.Add(edge);
                }
            }

            result.DerivedTriplesCount = newTriples.Count;
            result.DerivedEdges = derivedEdges;
            result.Summary = $"RDFS reasoning produced {newTriples.Count} new triples, {derivedEdges.Count} persisted as edges.";

            _logger.LogInformation(
                "Tier B reasoning for product {ProductId}: {NewTriples} new triples, {PersistedEdges} persisted.",
                productId, newTriples.Count, derivedEdges.Count);

            return result;
        }

        private async Task<List<DerivedEdge>> InferSubClassOfClosureAsync(
            string productId,
            List<OntologyConceptVertex> concepts)
        {
            var derivedEdges = new List<DerivedEdge>();

            try
            {
                var query = @"
                    FOR v, e, p IN 2..3 OUTBOUND @startConcept SUB_CLASS_OF GRAPH 'MetadataGraph'
                        FILTER IS_SAME_COLLECTION('OntologyConcept', v)
                        RETURN {
                            startLabel: DOCUMENT(@startConcept).Label,
                            endId: v._id,
                            endIri: v.Iri,
                            endLabel: v.Label,
                            hops: LENGTH(p.edges)
                        }";

                foreach (var concept in concepts)
                {
                    try
                    {
                        var response = await _arango._client.Cursor.PostCursorAsync<TransitiveResult>(
                            new ArangoDBNetStandard.CursorApi.Models.PostCursorBody
                            {
                                Query = query,
                                BindVars = new Dictionary<string, object>
                                {
                                    { "startConcept", $"OntologyConcept/{concept.Key}" }
                                }
                            });

                        foreach (var transitiveResult in response.Result ?? Enumerable.Empty<TransitiveResult>())
                        {
                            if (!concept.SubClassOfIris.Contains(transitiveResult.EndIri))
                            {
                                concept.SubClassOfIris.Add(transitiveResult.EndIri);

                                await _arango.UpsertEdgeAsync("SUB_CLASS_OF",
                                    $"OntologyConcept/{concept.Key}",
                                    transitiveResult.EndId,
                                    new { inferred = true });

                                derivedEdges.Add(new DerivedEdge
                                {
                                    From = concept.Iri,
                                    To = transitiveResult.EndIri,
                                    EdgeCollection = "SUB_CLASS_OF",
                                    Label = "subClassOf (transitive, inferred)",
                                    Inferred = true
                                });
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed transitive SUB_CLASS_OF inference for concept {Key}", concept.Key);
                    }
                }

                if (derivedEdges.Any())
                {
                    var updateQuery = @"
                        FOR doc IN OntologyConcept
                            FILTER doc.ProductId == @productId
                            RETURN doc";

                    var allConcepts = await _arango._client.Cursor.PostCursorAsync<OntologyConceptVertex>(
                        new ArangoDBNetStandard.CursorApi.Models.PostCursorBody
                        {
                            Query = updateQuery,
                            BindVars = new Dictionary<string, object> { { "productId", productId } }
                        });

                    foreach (var c in allConcepts.Result ?? Enumerable.Empty<OntologyConceptVertex>())
                    {
                        if (c.SubClassOfIris != null && c.SubClassOfIris.Any())
                            await _arango.UpsertVertexAsync("OntologyConcept", c.Key, c);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed transitive SUB_CLASS_OF closure for product {ProductId}", productId);
            }

            return derivedEdges;
        }

        private async Task<List<DerivedEdge>> InferInverseMaterializationAsync(
            string productId,
            List<OntologyConceptVertex> concepts,
            List<OntologyPropertyVertex> properties)
        {
            var derivedEdges = new List<DerivedEdge>();

            var objectProps = properties
                .Where(p => p.Kind == PropertyKind.ObjectProperty && !string.IsNullOrWhiteSpace(p.InverseIri))
                .ToList();

            foreach (var prop in objectProps)
            {
                var inverseProp = properties.FirstOrDefault(p => p.Iri == prop.InverseIri);
                if (inverseProp == null) continue;

                var fromConcept = concepts.FirstOrDefault(c => c.Iri == prop.DomainIri);
                var toConcept = concepts.FirstOrDefault(c => c.Iri == prop.RangeIri);
                if (fromConcept == null || toConcept == null) continue;

                try
                {
                    await _arango.UpsertEdgeAsync("OBJECT_PROPERTY",
                        $"OntologyConcept/{toConcept.Key}",
                        $"OntologyConcept/{fromConcept.Key}",
                        new { propertyKey = inverseProp.Key, inferred = true });

                    derivedEdges.Add(new DerivedEdge
                    {
                        From = toConcept.Iri,
                        To = fromConcept.Iri,
                        EdgeCollection = "OBJECT_PROPERTY",
                        Label = $"{inverseProp.Verb} (inferred inverse)",
                        Inferred = true
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to materialize inverse edge for {PropIri}", prop.Iri);
                }
            }

            return derivedEdges;
        }

        private async Task<IGraph> BuildReasoningGraphAsync(
            string productId,
            List<OntologyConceptVertex> concepts,
            List<OntologyPropertyVertex> properties)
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
            var rdfsSubClassOf = graph.CreateUriNode("rdfs:subClassOf");
            var owlClass = graph.CreateUriNode("owl:Class");
            var owlObjectProperty = graph.CreateUriNode("owl:ObjectProperty");
            var owlDatatypeProperty = graph.CreateUriNode("owl:DatatypeProperty");
            var rdfsDomain = graph.CreateUriNode("rdfs:domain");
            var rdfsRange = graph.CreateUriNode("rdfs:range");
            var owlInverseOf = graph.CreateUriNode("owl:inverseOf");

            foreach (var concept in concepts)
            {
                var conceptUri = graph.CreateUriNode(UriFactory.Create(concept.Iri));
                graph.Assert(new Triple(conceptUri, rdfType, owlClass));
                graph.Assert(new Triple(conceptUri, rdfsLabel, graph.CreateLiteralNode(concept.Label)));

                foreach (var parentIri in concept.SubClassOfIris ?? Enumerable.Empty<string>())
                {
                    var parentUri = graph.CreateUriNode(UriFactory.Create(parentIri));
                    graph.Assert(new Triple(conceptUri, rdfsSubClassOf, parentUri));
                }
            }

            foreach (var prop in properties)
            {
                var propUri = graph.CreateUriNode(UriFactory.Create(prop.Iri));
                var propType = prop.Kind == PropertyKind.ObjectProperty ? owlObjectProperty : owlDatatypeProperty;
                graph.Assert(new Triple(propUri, rdfType, propType));
                graph.Assert(new Triple(propUri, rdfsLabel, graph.CreateLiteralNode(prop.Label)));

                if (!string.IsNullOrWhiteSpace(prop.DomainIri))
                    graph.Assert(new Triple(propUri, rdfsDomain, graph.CreateUriNode(UriFactory.Create(prop.DomainIri))));

                if (!string.IsNullOrWhiteSpace(prop.RangeIri))
                    graph.Assert(new Triple(propUri, rdfsRange, graph.CreateUriNode(UriFactory.Create(prop.RangeIri))));

                if (!string.IsNullOrWhiteSpace(prop.InverseIri))
                    graph.Assert(new Triple(propUri, owlInverseOf, graph.CreateUriNode(UriFactory.Create(prop.InverseIri))));
            }

            try
            {
                var edgeQuery = @"
                    FOR e IN OBJECT_PROPERTY
                        FILTER STARTS_WITH(e._from, 'OntologyConcept/') AND STARTS_WITH(e._to, 'OntologyConcept/')
                        RETURN { from: e._from, to: e._to, propertyKey: e.propertyKey }";

                var response = await _arango._client.Cursor.PostCursorAsync<OntologyEdgeDocument>(
                    new ArangoDBNetStandard.CursorApi.Models.PostCursorBody { Query = edgeQuery });

                foreach (var edge in response.Result ?? Enumerable.Empty<OntologyEdgeDocument>())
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
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load OBJECT_PROPERTY edges for reasoning graph");
            }

            return graph;
        }

        private DerivedEdge TripleToDerivedEdge(
            Triple triple,
            string productId,
            List<OntologyConceptVertex> concepts,
            List<OntologyPropertyVertex> properties)
        {
            var subjectIri = (triple.Subject as IUriNode)?.Uri.ToString();
            var objectIri = (triple.Object as IUriNode)?.Uri.ToString();
            var predicateIri = (triple.Predicate as IUriNode)?.Uri.ToString();

            if (subjectIri == null || objectIri == null || predicateIri == null)
                return null;

            if (!subjectIri.Contains($"/{productId}/"))
                return null;

            var subjectConcept = concepts.FirstOrDefault(c => c.Iri == subjectIri);
            var objectConcept = concepts.FirstOrDefault(c => c.Iri == objectIri);

            if (subjectConcept != null && objectConcept != null)
            {
                var predicateLabel = predicateIri.Split('/').Last().Replace("_", " ");
                return new DerivedEdge
                {
                    From = subjectIri,
                    To = objectIri,
                    EdgeCollection = "SUB_CLASS_OF",
                    Label = $"{predicateLabel} (RDFS inferred)",
                    Inferred = true
                };
            }

            return null;
        }

        private async Task PersistInferredEdgeAsync(DerivedEdge edge, string productId)
        {
            try
            {
                var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
                var fromConcept = concepts.FirstOrDefault(c => c.Iri == edge.From);
                var toConcept = concepts.FirstOrDefault(c => c.Iri == edge.To);

                if (fromConcept == null || toConcept == null) return;

                await _arango.UpsertEdgeAsync(edge.EdgeCollection,
                    $"OntologyConcept/{fromConcept.Key}",
                    $"OntologyConcept/{toConcept.Key}",
                    new { inferred = true });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to persist inferred edge {From} -> {To}", edge.From, edge.To);
            }
        }

        private class TransitiveResult
        {
            public string StartLabel { get; set; }
            public string EndId { get; set; }
            public string EndIri { get; set; }
            public string EndLabel { get; set; }
            public int Hops { get; set; }
        }
    }
}
