using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a full-featured 360 product.
    /// (Renamed from ThreeSixtyFull)
    /// </summary>
    public class ProductThreeSixtyFull : ProductBaseFull
    {
        public List<ProductAssetLight> Assets { get; set; }
    }
}
