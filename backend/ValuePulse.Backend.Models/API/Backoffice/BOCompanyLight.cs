using System;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Backoffice
{
    public class BOCompanyLight
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; set; } = "active";

        [JsonPropertyName("created")]
        public DateTime Created { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("phone")]
        public string Phone { get; set; } = string.Empty;

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("custodian")]
        public BOCustodian Custodian { get; set; } = new();

        /// <summary>the tenant (company) this back-office record is for</summary>
        [JsonPropertyName("companyId")]
        public long? CompanyId { get; set; }
    }
}
