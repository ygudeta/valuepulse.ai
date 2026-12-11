using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    public class ProductApprovalResponse
    {
        public int Step { get; set; }
        public double Sla { get; set; }
        public UserLight Signatory { get; set; }
    }
}
