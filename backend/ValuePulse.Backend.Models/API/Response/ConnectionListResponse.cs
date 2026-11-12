using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.Models.API.Response
{
    public class ConnectionListResponse : IApiResponse<Metadata, List<Connection>>
    {
        public Metadata Meta { get; set; }
        public List<Connection> Data { get; set; }
    }
}
