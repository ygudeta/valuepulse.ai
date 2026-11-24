using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payment details for a company.
    /// Corresponds to the nested 'payment' object in 'TypeSettings.CompanyFull'.
    /// </summary>
    public class CompanyPayment
        {
            [JsonProperty("bank")]
            public string? Bank { get; set; }

            [JsonProperty("holder")]
            public string? Holder { get; set; }

            [JsonProperty("account")]
            public string? Account { get; set; }
        }
    
}
