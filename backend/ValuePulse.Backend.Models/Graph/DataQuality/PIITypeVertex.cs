using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Defines a specific type of sensitive information, turning a simple string tag
    /// into a powerful, queryable governance entity.
    /// </summary>
    public class PIITypeVertex : ArangoVertex
    {
        public string Name { get; set; } // e.g., "EMAIL_ADDRESS", "IP_ADDRESS", "SSN"
        public string Description { get; set; }
        public int SensitivityLevel { get; set; } // A numeric level (e.g., 1-5) for easy rule application
        public string Jurisdiction { get; set; } // e.g., "GDPR", "CCPA", "HIPAA", "Global"
    }
}
