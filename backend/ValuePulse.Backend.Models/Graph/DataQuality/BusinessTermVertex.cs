using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents a single term in the Business Glossary.
    /// It connects business language to technical data assets.
    /// </summary>
    public class BusinessTermVertex : ArangoVertex
    {
        public string Term { get; set; } // e.g., "Monthly Recurring Revenue (MRR)"
        public string Definition { get; set; }
        public List<string> Synonyms { get; set; }
        public string ApprovalStatus { get; set; } // e.g., "Draft", "Approved", "Deprecated"
    }


}
