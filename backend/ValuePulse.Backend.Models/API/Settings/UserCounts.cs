using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    

    public class UserCountsUsers
    {
        [JsonProperty("owner")]
        public int? Owner { get; set; }
    }

    public class UserCountsRoles
    {
        [JsonProperty("owner")]
        public int? Owner { get; set; }

        [JsonProperty("member")]
        public int? Member { get; set; }
    }

    public class UserCountsJobs
    {
        [JsonProperty("owner")]
        public int? Owner { get; set; }

        [JsonProperty("assigned")]
        public int? Assigned { get; set; }

        [JsonProperty("linked")]
        public int? Linked { get; set; }
    }

    public class UserCountsThreads
    {
        [JsonProperty("owner")]
        public int? Owner { get; set; }

        [JsonProperty("helpers")]
        public int? Helpers { get; set; }

        [JsonProperty("linked")]
        public int? Linked { get; set; }
    }

    public class UserCountsConnections
    {
        [JsonProperty("owner")]
        public int? Owner { get; set; }

        [JsonProperty("linked")]
        public int? Linked { get; set; }
    }

    public class UserCountsProducts
    {
        [JsonProperty("owner")]
        public int? Owner { get; set; }

        [JsonProperty("requested")]
        public int? Requested { get; set; }

        [JsonProperty("approved")]
        public int? Approved { get; set; }

        [JsonProperty("rejected")]
        public int? Rejected { get; set; }

        [JsonProperty("expired")]
        public int? Expired { get; set; }

        [JsonProperty("escalated")]
        public int? Escalated { get; set; }

        [JsonProperty("linked")]
        public int? Linked { get; set; }
    }

    public class UserCounts
    {
        [JsonProperty("users")]
        public UserCountsUsers? Users { get; set; }

        [JsonProperty("roles")]
        public UserCountsRoles? Roles { get; set; }

        [JsonProperty("jobs")]
        public UserCountsJobs? Jobs { get; set; }

        [JsonProperty("threads")]
        public UserCountsThreads? Threads { get; set; }

        [JsonProperty("connections")]
        public UserCountsConnections? Connections { get; set; }

        [JsonProperty("products")]
        public UserCountsProducts? Products { get; set; }
    }
} 