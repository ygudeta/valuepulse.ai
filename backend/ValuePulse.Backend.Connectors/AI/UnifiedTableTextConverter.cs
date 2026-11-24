using System.Text;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.AI
{
    public static class UnifiedTableTextConverter
    {
        public static string Build(UnifiedTable table, TableStatsVertex? stats = null)
        {
            var sb = new StringBuilder();

            sb.AppendLine($"Table: {table.Database}.{table.Schema}.{table.Name}");
            sb.AppendLine($"Type: {table.Type}");
            if (!string.IsNullOrWhiteSpace(table.SourceSystem))
                sb.AppendLine($"Source System: {table.SourceSystem}");
            if (table.CreatedAt.HasValue)
                sb.AppendLine($"Created At: {table.CreatedAt.Value:u}");
            if (table.LastModifiedAt.HasValue)
                sb.AppendLine($"Last Modified At: {table.LastModifiedAt.Value:u}");
            if (table.RowCount.HasValue)
                sb.AppendLine($"Row Count: {table.RowCount.Value:N0}");
            if (table.SizeInBytes.HasValue)
                sb.AppendLine($"Size: {FormatSize(table.SizeInBytes.Value)}");

            // Append stats if provided
            if (stats != null)
            {
                sb.AppendLine();
                sb.AppendLine("Additional Table Stats:");

                if (stats.EstimatedRowCount.HasValue)
                    sb.AppendLine($"- Estimated Rows: {stats.EstimatedRowCount.Value:N0}");
                if (stats.TableSizeInBytes.HasValue)
                    sb.AppendLine($"- Table Size: {FormatSize(stats.TableSizeInBytes.Value)}");
                if (stats.LiveRowCount.HasValue || stats.DeadRowCount.HasValue)
                {
                    sb.AppendLine($"- Live Rows: {stats.LiveRowCount?.ToString("N0") ?? "N/A"}, Dead Rows: {stats.DeadRowCount?.ToString("N0") ?? "N/A"}");
                }
                if (!string.IsNullOrWhiteSpace(stats.LastActivityDescription))
                {
                    var timestamp = stats.LastActivityTimestamp.HasValue ? stats.LastActivityTimestamp.Value.ToString("u") : "unknown";
                    sb.AppendLine($"- Last Activity: {stats.LastActivityDescription} at {timestamp}");
                }
            }

            sb.AppendLine();
            sb.AppendLine("Columns:");

            foreach (var column in table.Columns.OrderBy(c => c.OrdinalPosition ?? int.MaxValue))
            {
                sb.Append($"- {column.Name} ({column.DataType})");

                if (column.IsNullable == true)
                    sb.Append(", nullable");
                else if (column.IsNullable == false)
                    sb.Append(", not nullable");

                if (column.IsPrimaryKey == true)
                    sb.Append(", primary key");
                if (column.IsForeignKey == true)
                    sb.Append(", foreign key");

                if (!string.IsNullOrWhiteSpace(column.DefaultValue))
                    sb.Append($", default: {column.DefaultValue}");

                if (column.CharacterMaxLength.HasValue)
                    sb.Append($", max length: {column.CharacterMaxLength.Value}");

                if (column.NumericPrecision.HasValue)
                    sb.Append($", precision: {column.NumericPrecision.Value}");

                if (column.NumericScale.HasValue)
                    sb.Append($", scale: {column.NumericScale.Value}");

                if (!string.IsNullOrWhiteSpace(column.Description))
                    sb.Append($", description: {column.Description}");

                sb.AppendLine();
            }

            return sb.ToString();
        }

        private static string FormatSize(long sizeInBytes)
        {
            double size = sizeInBytes;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int unitIndex = 0;

            while (size >= 1024 && unitIndex < units.Length - 1)
            {
                size /= 1024;
                unitIndex++;
            }

            return $"{size:N2} {units[unitIndex]}";
        }
    }

}
