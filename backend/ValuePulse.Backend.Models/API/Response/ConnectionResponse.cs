using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.Models.API.Response
{
    public class ConnectionResponse : IApiResponse<Metadata, Connection>
    {
        public Metadata Meta { get; set; }
        public Connection Data { get; set; }
    }
}
