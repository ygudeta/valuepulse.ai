namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a lightweight 360 product, composed of multiple assets.
    /// (Renamed from ThreeSixtyLight)
    /// </summary>
    public class ProductThreeSixtyLight : ProductBaseLight
    {
        public List<ProductAssetLight> Assets { get; set; }
    }
}
