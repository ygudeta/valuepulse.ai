using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.Connectors.Providers
{
    /// <summary>
    /// What a source type string says about a column, and a short plain-words note for types that behave unusually
    /// (nullable, decimal scale, arrays, time zones, unsigned and zero dates). Pure, so each engine's rules are unit-tested.
    /// </summary>
    public static class ColumnTypeNotes
    {
        private static readonly Regex Wrapper = new(@"^(Nullable|LowCardinality)\((.*)\)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Decimal = new(@"^Decimal(?:32|64|128|256)?\(\s*(\d+)\s*(?:,\s*(\d+)\s*)?\)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DateTime64 = new(@"^DateTime64\(\s*(\d+)\s*(?:,\s*'([^']+)')?\s*\)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DateTimeTz = new(@"^DateTime\(\s*'([^']+)'\s*\)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ArrayOf = new(@"^Array\((.*)\)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>The type with Nullable(...) / LowCardinality(...) removed, and whether the column may hold NULL.</summary>
        public static (string Type, bool Nullable) ClickHouseBase(string? type)
        {
            var t = (type ?? "").Trim();
            var nullable = false;
            while (true)
            {
                var m = Wrapper.Match(t);
                if (!m.Success) break;
                if (m.Groups[1].Value.Equals("Nullable", StringComparison.OrdinalIgnoreCase)) nullable = true;
                t = m.Groups[2].Value.Trim();
            }
            return (t, nullable);
        }

        /// <summary>A short note for an unusual ClickHouse type; null for plain ones.</summary>
        public static string? ClickHouseNote(string? type)
        {
            var (t, nullable) = ClickHouseBase(type);
            var notes = new List<string>();
            if (nullable) notes.Add("can be empty (NULL)");
            var arr = ArrayOf.Match(t);
            if (arr.Success)
            {
                var (inner, innerNull) = ClickHouseBase(arr.Groups[1].Value);
                notes.Add($"a list of {inner}{(innerNull ? " (items can be NULL)" : "")}, shown as [a, b, ...]");
            }
            var dec = Decimal.Match(t);
            if (dec.Success)
                notes.Add($"exact decimal, {dec.Groups[1].Value} digits with {(dec.Groups[2].Success ? dec.Groups[2].Value : "0")} after the point, shown without rounding");
            var d64 = DateTime64.Match(t);
            if (d64.Success)
                notes.Add($"date and time to {d64.Groups[1].Value} decimal places of a second{(d64.Groups[2].Success ? $", time zone {d64.Groups[2].Value}" : "")}");
            var dtz = DateTimeTz.Match(t);
            if (dtz.Success) notes.Add($"date and time, time zone {dtz.Groups[1].Value}");
            if (t.StartsWith("Enum", StringComparison.OrdinalIgnoreCase)) notes.Add("one of a fixed list of labels");
            if (t.StartsWith("Map(", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Tuple(", StringComparison.OrdinalIgnoreCase)) notes.Add("nested value, shown as text");
            if (Regex.IsMatch(t, @"^U?Int(128|256)$", RegexOptions.IgnoreCase)) notes.Add("very large whole number, shown as text so no digits are lost");
            return notes.Count == 0 ? null : Capitalise(string.Join("; ", notes)) + ".";
        }

        /// <summary>A short note for an unusual MariaDB/MySQL column type (COLUMN_TYPE, e.g. "decimal(12,2) unsigned"); null for plain ones.</summary>
        public static string? MySqlNote(string? columnType, string? nullable)
        {
            var t = (columnType ?? "").Trim().ToLowerInvariant();
            var notes = new List<string>();
            if (string.Equals(nullable, "YES", StringComparison.OrdinalIgnoreCase)) notes.Add("can be empty (NULL)");
            var dec = Regex.Match(t, @"^(?:decimal|numeric)\((\d+)(?:,\s*(\d+))?\)");
            if (dec.Success)
                notes.Add($"exact decimal, {dec.Groups[1].Value} digits with {(dec.Groups[2].Success ? dec.Groups[2].Value : "0")} after the point, shown without rounding");
            if (t.Contains("unsigned")) notes.Add("never negative");
            if (t.StartsWith("timestamp")) notes.Add("date and time stored in UTC, shown in the session time zone");
            if (t.StartsWith("datetime")) notes.Add("date and time with no time zone; zero dates (0000-00-00) show as empty");
            if (t.StartsWith("date") && !t.StartsWith("datetime")) notes.Add("zero dates (0000-00-00) show as empty");
            if (t.StartsWith("enum(") || t.StartsWith("set(")) notes.Add("one of a fixed list of labels");
            if (t.StartsWith("json")) notes.Add("JSON text");
            return notes.Count == 0 ? null : Capitalise(string.Join("; ", notes)) + ".";
        }

        private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    }
}
