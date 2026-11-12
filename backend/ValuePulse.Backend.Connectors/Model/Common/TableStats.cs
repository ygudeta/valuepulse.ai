using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.Common
{
    
    public class TableStats
    {
        /// <summary>
        /// The name of the table.
        /// </summary>
        public string TableName { get; set; }

        /// <summary>
        /// The schema or owner of the table. Can be null if the concept doesn't apply or isn't available.
        /// </summary>
        public string? SchemaName { get; set; }

        /// <summary>
        /// The physical size of the table (and potentially its indexes, depending on the DB's reporting).
        /// Reported in bytes. Can be null if not readily available.
        /// </summary>
        public long? TableSizeInBytes { get; set; }

        /// <summary>
        /// Estimated or approximate total row count. May come from table statistics.
        /// Can be null if not readily available.
        /// Note: For some DBs, this might be the same as LiveRowCount or less accurate.
        /// </summary>
        public long? EstimatedRowCount { get; set; }

        /// <summary>
        /// The number of live tuples (rows visible to transactions).
        /// Explicitly available in some MVCC databases like PostgreSQL from stats views.
        /// Can be null if the database doesn't expose this metric directly.
        /// </summary>
        public long? LiveRowCount { get; set; }

        /// <summary>
        /// The number of dead tuples (rows marked for deletion but not yet removed).
        /// Explicitly available in some MVCC databases like PostgreSQL from stats views.
        /// Can be null if the database doesn't expose this metric directly.
        /// </summary>
        public long? DeadRowCount { get; set; }

        /// <summary>
        /// A timestamp indicating recent activity on the table.
        /// The exact meaning varies significantly by database system (e.g., last analyze, last vacuum,
        /// last DDL change, last DML proxy/timestamp). Can be null if not available.
        /// </summary>
        public DateTime? LastActivityTimestamp { get; set; }

        /// <summary>
        /// Describes what the LastActivityTimestamp represents for this specific database type
        /// (e.g., "Last Auto Analyze/Vacuum", "Last DDL Change", "Last DML Proxy", "Last DML Timestamp").
        /// Can be null if LastActivityTimestamp is null.
        /// </summary>
        public string? LastActivityDescription { get; set; }

        public string RawStatsInfo { get; set; }

        public override string ToString()
        {
            return $"Table: {SchemaName}.{TableName}, Size: {FormatBytes(TableSizeInBytes)}, Estimated Rows: {EstimatedRowCount?.ToString() ?? "N/A"}, Live Rows: {LiveRowCount?.ToString() ?? "N/A"}, Dead Rows: {DeadRowCount?.ToString() ?? "N/A"}, Last Activity: {LastActivityTimestamp?.ToString() ?? "N/A"} ({LastActivityDescription ?? "Unknown"})";
        }

        private static string FormatBytes(long? bytes)
        {
            if (bytes == null) return "N/A";
            string[] suffixes = { "Bytes", "KB", "MB", "GB", "TB", "PB", "EB" };
            int suffixIndex = 0;
            double doubleBytes = (double)bytes.Value;

            while (doubleBytes >= 1024 && suffixIndex < suffixes.Length - 1)
            {
                doubleBytes /= 1024;
                suffixIndex++;
            }

            return $"{doubleBytes:0.#} {suffixes[suffixIndex]}";
        }
    }
}
