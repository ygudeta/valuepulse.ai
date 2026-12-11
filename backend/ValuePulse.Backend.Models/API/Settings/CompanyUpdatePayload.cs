using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payload for updating a Company.
    /// Corresponds to the 'payload' of 'Companies.Update' in models_02.d.ts,
    /// which is 'Omit<TypeSettings.CompanyFull, "created" | "owner">'.
    /// </summary>
    public class CompanyUpdatePayload
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("note")]
            public string? Note { get; set; }

            [JsonProperty("status")]
            public string Status { get; set; }

            [JsonProperty("address")]
            public string Address { get; set; }

            [JsonProperty("email")]
            public string Email { get; set; }

            [JsonProperty("phone")]
            public string Phone { get; set; }

            [JsonProperty("handle")]
            public string? Handle { get; set; }

            [JsonProperty("payment")]
            public CompanyPayment? Payment { get; set; }

            [JsonProperty("departments")]
            public List<Department>? Departments { get; set; }
        }
    
}
