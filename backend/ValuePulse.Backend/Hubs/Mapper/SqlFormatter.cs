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
                formatted = Regex.Replace(formatted, @"(?<=[`""\[])\s+|\s+(?=[`""\]])", "");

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