using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Backoffice
{
    public class BOCompany : BOCompanyLight
    {
        [JsonPropertyName("owner")]
        public BOAdminLight? Owner { get; set; }
    }
}
