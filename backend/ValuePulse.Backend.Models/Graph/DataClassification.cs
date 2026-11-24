using ValuePulse.Backend.Models.API.Repository.DataQuality;

namespace ValuePulse.Backend.Models.Graph
{
    public class DataClassification
    {
        /// <summary>
        /// The top-level category key (e.g., "pii", "financial").
        /// </summary>
        public string CategoryKey { get; set; }

        /// <summary>
        /// The specific attribute key (e.g., "class.email_address").
        /// </summary>
        public string AttributeKey { get; set; }

        /// <summary>
        /// A user-friendly label for the category (e.g., "PII").
        /// </summary>
        public string CategoryLabel { get; set; }

        /// <summary>
        /// A user-friendly label for the attribute (e.g., "Email addresses").
        /// </summary>
        public string AttributeLabel { get; set; }

        /// <summary>identifier | measure | category | datetime | location | text | flag</summary>
        public string? Kind { get; set; }
        /// <summary>For measures: the unit ("years", "hours", "nm", "seats", "USD", "%").</summary>
        public string? Unit { get; set; }
        /// <summary>public | internal | confidential | restricted</summary>
        public string? Sensitivity { get; set; }
        /// <summary>PII, PCI, PHI, GDPR, CCPA (a column can be under several).</summary>
        public List<string>? Regulations { get; set; }
        /// <summary>0..1; 1 for a person's choice or a verified pattern.</summary>
        public double? Confidence { get; set; }
        /// <summary>Why: "98% of sampled values are email addresses".</summary>
        public string? Evidence { get; set; }
        /// <summary>pattern | ai | person</summary>
        public string? Method { get; set; }
        /// <summary>A storage problem seen in the data, e.g. "Numbers stored as text".</summary>
        public string? StorageIssue { get; set; }
        /// <summary>For categories: the values seen (only for non-sensitive columns).</summary>
        public List<string>? AllowedValues { get; set; }
    }

    // The fully updated and consolidated extensions class

    public static class DataClassificationExtensions
    {
        /// <summary>
        /// Maps a ClassificationUpdatePayload DTO from the API to the DataClassification domain model.
        /// Resolves full labels from <see cref="ClassificationTaxonomy"/> when the payload only carries keys.
        /// </summary>
        public static DataClassification ToDataClassification(this ClassificationUpdatePayload payload)
        {
            var semanticKey = payload?.Semantic?.Key;
            var attributeKey = payload?.Attribute?.Key;

            if (string.IsNullOrWhiteSpace(semanticKey) && string.IsNullOrWhiteSpace(attributeKey))
            {
                return null;
            }

            var resolved = ClassificationTaxonomy.Resolve(semanticKey, attributeKey);

            var c = new DataClassification
            {
                CategoryKey = resolved.CategoryKey,
                AttributeKey = resolved.AttributeKey,
                CategoryLabel = payload?.Semantic?.Label ?? resolved.CategoryLabel,
                AttributeLabel = payload?.Attribute?.Label ?? resolved.AttributeLabel
            };
            // a person's choice: certain, and never less sensitive than what it is
            c.Kind = ClassificationTaxonomy.KindFor(c);
            c.Unit = string.IsNullOrWhiteSpace(payload?.Unit) ? null : payload!.Unit!.Trim();
            var floor = ClassificationTaxonomy.DefaultSensitivity(c);
            c.Sensitivity = ClassificationTaxonomy.SensitivityRank(payload?.Sensitivity) > ClassificationTaxonomy.SensitivityRank(floor) ? payload!.Sensitivity!.ToLowerInvariant() : floor;
            c.Regulations = ClassificationTaxonomy.RegulationsFor(c);
            c.Confidence = 1;
            c.Method = "person";
            return c;
        }

        
        public static Classification ToClassification(this DataClassification source)
        {
            return MapToClassification(source);
        }

        public static List<Classification> ToClassificationList(this IEnumerable<DataClassification> source)
        {
            return source?.Select(MapToClassification)
                          .Where(c => c != null)
                          .ToList()
                   ?? new List<Classification>();
        }

        private static Classification MapToClassification(DataClassification source)
        {
            if (source == null) return null;

            bool isEmpty = string.IsNullOrWhiteSpace(source.CategoryKey)
                           && string.IsNullOrWhiteSpace(source.CategoryLabel)
                           && string.IsNullOrWhiteSpace(source.AttributeKey)
                           && string.IsNullOrWhiteSpace(source.AttributeLabel);

            if (isEmpty) return null;

            return new Classification
            {
                Kind = source.Kind,
                Unit = source.Unit,
                Sensitivity = source.Sensitivity ?? ClassificationTaxonomy.DefaultSensitivity(source),
                Regulations = source.Regulations ?? ClassificationTaxonomy.RegulationsFor(source),
                Confidence = source.Confidence,
                Evidence = source.Evidence,
                Method = source.Method,
                StorageIssue = source.StorageIssue,
                AllowedValues = source.AllowedValues,
                Semantic = new SemanticClassification
                {
                    Key = source.CategoryKey,
                    Label = source.CategoryLabel
                },
                Attribute = new AttributeClassification
                {
                    Key = source.AttributeKey,
                    Label = source.AttributeLabel
                }
            };
        }
    }

}


