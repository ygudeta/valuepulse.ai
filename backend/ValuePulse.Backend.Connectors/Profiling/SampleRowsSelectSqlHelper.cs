using System.Linq;
using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.Profiling
{
    internal static class SampleRowsSelectSqlHelper
    {
        /// <summary>Returns comma-separated quoted identifiers, or "*" if there are no columns.</summary>
        public static string SelectColumnsFromTable(ISqlDialectProfileProvider provider, UnifiedTable table)
        {
            if (table.Columns == null || !table.Columns.Any())
                return "*";
            return string.Join(", ", table.Columns.Select(c => provider.QuoteIdentifier(c.Name)));
        }
    }
}
