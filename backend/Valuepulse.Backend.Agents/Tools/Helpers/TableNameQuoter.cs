using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.DialectRules;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static class TableNameQuoter
    {
        /// <summary>
        /// Takes a raw physical table name from the graph (e.g. "industry.airlines.booking"
        /// or "dbo.Orders" or just "orders") and returns it correctly quoted and formatted
        /// for the target SQL dialect. The output is safe to copy verbatim into SQL.
        /// </summary>
        public static string Quote(string rawName, string dialect)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return rawName;

            var normalized = string.IsNullOrWhiteSpace(dialect) ? null : DialectNormalizer.NormalizeForRules(dialect);

            return normalized?.ToLowerInvariant() switch
            {
                "databricks" => QuoteDatabricks(rawName),
                "bigquery" => QuoteBigQuery(rawName),
                "snowflake" => QuoteSnowflake(rawName),
                "tsql"
                or "mssql"
                or "sqlserver" => QuoteTSql(rawName),
                "oracle" => QuoteOracle(rawName),
                "postgres" or "postgresql" => QuotePostgres(rawName),
                "mysql" or "mariadb" or "clickhouse" => QuoteMySql(rawName), // backticks on database.table: valid in all three
                _ => rawName   // unknown dialect — emit raw, don't guess
            };
        }

        // ── Databricks ────────────────────────────────────────────────────────────
        // Three-part: `catalog`.`schema`.`table`
        // Two-part:   `schema`.`table`
        // One-part:   `table`
        // Backtick each segment individually. Never wrap the whole path in one backtick pair.
        private static string QuoteDatabricks(string raw)
        {
            var parts = raw.Split('.');
            return string.Join(".", parts.Select(p => $"`{p.Trim('`')}`"));
        }

        // ── BigQuery ──────────────────────────────────────────────────────────────
        // BigQuery quotes the ENTIRE dotted path inside a SINGLE pair of backticks
        // (the dots are interpreted as project/dataset/table separators inside the quotes).
        // Per-segment quoting like `proj`.`ds`.`tbl` is INVALID and raises
        // "Unrecognized name: `proj`". Project ids commonly contain hyphens, so quoting is required.
        private static string QuoteBigQuery(string raw)
        {
            var cleaned = raw.Trim('`');
            // BigLake Iceberg names have four parts (project.catalog.namespace.table): one pair of backticks around all
            // four makes BigQuery read "project.catalog" as the project id, so quote each part on its own
            var parts = cleaned.Split('.');
            if (parts.Length >= 4) return string.Join(".", parts.Select(p => $"`{p.Trim('`')}`"));
            return $"`{cleaned}`";
        }

        // ── Snowflake ─────────────────────────────────────────────────────────────
        // Snowflake stores UNQUOTED identifiers as UPPERCASE and resolves them
        // case-insensitively (e.g. `customer` -> `CUSTOMER`). A double-quoted
        // identifier is CASE-SENSITIVE, so quoting a lowercase name like "customer"
        // makes Snowflake look for lowercase `customer` and FAIL against the stored
        // `CUSTOMER`. Metadata usually arrives lowercase, so we must NOT quote just
        // because of casing. Quote ONLY when a char can't legally appear unquoted
        // (spaces, hyphens, etc.), and uppercase the contents inside the quotes so
        // the case-sensitive match resolves to the stored UPPER form.
        private static string QuoteSnowflake(string raw)
        {
            var parts = raw.Split('.');
            return string.Join(".", parts.Select(p =>
            {
                p = p.Trim('"');
                bool mustQuote = p.Any(c => !(char.IsLetterOrDigit(c) || c == '_'));
                if (!mustQuote) return p;
                return $"\"{p.ToUpperInvariant().Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
            }));
        }

        // ── T-SQL / SQL Server ────────────────────────────────────────────────────
        // [schema].[table] or [catalog].[schema].[table]
        private static string QuoteTSql(string raw)
        {
            var parts = raw.Split('.');
            return string.Join(".", parts.Select(p => $"[{p.Trim('[', ']')}]"));
        }

        // ── Oracle ────────────────────────────────────────────────────────────────
        // "SCHEMA"."TABLE" — Oracle stores unquoted names as UPPERCASE
        // Preserve original casing via double-quotes so quoted names match storage.
        // If metadata stored catalog.service.schema as three segments, SQL only allows schema.table — use last two parts.
        private static string QuoteOracle(string raw)
        {
            var parts = raw.Split('.');
            if (parts.Length >= 3)
                parts = parts.TakeLast(2).ToArray();
            return string.Join(".", parts.Select(p => $"\"{p.Trim('"')}\""));
        }

        // ── Postgres ──────────────────────────────────────────────────────────────
        // "schema"."table" — Postgres stores unquoted as lowercase
        private static string QuotePostgres(string raw)
        {
            var parts = raw.Split('.');
            return string.Join(".", parts.Select(p => $"\"{p.Trim('"')}\""));
        }

        // ── MySQL ─────────────────────────────────────────────────────────────────
        // `schema`.`table`
        private static string QuoteMySql(string raw)
        {
            var parts = raw.Split('.');
            return string.Join(".", parts.Select(p => $"`{p.Trim('`')}`"));
        }
    }
}
