using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Helpers
{
    public static class SchemaHashUtil
    {
        /// <summary>
        /// Computes a deterministic hash based on column definitions.
        /// </summary>
        public static string ComputeHash(IEnumerable<IColumnMetadata> columns)
        {
            if (columns == null || !columns.Any()) return "EMPTY_SCHEMA";

            // 1. Sort columns by name to ensure consistent ordering regardless of DB return order
            var sortedCols = columns.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase);

            var sb = new StringBuilder();

            foreach (var col in sortedCols)
            {
                // 2. Append critical schema attributes
                sb.Append(col.Name.ToLowerInvariant()).Append('|'); // Name
                sb.Append(col.DataType.ToLowerInvariant()).Append('|'); // Type
                sb.Append(col.IsNullable ? "1" : "0").Append('|'); // Nullability

                // Add PrimaryKey/ForeignKey status if your models support it generically, 
                // otherwise stick to the three above.
                sb.Append(';'); // Separator
            }

            // 3. Compute SHA256 Hash
            using (var sha256 = SHA256.Create())
            {
                byte[] bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return Convert.ToBase64String(bytes);
            }
        }
    }

    // Interface to ensure all your connector models (DatabricksColumn, SnowflakeColumn, etc.) work with this
    public interface IColumnMetadata
    {
        string Name { get; }
        string DataType { get; }
        bool IsNullable { get; }
    }
}
