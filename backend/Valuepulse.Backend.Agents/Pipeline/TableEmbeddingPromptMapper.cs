using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.AI;

namespace Valuepulse.Backend.Agents.Pipeline
{
    public static class TableEmbeddingPromptMapper
    {
        public static string MapToPrompt(List<TableEmbeddingDto> tables)
        {
            var sb = new StringBuilder();

            foreach (var tableDto in tables)
            {
                var table = tableDto.TableVertex;
                var stats = tableDto.TableStatsVertex;

                sb.AppendLine($"Table: {table.Name} (Schema: {table.SchemaName ?? "default"})");
                sb.AppendLine("Columns:");

                foreach (var col in tableDto.ColumnVertices)
                {
                    var flags = new List<string>();
                    if (col.IsPrimaryKey) flags.Add("PK");
                    if (col.IsForeignKey) flags.Add("FK");
                    if (col.IsNullable?.ToLower() == "yes" || col.IsNullable == "true") flags.Add("Nullable");

                    var flagsStr = flags.Count > 0 ? $" ({string.Join("/", flags)})" : "";

                    sb.AppendLine($"  - {col.Name} [{col.DataType}]{flagsStr}");
                }

                if (stats != null)
                {
                    var rows = stats.EstimatedRowCount?.ToString() ?? "N/A";
                    var size = stats.TableSizeInBytes?.ToString() ?? "N/A";
                    var lastActivity = stats.LastActivityTimestamp?.ToString("yyyy-MM-dd") ?? "N/A";

                    sb.AppendLine("Stats:");
                    sb.AppendLine($"  Rows: {rows}, Size: {size} bytes, LastActivity: {lastActivity}");
                }

                sb.AppendLine(); // blank line between tables
            }

            return sb.ToString().TrimEnd();
        }
    }

}
