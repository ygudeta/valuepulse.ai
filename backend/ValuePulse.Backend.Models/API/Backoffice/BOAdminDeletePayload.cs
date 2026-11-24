using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Backoffice
{
    public class BOAdminDeletePayload
    {
        [JsonPropertyName("admins")]
        public List<string> Admins { get; set; } = new();
    }
}
