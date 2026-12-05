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
    }

    /// <summary>The "archival" operation the product cards read: { created, owner, note }.</summary>
    public class ProductArchival
    {
        public DateTime? Created { get; set; }
        public UserLight? Owner { get; set; }
        public string? Note { get; set; }
    }
}
