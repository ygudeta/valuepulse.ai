using System;
using System.Collections.Generic;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    /// <summary>
    /// A computed property / business rule on an entity ("at risk"): a true/false value built from conditions over the
    /// entity's own properties, over linked objects (a count, sum, latest... of them) and over other computed properties.
    /// It is data, never code: it is compiled to SQL from allow-listed operators and checked identifiers.
    /// </summary>
    public class ComputedProperty
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        /// <summary>The plain-words sentence the owner wrote ("at risk when no order in 90 days and more than 2 open complaints").</summary>
        public string? Sentence { get; set; }
        /// <summary>all (every condition must hold) | any (one is enough)</summary>
        public string Combine { get; set; } = "all";
        public List<ComputedCondition> Conditions { get; set; } = new();
        public string? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    /// <summary>
    /// One condition. Kind "property": Property Op Value on the entity itself. Kind "link": over the objects linked through
    /// Link (an entity id), Agg (count, sum, avg, min, max) of AggProperty, optionally only those matching the Where* test,
    /// then Op Value. Kind "computed": another computed property of the same entity is true (Value "true") or false.
    /// </summary>
    public class ComputedCondition
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "property";
        public string? Property { get; set; }
        /// <summary>eq neq gt gte lt lte contains starts empty notempty withinDays olderThanDays</summary>
        public string Op { get; set; } = "eq";
        public string? Value { get; set; }
        public string? Link { get; set; }
        public string? Agg { get; set; }
        public string? AggProperty { get; set; }
        public string? WhereProperty { get; set; }
        public string? WhereOp { get; set; }
        public string? WhereValue { get; set; }
        public string? Computed { get; set; }
    }
}
