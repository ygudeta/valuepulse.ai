using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents query parameters for filtering, sorting, and pagination of connections.
    /// </summary>
    public class ConnectionQuery
    {
        /// <summary>
        /// Gets or sets the data model to use (e.g., "light", "semi", "full").
        /// </summary>
        [JsonProperty("model")]
        public string? Model { get; set; }

        /// <summary>
        /// Gets or sets the text string to search for.
        /// </summary>
        [JsonProperty("search")]
        public string? Search { get; set; }

        /// <summary>
        /// Gets or sets the maximum number of records to return.
        /// </summary>
        [JsonProperty("limit")]
        public int? Limit { get; set; } // Using int? as limit might be optional or have a default

        /// <summary>
        /// Gets or sets the number of records to skip from the beginning of the result set.
        /// </summary>
        [JsonProperty("skip")]
        public int? Skip { get; set; } // Using int? as skip might be optional or have a default

        /// <summary>
        /// Gets or sets the field(s) by which to sort the records.
        /// </summary>
        [JsonProperty("sort")]
        public string? Sort { get; set; }

        /// <summary>
        /// Gets or sets the sort order (e.g., "ascending", "descending").
        /// </summary>
        [JsonProperty("order")]
        public string? Order { get; set; }
    }



}
