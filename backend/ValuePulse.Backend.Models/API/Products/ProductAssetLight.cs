using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a lightweight data asset product.
    /// (Renamed from AssetLight)
    /// </summary>
    public class ProductAssetLight : ProductBaseLight
    {
        public ConnectionLight Connection { get; set; }
        public RepositoryBase Repository { get; set; }
    }
}
