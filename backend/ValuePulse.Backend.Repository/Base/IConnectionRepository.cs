using DatabaseSchemaExtractor;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.Repository.Base
{
    public interface IConnectionRepository
    {
        Task<string> SaveMetadataAsync(long connectionId, ConnectionDB authConnection, CancellationToken cancellationToken);
    }

}
