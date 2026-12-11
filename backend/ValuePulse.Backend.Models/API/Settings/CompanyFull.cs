using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a full, detailed Company object.
    /// Corresponds to the 'TypeSettings.CompanyFull' type in types_02.d.ts.
    /// </summary>
    public class CompanyFull
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("note")]
            public string? Note { get; set; }

            [JsonProperty("status")]
            public string Status { get; set; }

            [JsonProperty("created")]
            public DateTime Created { get; set; }

            [JsonProperty("owner")]
            public UserLight Owner { get; set; }

            [JsonProperty("address")]
            public string Address { get; set; }

            [JsonProperty("email")]
            public string Email { get; set; }

            [JsonProperty("phone")]
            public string Phone { get; set; }

            [JsonProperty("handle")]
            public string? Handle { get; set; }

            [JsonProperty("industry")]
            public string? Industry { get; set; }

            [JsonProperty("payment")]
            public CompanyPayment? Payment { get; set; }

            [JsonProperty("departments")]
            public List<Department>? Departments { get; set; }
        }
    
    

}
