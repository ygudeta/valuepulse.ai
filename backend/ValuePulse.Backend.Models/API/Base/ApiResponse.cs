using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Base
{
    public class ApiResponse<T> : IApiResponse<Metadata, T>
    {
        public Metadata Meta { get; set; }
        public T Data { get; set; }
    }
}
