using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.Search
{
    namespace ValuePulse.Backend.Connectors.Search.Models
    {
        /// <summary>
        /// A base class for all searchable asset documents.
        /// </summary>
        public abstract class BaseSearchDocument
        {
            public string AssetType { get; protected set; }
            public long CompanyId { get; set; }
            public string ConnectionId { get; set; }
        }
    }
}
