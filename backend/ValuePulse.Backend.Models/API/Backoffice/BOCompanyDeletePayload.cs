using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Backoffice
{
    public class BOCompanyDeletePayload
    {
        [JsonPropertyName("companies")]
        public List<string> Companies { get; set; } = new();
    }
}
