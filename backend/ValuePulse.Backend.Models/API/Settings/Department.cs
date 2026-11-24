using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{


    /// <summary>
    /// Represents a department within a company.
    /// Corresponds to the 'TypeSettings.Department' type in types_02.d.ts.
    /// </summary>
    public class Department
    {
        [JsonProperty("id")]
        public string? Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("short")]
        public string? Short { get; set; }

        [JsonProperty("symbol")]
        public string? Symbol { get; set; }

        [JsonProperty("color")]
        public string? Color { get; set; }
    }

    

}
