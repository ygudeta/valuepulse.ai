using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO;

namespace Valuepulse.Backend.Agents.Agents.Metadata
{
    public interface IMetadataGroundingAgent
    {
        Task<MetadataGroundingResult> GroundRequestAsync(string userMessage, List<TableInfo> authorizedMetadata);
    }

   


}
