using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Enum
{  

    /// <summary>
    /// Represents a platform object based on the provided JSON structure.
    /// </summary>
    //public class Platform
    //{
    //    [JsonProperty("key")]
    //    public string Key { get; set; }

    //    [JsonProperty("label")]
    //    public string Label { get; set; }

    //    [JsonProperty("image")]
    //    public string Image { get; set; }

    //    [JsonProperty("type")]
    //    public string Type { get; set; }

    //    [JsonProperty("connections")]
    //    public int Connections { get; set; }

    //    [JsonProperty("auth")]
    //    public List<string> Auth { get; set; }

    //    //[JsonProperty("resource")]
    //    //public ResourceDetails Resource { get; set; }

    //    [JsonProperty("resource")]
    //    public ResourceParameter Resource { get; set; }
    //}

    public class Platform
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("image")]
        public string Image { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("auth")]
        public List<string> Auth { get; set; }

        [JsonProperty("resource")]
        public List<ResourceParameter> Resource { get; set; }
    }

   


}
