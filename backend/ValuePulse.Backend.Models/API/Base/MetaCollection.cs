using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Base
{
    /// <summary>
    /// Represents metadata for a collection or list response, including pagination, sorting, and filtering details.
    /// Corresponds to the 'Meta.Collection' type in models_02.d.ts.
    /// </summary>
    public class MetaCollection
    {
        [JsonProperty("search", NullValueHandling = NullValueHandling.Ignore)]
        public string? Search { get; set; }

        [JsonProperty("limit", NullValueHandling = NullValueHandling.Ignore)]
        public int? Limit { get; set; }

        [JsonProperty("skip", NullValueHandling = NullValueHandling.Ignore)]
        public int? Skip { get; set; }

        [JsonProperty("total", NullValueHandling = NullValueHandling.Ignore)]
        public int? Total { get; set; }

        [JsonProperty("sort", NullValueHandling = NullValueHandling.Ignore)]
        public string? Sort { get; set; }

        [JsonProperty("order", NullValueHandling = NullValueHandling.Ignore)]
        public string? Order { get; set; } // "ascending" or "descending"

        [JsonProperty("filters", NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, object>? Filters { get; set; }
    }

}
