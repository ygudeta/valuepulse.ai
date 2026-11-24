namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents the payload for creating a new product.
    /// Inferred from the structure of TypeProducts.BaseFull and patterns in models.ts.
    /// </summary>
    public class ProductCreatePayload
    {
        public string Name { get; set; }
        public string? Note { get; set; }
        public string? ChatContext { get; set; }
        public string Status { get; set; }
        public string Department { get; set; }
        public List<string> Custodians { get; set; }
        public List<ProductApprovalPayload> Approvals { get; set; }
    }

    

}
