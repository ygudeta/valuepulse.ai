using Microsoft.AspNetCore.Mvc;

namespace ValuePulse.Backend.Models.API.Settings
{
    public class RoleFilter
    {
        [FromQuery(Name = "status")]
        public string? Status { get; set; }
    }
}
