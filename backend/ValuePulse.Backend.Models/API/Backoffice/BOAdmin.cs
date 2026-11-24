using System;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Backoffice
{
    public class BOAdmin : BOAdminLight
    {
        [JsonPropertyName("owner")]
        public BOAdminLight? Owner { get; set; }
    }
}
