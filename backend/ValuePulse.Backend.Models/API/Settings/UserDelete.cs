using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the data structure for deleting one or more Users.
    /// </summary>
    public class UserDelete
    {
        
        [JsonProperty("users")]
        public List<string> Users { get; set; }
    }
}
