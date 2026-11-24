using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents the certification status of a product.
    /// </summary>
    public class Certification
    {
        public string Status { get; set; } // TypeEnums.FlagsCertification
        public DateTime? Created { get; set; }
        public UserLight? Issuer { get; set; } 
    }
}
