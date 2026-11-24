using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents the full detailed properties of a product, extending the base light version.
    /// (Renamed from BaseFull)
    /// </summary>
    public class ProductBaseFull : ProductBaseLight
    {
        [JsonPropertyName("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();

        public double Sla { get; set; }
        public DateTime Created { get; set; }
        public UserLight Owner { get; set; }
        public List<ProductApprovalResponse> Approvals { get; set; }
        public List<UserLight> Custodians { get; set; }
    }

    
}
