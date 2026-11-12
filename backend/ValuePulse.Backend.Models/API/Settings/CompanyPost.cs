using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{

    public class CompanyPost
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; } // Corresponds to String(Flags.status)

        [JsonPropertyName("address")]
        public string Address { get; set; } // Full address

        [JsonPropertyName("note")]
        public string Note { get; set; }

        [JsonPropertyName("email")]
        public string Email { get; set; } // Valid E-Mail

        [JsonPropertyName("phone")]
        public string Phone { get; set; } // Formatted phone number

        [JsonPropertyName("handle")]
        public string? Handle { get; set; } // Social media @ handle (optional)

        [JsonPropertyName("industry")]
        public string? Industry { get; set; } // Industry key or custom industry name (optional)

        [JsonPropertyName("departments")]
        public List<Department> Departments { get; set; }

        [JsonPropertyName("payment")]
        public Payment? Payment { get; set; } // Optional; only replaces stored payment details when sent

        [JsonPropertyName("counts")]
        public Counts? Counts { get; set; }
    }
}
