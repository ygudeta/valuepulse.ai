using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Reconstructs properly quoted multi-part SQL identifiers from their component parts.
    /// Table paths use <see cref="TableNameQuoter"/> (dialect-correct, including Snowflake conditional quoting).
    /// Column references use <see cref="FormatColumnIdentifier"/>.
    /// </summary>
    public static class SqlIdentifierHelper
    {
        /// <summary>
        /// Single-segment identifier — delegates to <see cref="FormatColumnIdentifier"/> for dialect-correct quoting.
        /// </summary>
        public static string QuoteIdentifier(string name, string dialect)
        {
            return FormatColumnIdentifier(name, dialect);
        }

        /// <summary>
        /// Formats a column name for SQL in the given dialect (escapes embedded quotes/backticks as needed).
        /// Snowflake: unquoted when the name is uppercase/digits/underscore only; otherwise double-quoted.
        /// </summary>
        public static string FormatColumnIdentifier(string name, string dialect)
        {
            if (string.IsNullOrWhiteSpace(name)) return name;

            var d = string.IsNullOrWhiteSpace(dialect) ? "mysql" : DialectNormalizer.NormalizeForRules(dialect);

            return d switch
            {
                "snowflake" => FormatSnowflakeIdentifier(name),
                "databricks" or "bigquery" => $"`{name.Replace("`", "``", StringComparison.Ordinal)}`",
                "tsql" => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]",
                "oracle" or "postgres" or "postgresql" => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"",
                "mysql" or "clickhouse" => $"`{name.Replace("`", "``", StringComparison.Ordinal)}`",
                _ => name
            };
        }

        private static string FormatSnowflakeIdentifier(string name)
        {
            // See TableNameQuoter.QuoteSnowflake: never quote just because of casing.
            // Quoting a lowercase name forces case-sensitive lowercase matching, which
            // breaks against Snowflake's uppercase storage. Quote only on unsafe chars
            // and uppercase the contents inside the quotes.
            var trimmed = name.Trim().Trim('"');
            bool mustQuote = trimmed.Any(c => !(char.IsLetterOrDigit(c) || c == '_'));
            if (!mustQuote) return trimmed;
            return $"\"{trimmed.ToUpperInvariant().Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        /// <summary>
        /// Builds a fully qualified, properly quoted table reference from component parts.
        /// Oracle uses <c>schema.table</c> only — <paramref name="databaseName"/> is ignored (it often holds a service/catalog label, not a SQL qualifier).
        /// </summary>
        public static string BuildQuotedFullName(string databaseName, string schemaName, string tableName, string dialect)
        {
            var d = string.IsNullOrWhiteSpace(dialect) ? null : DialectNormalizer.NormalizeForRules(dialect);

            // MySQL has no catalog level: a database IS a schema, so a name is schema.table (database.schema.table is a syntax error)
            if (d is "mysql" or "clickhouse")
            {
                var schema = !string.IsNullOrWhiteSpace(schemaName) ? schemaName : databaseName;
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(schema)) parts.Add(schema);
                if (!string.IsNullOrWhiteSpace(tableName)) parts.Add(tableName);
                if (parts.Count == 0) return "";
                return TableNameQuoter.Quote(string.Join(".", parts), dialect);
            }

            if (d == "oracle")
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(schemaName))
                    parts.Add(schemaName);
                if (!string.IsNullOrWhiteSpace(tableName))
                    parts.Add(tableName);
                if (parts.Count == 0) return "";
                return TableNameQuoter.Quote(string.Join(".", parts), dialect);
            }

            var allParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(databaseName))
                allParts.Add(databaseName);
            if (!string.IsNullOrWhiteSpace(schemaName))
                allParts.Add(schemaName);
            if (!string.IsNullOrWhiteSpace(tableName))
                allParts.Add(tableName);
            if (allParts.Count == 0) return "";
            return TableNameQuoter.Quote(string.Join(".", allParts), dialect);
        }

        /// <summary>
        /// Builds a quoted full name from a TableVertex's component fields.
        /// Falls back to splitting the bare FullName on dots if parts aren't populated.
        /// </summary>
        public static string BuildQuotedFullName(TableVertex table, string dialect)
        {
            if (table == null) return "";

            bool hasParts = !string.IsNullOrWhiteSpace(table.DataBaseName) || !string.IsNullOrWhiteSpace(table.SchemaName);

            if (hasParts)
                return BuildQuotedFullName(table.DataBaseName, table.SchemaName, table.Name, dialect);

            if (!string.IsNullOrWhiteSpace(table.FullName))
                return QuoteFullNameFromDottedString(table.FullName, dialect);

            return FormatColumnIdentifier(table.Name, dialect);
        }

        /// <summary>
        /// Takes a bare dotted string like "catalog.schema.table" and properly quotes each part.
        /// </summary>
        public static string QuoteFullNameFromDottedString(string dottedName, string dialect)
        {
            if (string.IsNullOrWhiteSpace(dottedName)) return dottedName;

            var cleaned = dottedName.Replace("`", "").Replace("\"", "").Replace("[", "").Replace("]", "");
            return TableNameQuoter.Quote(cleaned, dialect);
        }

        /// <summary>
        /// Builds a lookup from tableId/physicalName to properly quoted table name,
        /// using the TableVertex components from ScopedMetadata.
        /// </summary>
        public static Dictionary<string, string> BuildQuotedNameLookup(
            List<TableEmbeddingDto> scopedMetadata, string dialect)
        {
            var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (scopedMetadata == null) return lookup;

            foreach (var dto in scopedMetadata)
            {
                var table = dto.TableVertex;
                if (table == null) continue;

                var quoted = BuildQuotedFullName(table, dialect);

                if (!string.IsNullOrEmpty(table.Key) && !lookup.ContainsKey(table.Key))
                    lookup[table.Key] = quoted;

                if (!string.IsNullOrEmpty(table.Id) && !lookup.ContainsKey(table.Id))
                    lookup[table.Id] = quoted;

                if (!string.IsNullOrEmpty(table.FullName) && !lookup.ContainsKey(table.FullName))
                    lookup[table.FullName] = quoted;
            }

            return lookup;
        }
    }
}
