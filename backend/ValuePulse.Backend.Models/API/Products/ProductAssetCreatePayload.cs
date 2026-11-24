namespace ValuePulse.Backend.Models.API.Products
{
    public class ProductAssetCreatePayload : ProductCreatePayload
    {
        public long? Connection { get; set; }

        public List<string> Repository { get; set; }
    } 
}
