using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace ValuePulse.Backend.Models.API.Settings
{
    public class Permission
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }
    }

    public class Scope
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("permissions")]
        public List<Permission> Permissions { get; set; }
    }

    

    
 


    public class Role
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("created")]
        public DateTime Created { get; set; }

        [JsonProperty("users")]
        public int Users { get; set; }

        [JsonProperty("note")]
        public string Note { get; set; }

        [JsonProperty("owner")]
        public UserLight Owner { get; set; }

        [JsonProperty("company")]
        public CompanyLight Company { get; set; }

        [JsonProperty("scopes")]
        public List<Scope> Scopes { get; set; }

        [JsonProperty("counts")]
        public RoleCounts Counts { get; set; }

        [JsonProperty("members")]
        public List<User> Members { get; set; }
    }
}