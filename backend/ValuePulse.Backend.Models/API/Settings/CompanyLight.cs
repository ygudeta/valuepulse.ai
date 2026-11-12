using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a light version of the Company object.
    /// (Assuming this structure based on 'Company.Light' description)
    /// </summary>
    public class CompanyLight
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("note")]
        public string? Note { get; set; }
    }
    
}
