using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Hubs.Mapper
{
    public static class SqlFormatterHelper
    {
        public static string Format(string sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return sql;

            try
            {
                // 1. Run the library formatter
                var formatted = SQL.Formatter.SqlFormatter.Format(sql);

                // 2. Fix Padding Inside Delimiters
                // Regex Breakdown:
                // (?<=[`"\[])\s+  : Find whitespace immediately AFTER an opening `, ", or [
                // |               : OR
                // \s+(?=[`"\]])   : Find whitespace immediately BEFORE a closing `, ", or ]

                // This turns: ` col ` -> `col`, " col " -> "col", [ col ] -> [col]
                // It preserves internal spaces: "My Column" remains "My Column"
                // Each quoted name is matched whole, so only the padding INSIDE it goes: an opening and a closing
                // backtick are the same character, and trimming around every backtick also glued keywords to names
                // ("WITH`cte`AS").
                formatted = Regex.Replace(formatted, @"`\s*([^`]*?)\s*`", "`$1`");
                formatted = Regex.Replace(formatted, @"""\s*([^""]*?)\s*""", "\"$1\"");
                formatted = Regex.Replace(formatted, @"\[\s*([^\]]*?)\s*\]", "[$1]");

                // 3. Fix Spacing Around Dots (Table . Column -> Table.Column)
                // This handles all delimiters: `db` . `table` -> `db`.`table`
                formatted = Regex.Replace(formatted, @"\s*\.\s*", ".");

                return formatted;
            }
            catch
            {
                return sql;
            }
        }
    }
}