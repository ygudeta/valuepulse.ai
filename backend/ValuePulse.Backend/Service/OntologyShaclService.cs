using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using VDS.RDF;
using VDS.RDF.Shacl;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologyShaclService
    {
        Task<ShaclValidationReport> ValidateAsync(string productId);
        Task<List<OntologyConstraintVertex>> GenerateConstraintsFromDqRulesAsync(string productId);
        Task<List<OntologyConstraintVertex>> GetConstraintsAsync(string productId);
    }

    public class ShaclValidationReport
    {
        public bool Conforms { get; set; }
        public List<ShaclViolation> Violations { get; set; } = new();
        public int TotalConstraints { get; set; }
        public int ConformantCount { get; set; }
        public int ViolationCount { get; set; }
    }

    public class ShaclViolation
    {
        public string FocusNode { get; set; }
        public string Path { get; set; }
        public string Message { get; set; }
        public string Severity { get; set; }
        public string SourceConstraint { get; set; }
    }

    public class OntologyShaclService : IOntologyShaclService
    {
        private readonly ArangoGraphService _arango;
        private readonly IOntologySerializationService _serialization;
        private readonly IOntologyIriService _iri;
        private readonly ILogger<OntologyShaclService> _logger;

        public OntologyShaclService(
            ArangoGraphService arango,
            IOntologySerializationService serialization,
            IOntologyIriService iri,
            ILogger<OntologyShaclService> logger)
        {
            _arango = arango;
            _serialization = serialization;
            _iri = iri;
            _logger = logger;
        }

        public async Task<List<OntologyConstraintVertex>> GenerateConstraintsFromDqRulesAsync(string productId)
        {
            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var properties = await _arango.GetOntologyPropertiesByProductIdAsync(productId);
            var constraints = new List<OntologyConstraintVertex>();

            var ruleToConceptMap = await LoadDqRulesWithConceptMappingAsync(concepts);

            foreach (var kvp in ruleToConceptMap)
            {
                var rule = kvp.Key;
                var targetConcept = kvp.Value;

                var constraint = ConvertDqRuleToConstraint(rule, productId, targetConcept, properties);
                if (constraint != null)
                {
                    await PersistConstraintAsync(constraint);
                    constraints.Add(constraint);
                }
            }

            _logger.LogInformation(
                "Generated {Count} SHACL constraints from DQ rules for product {ProductId}.",
                constraints.Count, productId);

            return constraints;
        }

        public async Task<List<OntologyConstraintVertex>> GetConstraintsAsync(string productId)
        {
            var query = @"
                FOR doc IN OntologyConstraint
                    FILTER doc.ProductId == @productId
                    RETURN doc";

            var bindVars = new Dictionary<string, object>
            {
                { "productId", productId }
            };

            var response = await _arango._client.Cursor.PostCursorAsync<OntologyConstraintVertex>(
                new ArangoDBNetStandard.CursorApi.Models.PostCursorBody
                {
                    Query = query,
                    BindVars = bindVars
                });

            return response.Result?.ToList() ?? new List<OntologyConstraintVertex>();
        }

        public async Task<ShaclValidationReport> ValidateAsync(string productId)
        {
            var concepts = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var properties = await _arango.GetOntologyPropertiesByProductIdAsync(productId);
            var constraints = await GetConstraintsAsync(productId);

            var dataGraph = await BuildDataGraphAsync(productId, concepts, properties);
            var shapesGraph = BuildShapesGraph(productId, concepts, properties, constraints);

            var report = ValidateGraph(shapesGraph, dataGraph);

            report.TotalConstraints = constraints.Count;
            report.ConformantCount = report.TotalConstraints - report.ViolationCount;

            return report;
        }

        private ShaclValidationReport ValidateGraph(IGraph shapesGraph, IGraph dataGraph)
        {
            var shapes = new ShapesGraph(shapesGraph);
            var report = new ShaclValidationReport();
            var validationReport = shapes.Validate(dataGraph);

            report.Conforms = validationReport.Conforms;

            foreach (var result in validationReport.Results)
            {
                var violation = new ShaclViolation
                {
                    FocusNode = result.FocusNode?.ToString() ?? "",
                    Path = result.ResultPath?.ToString() ?? "",
                    Message = result.Message?.Value ?? "",
                    Severity = result.Severity?.ToString() ?? "Violation",
                    SourceConstraint = result.SourceConstraint?.ToString() ?? ""
                };
                report.Violations.Add(violation);
            }

            report.ViolationCount = report.Violations.Count;
            return report;
        }

        private async Task<Dictionary<DQRuleVertex, OntologyConceptVertex>> LoadDqRulesWithConceptMappingAsync(
            List<OntologyConceptVertex> concepts)
        {
            var ruleToConcept = new Dictionary<DQRuleVertex, OntologyConceptVertex>();
            var seenRuleIds = new HashSet<string>();

            foreach (var concept in concepts)
            {
                foreach (var tableId in concept.MappedTableIds ?? Enumerable.Empty<string>())
                {
                    var resolvedId = tableId.StartsWith("Table/") ? tableId : $"Table/{tableId}";
                    try
                    {
                        var rules = await _arango.GetRulesForOwnerAsync(resolvedId);
                        foreach (var rule in rules)
                        {
                            if (rule.Id != null && seenRuleIds.Add(rule.Id))
                                ruleToConcept[rule] = concept;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to load DQ rules for table {TableId}", resolvedId);
                    }
                }
            }

            return ruleToConcept;
        }

        private OntologyConstraintVertex ConvertDqRuleToConstraint(
            DQRuleVertex rule,
            string productId,
            OntologyConceptVertex targetConcept,
            List<OntologyPropertyVertex> properties)
        {
            if (targetConcept == null) return null;

            var conditions = new RuleConditionHelper(rule.ConfiguredConditionsJson);
            var constraint = new OntologyConstraintVertex
            {
                Key = $"constraint_{productId}_{_iri.Slugify(rule.RuleDefinitionId)}_{_iri.Slugify(rule.TargetName ?? rule.Key ?? Guid.NewGuid().ToString())}",
                ProductId = productId,
                TargetClassIri = targetConcept.Iri,
                Source = "DQRule",
                SourceRuleId = rule.Id,
                Severity = "Violation"
            };

            var matchingProp = properties.FirstOrDefault(p =>
                p.DomainIri == targetConcept.Iri &&
                p.Kind == PropertyKind.DatatypeProperty &&
                (p.Label?.Equals(rule.TargetName, StringComparison.OrdinalIgnoreCase) == true ||
                 p.Label?.Contains(rule.TargetName ?? "", StringComparison.OrdinalIgnoreCase) == true));

            if (matchingProp != null)
                constraint.PropertyIri = matchingProp.Iri;

            switch (rule.RuleDefinitionId?.ToLowerInvariant())
            {
                case "completeness":
                    ConvertCompletenessRule(conditions, constraint);
                    break;
                case "uniqueness":
                    ConvertUniquenessRule(constraint);
                    break;
                case "plausibility":
                    ConvertPlausibilityRule(conditions, constraint);
                    break;
                case "conformity":
                    ConvertConformityRule(conditions, constraint);
                    break;
                case "timeliness":
                    constraint.ConstraintType = "Timeliness";
                    break;
                case "accuracy":
                    ConvertAccuracyRule(conditions, constraint);
                    break;
                default:
                    constraint.ConstraintType = "Generic";
                    break;
            }

            return constraint;
        }

        private void ConvertCompletenessRule(RuleConditionHelper conditions, OntologyConstraintVertex constraint)
        {
            constraint.ConstraintType = "Completeness";
            var nullCheck = conditions.GetValue<string>("nullCheck");

            if (string.Equals(nullCheck, "enabled", StringComparison.OrdinalIgnoreCase))
                constraint.MinCount = 1;

            var maxMissing = GetLong(conditions, "maxMissing");
            if (maxMissing.HasValue)
            {
                constraint.MinCount = null;
                constraint.ConstraintType = $"Completeness (maxMissing: {maxMissing.Value})";
            }
        }

        private void ConvertUniquenessRule(OntologyConstraintVertex constraint)
        {
            constraint.ConstraintType = "Uniqueness";
            constraint.MaxCount = 1;
        }

        private void ConvertPlausibilityRule(RuleConditionHelper conditions, OntologyConstraintVertex constraint)
        {
            constraint.ConstraintType = "Plausibility";
            var minVal = GetDouble(conditions, "minValue");
            var maxVal = GetDouble(conditions, "maxValue");

            if (minVal.HasValue) constraint.MinInclusive = minVal.Value;
            if (maxVal.HasValue) constraint.MaxInclusive = maxVal.Value;
        }

        private void ConvertConformityRule(RuleConditionHelper conditions, OntologyConstraintVertex constraint)
        {
            constraint.ConstraintType = "Conformity";
            var pattern = conditions.GetValue<string>("pattern");
            if (!string.IsNullOrWhiteSpace(pattern))
                constraint.Pattern = pattern;
        }

        private void ConvertAccuracyRule(RuleConditionHelper conditions, OntologyConstraintVertex constraint)
        {
            constraint.ConstraintType = "Accuracy";
            var minScore = GetDouble(conditions, "minScore");
            var maxScore = GetDouble(conditions, "maxScore");

            if (minScore.HasValue) constraint.MinInclusive = minScore.Value;
            if (maxScore.HasValue) constraint.MaxInclusive = maxScore.Value;
        }

        private async Task PersistConstraintAsync(OntologyConstraintVertex constraint)
        {
            await _arango.UpsertVertexAsync("OntologyConstraint", constraint.Key, constraint);

            if (!string.IsNullOrWhiteSpace(constraint.TargetClassIri))
            {
                try
                {
                    var query = @"
                        FOR doc IN OntologyConcept
                            FILTER doc.Iri == @iri
                            RETURN doc._id";

                    var response = await _arango._client.Cursor.PostCursorAsync<string>(
                        new ArangoDBNetStandard.CursorApi.Models.PostCursorBody
                        {
                            Query = query,
                            BindVars = new Dictionary<string, object> { { "iri", constraint.TargetClassIri } }
                        });

                    var conceptId = response.Result?.FirstOrDefault();
                    if (conceptId != null)
                    {
                        await _arango.UpsertEdgeAsync("VALIDATES",
                            $"OntologyConstraint/{constraint.Key}",
                            conceptId);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to create VALIDATES edge for constraint {Key}", constraint.Key);
                }
            }
        }

        private async Task<IGraph> BuildDataGraphAsync(string productId,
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
            var owlClass = graph.CreateUriNode("owl:Class");
            var owlObjectProperty = graph.CreateUriNode("owl:ObjectProperty");
            var owlDatatypeProperty = graph.CreateUriNode("owl:DatatypeProperty");

            foreach (var concept in concepts)
            {
                var conceptUri = graph.CreateUriNode(UriFactory.Create(concept.Iri));
                graph.Assert(new Triple(conceptUri, rdfType, owlClass));
                graph.Assert(new Triple(conceptUri, rdfsLabel, graph.CreateLiteralNode(concept.Label)));
            }

            foreach (var prop in properties)
            {
                var propUri = graph.CreateUriNode(UriFactory.Create(prop.Iri));
                var propType = prop.Kind == PropertyKind.ObjectProperty ? owlObjectProperty : owlDatatypeProperty;
                graph.Assert(new Triple(propUri, rdfType, propType));
                graph.Assert(new Triple(propUri, rdfsLabel, graph.CreateLiteralNode(prop.Label)));

                if (!string.IsNullOrWhiteSpace(prop.DomainIri))
                {
                    var domainUri = graph.CreateUriNode(UriFactory.Create(prop.DomainIri));
                    graph.Assert(new Triple(propUri,
                        graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RdfsDomain)), domainUri));
                }

                if (!string.IsNullOrWhiteSpace(prop.RangeIri))
                {
                    var rangeUri = graph.CreateUriNode(UriFactory.Create(prop.RangeIri));
                    graph.Assert(new Triple(propUri,
                        graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RdfsRange)), rangeUri));
                }

                if (!string.IsNullOrWhiteSpace(prop.InverseIri))
                {
                    var inverseUri = graph.CreateUriNode(UriFactory.Create(prop.InverseIri));
                    graph.Assert(new Triple(propUri,
                        graph.CreateUriNode(UriFactory.Create(NamespaceMapper.OwlInverseOf)), inverseUri));
                }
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
                _logger.LogWarning(ex, "Failed to load OBJECT_PROPERTY edges for SHACL validation");
            }

            return graph;
        }

        private IGraph BuildShapesGraph(string productId,
            List<OntologyConceptVertex> concepts,
            List<OntologyPropertyVertex> properties,
            List<OntologyConstraintVertex> constraints)
        {
            var graph = new Graph();
            var ns = $"https://valuepulse.ai/ont/{productId}/";
            graph.NamespaceMap.AddNamespace("vp", UriFactory.Create(ns));
            graph.NamespaceMap.AddNamespace("rdf", UriFactory.Create(NamespaceMapper.Rdf));
            graph.NamespaceMap.AddNamespace("rdfs", UriFactory.Create(NamespaceMapper.Rdfs));
            graph.NamespaceMap.AddNamespace("owl", UriFactory.Create(NamespaceMapper.Owl));
            graph.NamespaceMap.AddNamespace("xsd", UriFactory.Create(NamespaceMapper.Xsd));
            graph.NamespaceMap.AddNamespace("sh", UriFactory.Create("http://www.w3.org/ns/shacl#"));

            var rdfType = graph.CreateUriNode("rdf:type");
            var shNodeShape = graph.CreateUriNode("sh:NodeShape");
            var shTargetClass = graph.CreateUriNode("sh:targetClass");
            var shProperty = graph.CreateUriNode("sh:property");
            var shPath = graph.CreateUriNode("sh:path");
            var shMinCount = graph.CreateUriNode("sh:minCount");
            var shMaxCount = graph.CreateUriNode("sh:maxCount");
            var shPattern = graph.CreateUriNode("sh:pattern");
            var shMinInclusive = graph.CreateUriNode("sh:minInclusive");
            var shMaxInclusive = graph.CreateUriNode("sh:maxInclusive");
            var shDatatype = graph.CreateUriNode("sh:datatype");
            var shSeverity = graph.CreateUriNode("sh:severity");
            var shMessage = graph.CreateUriNode("sh:message");
            var shViolation = graph.CreateUriNode("sh:Violation");
            var shWarning = graph.CreateUriNode("sh:Warning");

            foreach (var concept in concepts)
            {
                var shapeUri = graph.CreateUriNode(UriFactory.Create($"{ns}shape/{_iri.Slugify(concept.Label)}"));
                var conceptUri = graph.CreateUriNode(UriFactory.Create(concept.Iri));

                graph.Assert(new Triple(shapeUri, rdfType, shNodeShape));
                graph.Assert(new Triple(shapeUri, shTargetClass, conceptUri));

                var conceptProps = properties
                    .Where(p => p.DomainIri == concept.Iri)
                    .ToList();

                foreach (var prop in conceptProps)
                {
                    var propShapeUri = graph.CreateUriNode(UriFactory.Create(
                        $"{ns}shape/{_iri.Slugify(concept.Label)}_{_iri.Slugify(prop.Label)}"));

                    graph.Assert(new Triple(shapeUri, shProperty, propShapeUri));
                    graph.Assert(new Triple(propShapeUri, shPath,
                        graph.CreateUriNode(UriFactory.Create(prop.Iri))));

                    if (!string.IsNullOrWhiteSpace(prop.XsdRange) && prop.Kind == PropertyKind.DatatypeProperty)
                    {
                        var xsdUri = graph.CreateUriNode(UriFactory.Create(MapXsdToFullUri(prop.XsdRange)));
                        graph.Assert(new Triple(propShapeUri, shDatatype, xsdUri));
                    }
                }
            }

            foreach (var constraint in constraints)
            {
                var concept = concepts.FirstOrDefault(c => c.Iri == constraint.TargetClassIri);
                if (concept == null) continue;

                var shapeUri = graph.CreateUriNode(UriFactory.Create($"{ns}shape/{_iri.Slugify(concept.Label)}"));

                var constraintShapeUri = graph.CreateUriNode(UriFactory.Create(
                    $"{ns}shape/{_iri.Slugify(concept.Label)}_constraint_{constraint.Key}"));

                graph.Assert(new Triple(shapeUri, shProperty, constraintShapeUri));

                if (!string.IsNullOrWhiteSpace(constraint.PropertyIri))
                {
                    graph.Assert(new Triple(constraintShapeUri, shPath,
                        graph.CreateUriNode(UriFactory.Create(constraint.PropertyIri))));
                }

                if (constraint.MinCount.HasValue)
                    graph.Assert(new Triple(constraintShapeUri, shMinCount,
                        graph.CreateLiteralNode(constraint.MinCount.Value.ToString(),
                            UriFactory.Create("http://www.w3.org/2001/XMLSchema#integer"))));

                if (constraint.MaxCount.HasValue)
                    graph.Assert(new Triple(constraintShapeUri, shMaxCount,
                        graph.CreateLiteralNode(constraint.MaxCount.Value.ToString(),
                            UriFactory.Create("http://www.w3.org/2001/XMLSchema#integer"))));

                if (!string.IsNullOrWhiteSpace(constraint.Pattern))
                    graph.Assert(new Triple(constraintShapeUri, shPattern,
                        graph.CreateLiteralNode(constraint.Pattern)));

                if (constraint.MinInclusive.HasValue)
                    graph.Assert(new Triple(constraintShapeUri, shMinInclusive,
                        graph.CreateLiteralNode(constraint.MinInclusive.Value.ToString(CultureInfo.InvariantCulture),
                            UriFactory.Create("http://www.w3.org/2001/XMLSchema#decimal"))));

                if (constraint.MaxInclusive.HasValue)
                    graph.Assert(new Triple(constraintShapeUri, shMaxInclusive,
                        graph.CreateLiteralNode(constraint.MaxInclusive.Value.ToString(CultureInfo.InvariantCulture),
                            UriFactory.Create("http://www.w3.org/2001/XMLSchema#decimal"))));

                var severityNode = constraint.Severity?.ToLowerInvariant() == "warning" ? shWarning : shViolation;
                graph.Assert(new Triple(constraintShapeUri, shSeverity, severityNode));

                if (!string.IsNullOrWhiteSpace(constraint.ConstraintType))
                {
                    graph.Assert(new Triple(constraintShapeUri, shMessage,
                        graph.CreateLiteralNode($"Constraint: {constraint.ConstraintType} (Source: {constraint.Source})")));
                }
            }

            return graph;
        }

        private static string MapXsdToFullUri(string xsdType) =>
            xsdType?.Trim().ToLowerInvariant() switch
            {
                "xsd:integer" or "integer" => "http://www.w3.org/2001/XMLSchema#integer",
                "xsd:decimal" or "decimal" => "http://www.w3.org/2001/XMLSchema#decimal",
                "xsd:boolean" or "boolean" => "http://www.w3.org/2001/XMLSchema#boolean",
                "xsd:date" or "date" => "http://www.w3.org/2001/XMLSchema#date",
                "xsd:datetime" or "datetime" => "http://www.w3.org/2001/XMLSchema#dateTime",
                _ => "http://www.w3.org/2001/XMLSchema#string"
            };

        private static long? GetLong(RuleConditionHelper conditions, string key)
        {
            var n = conditions.GetValue<long?>(key);
            if (n.HasValue) return n;
            var s = conditions.GetValue<string>(key);
            if (string.IsNullOrWhiteSpace(s)) return null;
            return long.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var l) ? l : null;
        }

        private static double? GetDouble(RuleConditionHelper conditions, string key)
        {
            var n = conditions.GetValue<double?>(key);
            if (n.HasValue) return n;
            var s = conditions.GetValue<string>(key);
            if (string.IsNullOrWhiteSpace(s)) return null;
            return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
        }
    }
}
