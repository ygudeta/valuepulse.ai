using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents the base lightweight properties of a product.
    /// (Renamed from BaseLight)
    /// </summary>
    public class ProductBaseLight
    {
        public object Id { get; set; }
        public string Name { get; set; }
        public string? Note { get; set; }
        public string? ChatContext { get; set; }
        public string Status { get; set; } // TypeEnums.FlagsEntityStatus
        public string Kit { get; set; } // TypeEnums.FlagsProductKit
        public Certification Certification { get; set; }

        /// <summary>Use over the last 30 days as counts (queries, boards, people); never names. Set on the list and the page.</summary>
        [JsonPropertyName("usage")]
        public ProductUsage? Usage { get; set; }

        /// <summary>Set when the product is archived (cards and menus show Archived / Draft from it).</summary>
        [JsonPropertyName("archival")]
        public ProductArchival? Archival => string.Equals(Status, "archived", StringComparison.OrdinalIgnoreCase)
            ? new ProductArchival { Created = Certification?.ArchivedAt, Owner = Certification?.ArchivedBy, Note = Certification?.ArchiveNote }
            : null;
        /// <summary>internal (default), confidential or restricted</summary>
        public string Sensitivity { get; set; } = "internal";
        public Department Department { get; set; }

        [JsonPropertyName("symbol")]
        public string? Icon { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; }

        [JsonPropertyName("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();
    }
}
