using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    public class OntologyGenerationResult
    {
        public string Domain { get; set; }
        public string BusinessDescription { get; set; }
        public Dictionary<string, string> TypeDefinitions { get; set; } = new();
        public List<DiscoveredConcept> Concepts { get; set; } = new();
        public List<DiscoveredRelationship> Relationships { get; set; } = new();
        public Dictionary<string, string> TypeColors { get; set; } = new();
    }

    public class DiscoveredConcept
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Type { get; set; }
        public string Symbol { get; set; }
        public string Color { get; set; }
        public string ParentConcept { get; set; }
        public List<string> SourceTableIds { get; set; } = new();
        public List<DiscoveredAttribute> Attributes { get; set; } = new();
        public List<string> Synonyms { get; set; } = new();
        public List<string> Keywords { get; set; } = new();
    }

    public class DiscoveredAttribute
    {
        public string Name { get; set; }
        public string DataType { get; set; }
        public string Description { get; set; }
        public string Role { get; set; }
        /// <summary>Physical source column, verified against the table's metadata before persisting.</summary>
        public string Column { get; set; }
    }

    public class DiscoveredRelationship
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

    public class OntologyValidationResult
    {
        public bool IsValid { get; set; }
        public List<string> Errors { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
    }
}
