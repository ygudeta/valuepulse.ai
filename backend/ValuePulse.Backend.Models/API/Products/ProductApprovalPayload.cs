namespace ValuePulse.Backend.Models.API.Products
{
    public class ProductApprovalPayload
    {
        public int Step { get; set; }
        public double Sla { get; set; }
        public string Signatory { get; set; }
    }
}
