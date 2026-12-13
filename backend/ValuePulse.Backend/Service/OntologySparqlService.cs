using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologySparqlService
    {
        Task<SparqlResultSet> ExecuteQueryAsync(string productId, string sparqlQuery);
        Task<SparqlResultSet> ExecuteSelectAsync(string productId, string selectQuery);
        Task<bool> ExecuteAskAsync(string productId, string askQuery);
        Task<IGraph> ExecuteConstructAsync(string productId, string constructQuery);
        /// <summary>The product's ontology as RDF (what the graph sidecar stores for a certified one).</summary>
        Task<IGraph> LoadGraphAsync(string productId);
    }

    public class OntologySparqlService : IOntologySparqlService
    {
        private readonly ArangoGraphService _arango;
        private readonly IOntologySerializationService _serializationService;
        private readonly ILogger<OntologySparqlService> _logger;

        public OntologySparqlService(
            ArangoGraphService arango,
            IOntologySerializationService serializationService,
            ILogger<OntologySparqlService> logger)
        {
            _arango = arango;
            _serializationService = serializationService;
            _logger = logger;
        }

        public async Task<SparqlResultSet> ExecuteQueryAsync(string productId, string sparqlQuery)
        {
            var graph = await LoadOntologyGraphAsync(productId);
            return ExecuteOnGraph(graph, sparqlQuery);
        }

        public async Task<SparqlResultSet> ExecuteSelectAsync(string productId, string selectQuery)
        {
            var graph = await LoadOntologyGraphAsync(productId);

            if (!selectQuery.Trim().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Query must be a SELECT query.");
            }

            return ExecuteOnGraph(graph, selectQuery);
        }

        public async Task<bool> ExecuteAskAsync(string productId, string askQuery)
        {
            var graph = await LoadOntologyGraphAsync(productId);

            if (!askQuery.Trim().StartsWith("ASK", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Query must be an ASK query.");
            }

            var result = ExecuteOnGraph(graph, askQuery);
            return result.Result;
        }

        public async Task<IGraph> ExecuteConstructAsync(string productId, string constructQuery)
        {
            var graph = await LoadOntologyGraphAsync(productId);

            if (!constructQuery.Trim().StartsWith("CONSTRUCT", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Query must be a CONSTRUCT query.");
            }

            var parser = new SparqlQueryParser();
            var query = parser.ParseFromString(constructQuery);

            var processor = new LeviathanQueryProcessor(new InMemoryDataset(graph));
            var result = processor.ProcessQuery(query);

            if (result is IGraph resultGraph)
            {
                return resultGraph;
            }

            throw new InvalidOperationException("CONSTRUCT query did not return a graph.");
        }

        public Task<IGraph> LoadGraphAsync(string productId) => LoadOntologyGraphAsync(productId);

        private async Task<IGraph> LoadOntologyGraphAsync(string productId)
        {
            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var properties = await _arango.GetOntologyPropertiesByProductIdAsync(productId);

            // Build RDF graph using serialization service logic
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

                foreach (var parentIri in concept.SubClassOfIris)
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
            }

            // Also load OBJECT_PROPERTY edges as triples
            try
            {
                var edgeQuery = @"
                    FOR e IN OBJECT_PROPERTY
                        FILTER STARTS_WITH(e._from, 'OntologyConcept/') AND STARTS_WITH(e._to, 'OntologyConcept/')
                        RETURN { from: e._from, to: e._to, propertyKey: e.propertyKey }";

                var response = await _arango._client.Cursor.PostCursorAsync<OntologyEdgeDocument>(new ArangoDBNetStandard.CursorApi.Models.PostCursorBody
                {
                    Query = edgeQuery
                });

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
                _logger.LogWarning(ex, "Failed to load OBJECT_PROPERTY edges for SPARQL graph");
            }

            return graph;
        }

        private static SparqlResultSet ExecuteOnGraph(IGraph graph, string queryString)
        {
            var parser = new SparqlQueryParser();
            var query = parser.ParseFromString(queryString);

            var processor = new LeviathanQueryProcessor(new InMemoryDataset(graph));
            var result = processor.ProcessQuery(query);

            if (result is SparqlResultSet resultSet)
            {
                return resultSet;
            }

            throw new InvalidOperationException("Query did not return a result set.");
        }
    }
}
