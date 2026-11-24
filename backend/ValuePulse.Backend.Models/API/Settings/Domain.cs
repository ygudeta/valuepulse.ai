using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    
    public class Domain 
    {
        public Domain()
        {
            
            Id = Guid.NewGuid().ToString();
        }
        [JsonProperty("id")]
        public string Id { get; set; }  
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
