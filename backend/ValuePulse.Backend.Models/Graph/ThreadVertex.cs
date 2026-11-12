
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class ThreadVertex : ArangoVertex
    {
        public string Name { get; set; }
        public string Note { get; set; }
        public DateTime Created { get; set; }
        public long OwnerId { get; set; }
        public long CompanyId { get; set; }
        public List<Conversation> Conversations { get; set; }
    }
}
