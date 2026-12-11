using System;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Backoffice
{
    public class BOCustodian
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("phone")]
        public string Phone { get; set; } = string.Empty;
    }
}
