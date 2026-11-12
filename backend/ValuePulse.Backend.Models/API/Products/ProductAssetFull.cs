using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a full-featured data asset product. 
    /// </summary>    

    public class ProductAssetFull : ProductBaseFull
    {
        public ConnectionLight Connection { get; set; }
        public RepositoryBase Repository { get; set; }
    }
}
