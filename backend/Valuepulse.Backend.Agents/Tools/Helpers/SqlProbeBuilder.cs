using System;
using ValuePulse.Backend.DialectRules;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Builds dialect-correct SQL validation probes for relationship discovery.
    /// </summary>
    public static class SqlProbeBuilder
    {
        /// <summary>
        /// Builds a one-row probe query that validates a join between two tables.
        /// </summary>
        public static string BuildRelationshipValidationProbe(
            string leftTableQuoted,
            string rightTableQuoted,
            string leftColumnQuoted,
            string rightColumnQuoted,
            string dialect,
            string leftAlias = "a",
            string rightAlias = "b")
        {
            if (string.IsNullOrWhiteSpace(leftTableQuoted))
                throw new ArgumentException("Left table must not be empty.", nameof(leftTableQuoted));
            if (string.IsNullOrWhiteSpace(rightTableQuoted))
                throw new ArgumentException("Right table must not be empty.", nameof(rightTableQuoted));
            if (string.IsNullOrWhiteSpace(leftColumnQuoted))
                throw new ArgumentException("Left column must not be empty.", nameof(leftColumnQuoted));
            if (string.IsNullOrWhiteSpace(rightColumnQuoted))
                throw new ArgumentException("Right column must not be empty.", nameof(rightColumnQuoted));

            var normalized = DialectNormalizer.NormalizeForRules(dialect);
            var fromClause = $"FROM {leftTableQuoted} {leftAlias} JOIN {rightTableQuoted} {rightAlias} ON {leftAlias}.{leftColumnQuoted} = {rightAlias}.{rightColumnQuoted}";

            return normalized switch
            {
                "tsql" => $"SELECT TOP 1 1 {fromClause}",
                "oracle" => $"SELECT 1 {fromClause} FETCH FIRST 1 ROWS ONLY",
                _ => $"SELECT 1 {fromClause} LIMIT 1"
            };
        }
    }
}
