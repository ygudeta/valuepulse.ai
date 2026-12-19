using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents the certification status of a product.
    /// </summary>
    public class Certification
    {
        public string Status { get; set; } // TypeEnums.FlagsCertification
        public DateTime? Created { get; set; }
        public UserLight? Issuer { get; set; } 
        /// <summary>The reason given when it was certified (PUT /products/{id}/condition)</summary>
        public string? Note { get; set; }
        /// <summary>When, by whom and why it was archived (the product's Status is then "archived")</summary>
        public DateTime? ArchivedAt { get; set; }
        public UserLight? ArchivedBy { get; set; }
        public string? ArchiveNote { get; set; }
        /// <summary>Set while the product is deprecated (steered away from): reason, retire date and what to use instead.</summary>
        public Deprecation? Deprecated { get; set; }

        /// <summary>
        /// Whether a stored CertificationJson says "certified". Reads the Status field, so a deprecation reason that
        /// happens to contain the word never counts.
        /// </summary>
        public static bool IsCertifiedJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.NameEquals("status") || string.Equals(p.Name, "Status", StringComparison.OrdinalIgnoreCase))
                        return p.Value.ValueKind == System.Text.Json.JsonValueKind.String
                            && string.Equals(p.Value.GetString(), "certified", StringComparison.OrdinalIgnoreCase);
                return false;
            }
            catch (System.Text.Json.JsonException) { return false; }
        }
    }

    /// <summary>A deprecated asset: why, since when, when it goes away, and the replacement (a link, never a person's name).</summary>
    public class Deprecation
    {
        public DateTime At { get; set; }
        /// <summary>Id of the steward who deprecated it (shown to nobody; the audit log keeps the name)</summary>
        public string? ById { get; set; }
        public string Reason { get; set; } = "";
        /// <summary>The date the asset is meant to be retired by; informational, nothing is switched off on it</summary>
        public DateTime? RetireOn { get; set; }
        public long? ReplacementId { get; set; }
        public string? ReplacementName { get; set; }
    }

    /// <summary>Counts of use in the last 30 days.</summary>
    public class ProductUsage
    {
        public int Queries { get; set; }
        public int Boards { get; set; }
        public int People { get; set; }
        public int Days { get; set; } = 30;
    }

    /// <summary>The "archival" operation the product cards read: { created, owner, note }.</summary>
    public class ProductArchival
    {
        public DateTime? Created { get; set; }
        public UserLight? Owner { get; set; }
        public string? Note { get; set; }
    }
}
