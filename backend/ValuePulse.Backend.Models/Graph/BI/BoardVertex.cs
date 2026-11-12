using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.Models.Graph
{
    [ValidateNever]
    public class BoardVertex : BoardFull
    {
        [JsonPropertyName("_key")]
        public string? Key { get; set; }

        [JsonPropertyName("_id")]
        public string? Id { get; set; }

        [JsonPropertyName("_rev")]
        public string? Rev { get; set; }

        [JsonPropertyName("companyId")]
        public long? CompanyId { get; set; }

        [JsonPropertyName("refreshed")]
        public DateTime? Refreshed { get; set; }

        /// <summary>Users who starred the board.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("favoritedBy")]
        public List<long>? FavoritedBy { get; set; }

        /// <summary>When each user last opened the board (user id -> UTC).</summary>
        [System.Text.Json.Serialization.JsonPropertyName("viewedBy")]
        public Dictionary<string, DateTime>? ViewedBy { get; set; }
    }
}
