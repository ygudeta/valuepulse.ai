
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
        /// <summary>last question asked (the sidebar lists the most recent first)</summary>
        public DateTime? Updated { get; set; }
        public long OwnerId { get; set; }
        public long CompanyId { get; set; }
        public List<Conversation> Conversations { get; set; }

        /// <summary>people it was shared with (view only)</summary>
        public List<long> SharedWith { get; set; }
        /// <summary>anyone in the company with the link can view it</summary>
        public bool LinkShared { get; set; }
        /// <summary>the thread this one was copied from (a shared chat someone continued)</summary>
        public string CopiedFrom { get; set; }

        public bool CanView(long userId, long companyId) =>
            CompanyId == companyId && (OwnerId == userId || LinkShared || (SharedWith?.Contains(userId) ?? false));
    }
}
