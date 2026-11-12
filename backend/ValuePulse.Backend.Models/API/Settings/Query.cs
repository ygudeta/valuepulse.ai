using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{

    /// <summary>
    /// Represents query parameters for filtering, sorting, and pagination.
    /// </summary>
    public class Query
    {
        [FromQuery(Name = "model")]
        public string? Model { get; set; }

        [FromQuery(Name = "search")]
        public string? Search { get; set; }

        [FromQuery(Name = "limit")]
        public int? Limit { get; set; }

        [FromQuery(Name = "skip")]
        public int? Skip { get; set; }

        [FromQuery(Name = "sort")]
        public string? Sort { get; set; }

        [FromQuery(Name = "order")]
        public string? Order { get; set; }
    }



}
