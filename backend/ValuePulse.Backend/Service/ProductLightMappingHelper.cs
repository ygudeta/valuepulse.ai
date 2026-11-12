using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;

namespace ValuePulse.Backend.Services
{
    /// <summary>
    /// Copies table icon/color from a resolved repository into product light DTOs.
    /// </summary>
    public static class ProductLightMappingHelper
    {
        public static void ApplyTableVisuals(ProductBaseLight? light, RepositoryBase? repository)
        {
            if (light == null || repository is not RepositoryTable rt)
                return;
            light.Icon = rt.Icon;
            light.Color = rt.Color;
        }
    }
}
