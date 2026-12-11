using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Base
{
    /// <summary>
    /// Represents a metadata structure containing a referrer URL.
    /// </summary>
    public class MetaWithReferrer
    {
        [JsonProperty("referrer")]
        public string Referrer { get; set; }
    }
}
