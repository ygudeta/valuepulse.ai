using System.Text;

namespace ValuePulse.Backend.Connectors.SqLGlot
{
    /// <summary>
    /// MariaDB SQL goes through sqlglot's MySQL dialect (sqlglot has no MariaDB dialect). That dialect writes the
    /// <c>x REGEXP 'p'</c> / <c>x RLIKE 'p'</c> operator back out as <c>REGEXP_LIKE(x, 'p')</c>, a MySQL 8 function MariaDB
    /// does not have ("FUNCTION db.REGEXP_LIKE does not exist"), so every regex check (quality reports' format rules, a
    /// person's own REGEXP) failed on MariaDB. This puts the operator back. Strings, quoted names and comments are left as
    /// they are; a REGEXP_LIKE with a third argument (match flags) has no operator form and is left unchanged.
    /// </summary>
    public static class MariaDbSql
    {
        private const string Fn = "REGEXP_LIKE";

        /// <summary>The SQL sqlglot returned, made runnable on MariaDB.</summary>
        public static string FromSqlGlot(string? sql)
        {
            if (string.IsNullOrEmpty(sql) || sql.IndexOf(Fn, StringComparison.OrdinalIgnoreCase) < 0) return sql ?? "";
            var sb = new StringBuilder(sql.Length);
            var i = 0;
            while (i < sql.Length)
            {
                var skip = SkipQuotedOrComment(sql, i);
                if (skip > i) { sb.Append(sql, i, skip - i); i = skip; continue; }

                if (IsFunctionAt(sql, i, out var open))
                {
                    var args = SplitArgs(sql, open, out var close);
                    if (args != null && args.Count == 2 && close > open)
                    {
                        sb.Append('(').Append(FromSqlGlot(args[0].Trim())).Append(" REGEXP ").Append(FromSqlGlot(args[1].Trim())).Append(')');
                        i = close + 1;
                        continue;
                    }
                }
                sb.Append(sql[i]);
                i++;
            }
            return sb.ToString();
        }

        private static bool IdentChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';

        /// <summary>True when REGEXP_LIKE starts a call at <paramref name="i"/>; <paramref name="open"/> is its '('.</summary>
        private static bool IsFunctionAt(string s, int i, out int open)
        {
            open = -1;
            if (i + Fn.Length > s.Length || string.Compare(s, i, Fn, 0, Fn.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
            if (i > 0 && (IdentChar(s[i - 1]) || s[i - 1] == '.' || s[i - 1] == '`')) return false;
            var j = i + Fn.Length;
            if (j < s.Length && IdentChar(s[j])) return false;
            while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
            if (j >= s.Length || s[j] != '(') return false;
            open = j;
            return true;
        }

        /// <summary>The top-level arguments of the call whose '(' is at <paramref name="open"/>; null when it isn't closed.</summary>
        private static List<string>? SplitArgs(string s, int open, out int close)
        {
            close = -1;
            var args = new List<string>();
            var depth = 0;
            var start = open + 1;
            var i = open + 1;
            while (i < s.Length)
            {
                var skip = SkipQuotedOrComment(s, i);
                if (skip > i) { i = skip; continue; }
                var c = s[i];
                if (c == '(') depth++;
                else if (c == ')')
                {
                    if (depth == 0)
                    {
                        args.Add(s.Substring(start, i - start));
                        close = i;
                        return args;
                    }
                    depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    args.Add(s.Substring(start, i - start));
                    start = i + 1;
                }
                i++;
            }
            return null;
        }

        /// <summary>The index just past a string, quoted name or comment starting at <paramref name="i"/>; <paramref name="i"/> when none starts there.</summary>
        private static int SkipQuotedOrComment(string s, int i)
        {
            var c = s[i];
            var next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '\'' || c == '"' || c == '`')
            {
                var j = i + 1;
                while (j < s.Length)
                {
                    if (c != '`' && s[j] == '\\' && j + 1 < s.Length) { j += 2; continue; }
                    if (s[j] == c)
                    {
                        if (j + 1 < s.Length && s[j + 1] == c) { j += 2; continue; }
                        return j + 1;
                    }
                    j++;
                }
                return s.Length;
            }
            if ((c == '-' && next == '-') || c == '#')
            {
                var j = s.IndexOf('\n', i);
                return j < 0 ? s.Length : j;
            }
            if (c == '/' && next == '*')
            {
                var j = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                return j < 0 ? s.Length : j + 2;
            }
            return i;
        }
    }
}
