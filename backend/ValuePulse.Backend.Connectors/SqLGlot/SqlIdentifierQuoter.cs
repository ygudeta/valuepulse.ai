using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.Connectors.SqLGlot
{
    /// <summary>
    /// Pre-processes raw user SQL so that identifiers containing special characters
    /// (hyphens, spaces, reserved words) are properly quoted for the target dialect
    /// BEFORE the SQL reaches the SqlGlot transpile / pagination endpoints.
    ///
    /// This prevents SqlGlot from mis-parsing names like
    /// <c>jgr-lakehouse-dev.russell-silver.cleaned_vehicle_locations</c> as subtraction
    /// expressions and returning HTTP 500.
    /// </summary>
    public static class SqlIdentifierQuoter
    {
        // ── Dialect → quote-character map ──────────────────────────────────────

        private enum QuoteStyle { Backtick, DoubleQuote, Bracket }

        private static readonly Dictionary<string, QuoteStyle> _dialectQuotes = new()
        {
            ["databricks"] = QuoteStyle.Backtick,
            ["mysql"]      = QuoteStyle.Backtick,
            ["mariadb"]    = QuoteStyle.Backtick,
            ["bigquery"]   = QuoteStyle.Backtick,
            ["spark"]      = QuoteStyle.Backtick,
            ["hive"]       = QuoteStyle.Backtick,
            ["postgres"]   = QuoteStyle.DoubleQuote,
            ["postgresql"] = QuoteStyle.DoubleQuote,
            ["oracle"]     = QuoteStyle.DoubleQuote,
            ["snowflake"]  = QuoteStyle.DoubleQuote,
            ["redshift"]   = QuoteStyle.DoubleQuote,
            ["presto"]     = QuoteStyle.DoubleQuote,
            ["trino"]      = QuoteStyle.DoubleQuote,
            ["duckdb"]     = QuoteStyle.DoubleQuote,
            ["sqlite"]     = QuoteStyle.DoubleQuote,
            ["clickhouse"] = QuoteStyle.DoubleQuote,
            ["tsql"]       = QuoteStyle.Bracket,
        };

        // Matches a dotted identifier chain: word.word.word where each segment
        // may contain letters, digits, underscores and HYPHENS.
        // Requires at least one dot so we don't touch bare column names.
        private static readonly Regex DottedIdentifierChain = new(
            @"[a-zA-Z_][a-zA-Z0-9_\-]*(?:\.[a-zA-Z_][a-zA-Z0-9_\-]*)+",
            RegexOptions.Compiled);

        /// <summary>
        /// Quotes unquoted hyphenated identifiers in <paramref name="sql"/> using the
        /// quoting convention for <paramref name="dialect"/> (sqlglot dialect string).
        /// Also strips a trailing semicolon that can break the transpile step.
        /// </summary>
        public static string QuoteIdentifiers(string sql, string dialect)
        {
            if (string.IsNullOrWhiteSpace(sql))
                return sql;

            var style = GetQuoteStyle(dialect);

            // 1. Strip trailing semicolons — SqlGlot chokes on them.
            sql = sql.TrimEnd();
            var trailing = "";
            while (sql.EndsWith(";"))
            {
                trailing = ";" + trailing;
                sql = sql[..^1].TrimEnd();
            }

            // 2. Mask every quoted section (string literals + already-quoted identifiers)
            //    so the regex only operates on raw code.
            var placeholders = new List<string>();
            var masked = MaskQuotedSections(sql, placeholders);

            // 3. Find dotted identifier chains and quote segments that contain hyphens.
            masked = QuoteChainedIdentifiers(masked, style);

            // 4. Restore placeholders.
            for (var j = 0; j < placeholders.Count; j++)
                masked = masked.Replace($" \u0001PH{j}\u0001 ", placeholders[j]);

            return masked + trailing;
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        private static QuoteStyle GetQuoteStyle(string dialect)
        {
            if (!string.IsNullOrWhiteSpace(dialect) &&
                _dialectQuotes.TryGetValue(dialect.ToLowerInvariant(), out var style))
                return style;
            return QuoteStyle.DoubleQuote; // safest ANSI default
        }

        private static (string Open, string Close) GetQuoteChars(QuoteStyle style) => style switch
        {
            QuoteStyle.Backtick   => ("`", "`"),
            QuoteStyle.Bracket    => ("[", "]"),
            _                      => ("\"", "\""),
        };

        /// <summary>
        /// Replaces every single-quoted string, backtick-quoted identifier,
        /// double-quoted identifier, and bracket-quoted identifier with a
        /// unique placeholder so the chain regex won't touch their contents.
        /// </summary>
        private static string MaskQuotedSections(string sql, List<string> placeholders)
        {
            var sb = new StringBuilder(sql.Length);
            var i = 0;

            while (i < sql.Length)
            {
                var c = sql[i];

                // Single-quoted string literal  '…'  (handles '' escapes)
                if (c == '\'')
                {
                    var end = ScanQuoted(sql, i, '\'', '\'');
                    Capture(sb, placeholders, sql, i, end);
                    i = end;
                    continue;
                }

                // Backtick-quoted identifier  `…`
                if (c == '`')
                {
                    var end = ScanQuoted(sql, i, '`', '`');
                    Capture(sb, placeholders, sql, i, end);
                    i = end;
                    continue;
                }

                // Double-quoted identifier / string  "…"
                if (c == '"')
                {
                    var end = ScanQuoted(sql, i, '"', '"');
                    Capture(sb, placeholders, sql, i, end);
                    i = end;
                    continue;
                }

                // Bracket-quoted identifier  […]
                if (c == '[')
                {
                    var end = ScanQuoted(sql, i, '[', ']');
                    Capture(sb, placeholders, sql, i, end);
                    i = end;
                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }

        /// <summary>
        /// Finds the index just past the closing quote starting at <paramref name="start"/>.
        /// Handles doubled-quote escapes (e.g. <c>''</c>, <c>""</c>, <c>``</c>).
        /// </summary>
        private static int ScanQuoted(string sql, int start, char open, char close)
        {
            var i = start + 1;
            while (i < sql.Length)
            {
                if (sql[i] == close)
                {
                    // doubled escape?
                    if (i + 1 < sql.Length && sql[i + 1] == close)
                    {
                        i += 2;
                        continue;
                    }
                    return i + 1;
                }
                i++;
            }
            return sql.Length; // unterminated — take the rest
        }

        private static void Capture(StringBuilder sb, List<string> placeholders, string sql, int start, int end)
        {
            placeholders.Add(sql[start..end]);
            sb.Append($" \u0001PH{placeholders.Count - 1}\u0001 ");
        }

        /// <summary>
        /// Applies the chain regex, splitting each match by '.' and quoting any
        /// segment that contains a hyphen (or other non-word char).
        /// </summary>
        private static string QuoteChainedIdentifiers(string masked, QuoteStyle style)
        {
            var (openQ, closeQ) = GetQuoteChars(style);

            return DottedIdentifierChain.Replace(masked, match =>
            {
                var chain = match.Value;
                var segments = chain.Split('.');

                // If no segment needs quoting, leave the whole chain untouched.
                var needsQuoting = false;
                foreach (var seg in segments)
                {
                    if (SegmentNeedsQuoting(seg))
                    {
                        needsQuoting = true;
                        break;
                    }
                }

                if (!needsQuoting)
                    return chain;

                // Quote every segment for consistency.
                for (var j = 0; j < segments.Length; j++)
                {
                    if (SegmentNeedsQuoting(segments[j]))
                        segments[j] = $"{openQ}{segments[j]}{closeQ}";
                }

                return string.Join(".", segments);
            });
        }

        /// <summary>
        /// Returns true when a bare identifier segment contains characters that
        /// require quoting (hyphen, space, or other non-alphanumeric/underscore chars).
        /// </summary>
        private static bool SegmentNeedsQuoting(string segment)
        {
            foreach (var ch in segment)
            {
                if (ch != '_' && !char.IsLetterOrDigit(ch))
                    return true;
            }
            return false;
        }
    }
}
