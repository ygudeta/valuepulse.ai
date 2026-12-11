using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    public class OntologyVertex : ArangoVertex
    {
        /// <summary>
        /// The Product ID (e.g., "360_Product_123") this Ontology belongs to.
        /// Allows fast lookup: FILTER doc.ProductId == @pid
        /// </summary>
        public string ProductId { get; set; }

        public string Domain { get; set; } // e.g., "Airline Operations"
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string Status { get; set; } // "Active", "Draft"
        public Dictionary<string, string> TypeColors { get; set; }

        /// <summary>
        /// The actual knowledge graph structure (Entities & Verbs).
        /// </summary>
        public BusinessOntology Content { get; set; }

        /// <summary>Increments on every human change; used to reject saves made on a stale copy.</summary>
        public int Version { get; set; } = 1;

        /// <summary>Certification of the (human-reviewed) ontology; null = AI draft, not certified.</summary>
        public OntologyCertification? Certification { get; set; }

        /// <summary>Most recent human changes (newest last, capped).</summary>
        public List<OntologyChange> History { get; set; } = new();
    }

    public class OntologyCertification
    {
        /// <summary>"certified" or "draft".</summary>
        public string Status { get; set; } = "draft";
        public string? CertifiedBy { get; set; }
        public long? CertifiedById { get; set; }
        public DateTime? CertifiedAt { get; set; }
        /// <summary>Ontology version that was certified.</summary>
        public int? CertifiedVersion { get; set; }
    }

    public class OntologyChange
    {
        public DateTime At { get; set; } = DateTime.UtcNow;
        public string? By { get; set; }
        public long? ById { get; set; }
        /// <summary>edit | review | unreview | certify | uncertify</summary>
        public string Action { get; set; } = "";
        public string Summary { get; set; } = "";
    }
}


