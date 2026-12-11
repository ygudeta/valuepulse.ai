using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Base
{
    public interface IApiResponse<TMeta, TData>
    {
        /// <summary>
        /// Gets or sets the metadata associated with the response.
        /// </summary>
        TMeta Meta { get; set; }

        /// <summary>
        /// Gets or sets the data payload of the response.
        /// This can be a single object or a collection of objects,
        /// depending on the concrete type provided for TData.
        /// </summary>
        TData Data { get; set; }
    }

     
}
