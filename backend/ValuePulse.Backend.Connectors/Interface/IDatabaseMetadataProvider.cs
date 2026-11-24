using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Interface
{
    public interface IDatabaseMetadataProvider
    {
        Task<List<DatabaseSchema>> GetSchemasAsync();
        Task<List<DatabaseTable>> GetTablesAsync(string schema);
        Task<List<DatabaseColumn>> GetColumnsAsync(string schema, string table);
        Task<List<DatabaseConstraint>> GetConstraintsAsync(string schema, string table);
        Task<List<string>> GetPrimaryKeysAsync(string schema, string table);
    }
}
