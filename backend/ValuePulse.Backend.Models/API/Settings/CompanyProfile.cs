using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{

    public class CompanyProfile
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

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
        public string Handle { get; set; }

        [JsonPropertyName("industry")]
        public string? Industry { get; set; } // Social media @ handle

        [JsonPropertyName("payment")]
        public Payment Payment { get; set; }

        [JsonPropertyName("counts")]
        public Counts Counts { get; set; }

        [JsonPropertyName("departments")]
        public List<Department> Departments { get; set; } // Departments in a company
    }

    public class PaymentDetails
    {
        [JsonPropertyName("bank")]
        public string? Bank { get; set; } // Bank name

        [JsonPropertyName("holder")]
        public string? Holder { get; set; } // Account holder name

        [JsonPropertyName("account")]
        public string? Account { get; set; } // Account ID or number
    }



    public class Payment
    {
        [JsonPropertyName("bank")]
        public string? Bank { get; set; }

        [JsonPropertyName("holder")]
        public string? Holder { get; set; }

        [JsonPropertyName("account")]
        public string? Account { get; set; }
    }

    public class Counts
    {
        [JsonPropertyName("users")]
        public int Users { get; set; }

        [JsonPropertyName("tasks")]
        public int Tasks { get; set; }

        [JsonPropertyName("threads")]
        public int Threads { get; set; }

        [JsonPropertyName("connections")]
        public int Connections { get; set; }

        [JsonPropertyName("roles")]
        public int Roles { get; set; }
    }

    public class PaymentInfoDto
    {
        [JsonPropertyName("payment")]
        public Payment Payment { get; set; }

        [JsonPropertyName("counts")]
        public Counts Counts { get; set; }
    }



}
