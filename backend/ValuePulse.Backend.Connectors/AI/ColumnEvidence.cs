using System.Globalization;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.Connectors.AI
{
    /// <summary>
    /// What a column's sampled values show: how many are numbers or dates, which known formats they match, their range
    /// and the few values a category takes. Pattern matches that are checked (card checksum, IBAN checksum) or
    /// unambiguous (email, IP, UUID) are certain enough to classify without the AI; the rest is evidence for the AI.
    /// </summary>
    public sealed class ColumnSample
    {
        public int Rows { get; set; }
        public int NonNull { get; set; }
        public int Distinct { get; set; }
        public double NumericRate { get; set; }
        public double DateRate { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public double AvgLength { get; set; }
        /// <summary>pattern name → share of non-null values that match</summary>
        public Dictionary<string, double> Patterns { get; set; } = new();
        /// <summary>The distinct values when there are few (≤ 12), most frequent first.</summary>
        public List<string>? Values { get; set; }
        /// <summary>A few distinct example values (never sent for sensitive columns).</summary>
        public List<string> Examples { get; set; } = new();
    }

    /// <summary>A classification that the values prove on their own.</summary>
    public sealed record PatternMatch(string AttributeKey, double Confidence, string Evidence);

    public static class ColumnEvidence
    {
        private static readonly Regex Email = new(@"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$", RegexOptions.Compiled);
        private static readonly Regex Ipv4 = new(@"^(25[0-5]|2[0-4]\d|1?\d?\d)(\.(25[0-5]|2[0-4]\d|1?\d?\d)){3}$", RegexOptions.Compiled);
        private static readonly Regex Ipv6 = new(@"^[0-9a-fA-F:]{2,39}$", RegexOptions.Compiled);
        private static readonly Regex Uuid = new(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", RegexOptions.Compiled);
        private static readonly Regex Url = new(@"^https?://\S+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Ssn = new(@"^\d{3}-\d{2}-\d{4}$", RegexOptions.Compiled);
        private static readonly Regex Phone = new(@"^\+?[\d\s().-]{7,20}$", RegexOptions.Compiled);
        private static readonly Regex Card = new(@"^[\d\s-]{13,23}$", RegexOptions.Compiled);
        private static readonly Regex Iban = new(@"^[A-Z]{2}\d{2}[A-Z0-9]{11,30}$", RegexOptions.Compiled);
        private static readonly Regex Upper3 = new(@"^[A-Z]{3}$", RegexOptions.Compiled);
        private static readonly Regex Upper4 = new(@"^[A-Z]{4}$", RegexOptions.Compiled);
        private static readonly HashSet<string> Booleans = new(StringComparer.OrdinalIgnoreCase) { "true", "false", "yes", "no", "y", "n", "t", "f", "0", "1" };
        private static readonly HashSet<string> Currencies = new(StringComparer.Ordinal)
        {
            "USD","EUR","GBP","JPY","CNY","CAD","AUD","CHF","INR","MXN","BRL","SEK","NOK","DKK","NZD","SGD","HKD","KRW","ZAR","TRY","AED","SAR","PLN","THB","ILS","CZK","HUF","IDR","MYR","PHP","RUB","TWD","CLP","COP","ARS","EGP","NGN","KES","ETB","PKR","QAR","KWD","VND",
        };

        public static bool IsTextType(string? dataType)
        {
            var t = (dataType ?? "").ToLowerInvariant();
            return t.Contains("char") || t.Contains("string") || t.Contains("text") || t == "varchar";
        }

        /// <summary>Analyses the sampled values of one column.</summary>
        public static ColumnSample Analyze(IEnumerable<object?> raw)
        {
            var values = raw.Select(v => v switch { null => null, DateTime d => d.ToString("o", CultureInfo.InvariantCulture), _ => Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() })
                .ToList();
            var s = new ColumnSample { Rows = values.Count };
            var present = values.Where(v => !string.IsNullOrEmpty(v) && !v!.Equals("null", StringComparison.OrdinalIgnoreCase)).Select(v => v!).ToList();
            s.NonNull = present.Count;
            if (present.Count == 0) return s;
            var counts = present.GroupBy(v => v).OrderByDescending(g => g.Count()).ToList();
            s.Distinct = counts.Count;
            if (counts.Count <= 12) s.Values = counts.Select(g => g.Key).ToList();
            s.Examples = counts.Take(3).Select(g => g.Key.Length > 40 ? g.Key[..40] + "…" : g.Key).ToList();
            s.AvgLength = present.Average(v => v.Length);

            var nums = present.Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null).ToList();
            s.NumericRate = nums.Count(n => n.HasValue) / (double)present.Count;
            if (nums.Any(n => n.HasValue)) { s.Min = nums.Where(n => n.HasValue).Min(); s.Max = nums.Where(n => n.HasValue).Max(); }
            s.DateRate = present.Count(v => v.Length >= 8 && !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _)) / (double)present.Count;

            double Rate(Func<string, bool> test) => present.Count(test) / (double)present.Count;
            void Add(string name, double rate) { if (rate > 0) s.Patterns[name] = Math.Round(rate, 3); }
            Add("email", Rate(v => Email.IsMatch(v)));
            Add("ip", Rate(v => Ipv4.IsMatch(v) || (v.Contains(':') && v.Count(c => c == ':') >= 2 && Ipv6.IsMatch(v))));
            Add("uuid", Rate(v => Uuid.IsMatch(v)));
            Add("url", Rate(v => Url.IsMatch(v)));
            Add("ssn", Rate(v => Ssn.IsMatch(v)));
            Add("card", Rate(v => Card.IsMatch(v) && Luhn(v)));
            Add("iban", Rate(v => Iban.IsMatch(v.Replace(" ", "")) && IbanValid(v.Replace(" ", ""))));
            Add("phone", Rate(v => Phone.IsMatch(v) && v.Count(char.IsDigit) is >= 7 and <= 15 && (v.StartsWith("+") || v.Any(c => c is ' ' or '-' or '(' or '.'))));
            Add("currency", Rate(v => Currencies.Contains(v)));
            Add("upper3", Rate(v => Upper3.IsMatch(v)));
            Add("upper4", Rate(v => Upper4.IsMatch(v)));
            Add("boolean", s.Distinct <= 2 ? Rate(v => Booleans.Contains(v)) : 0);
            return s;
        }

        /// <summary>
        /// The classification the values prove by themselves (≥ 90% of sampled values match a checked or unambiguous
        /// format), or null when only the AI can tell.
        /// </summary>
        public static PatternMatch? Match(string columnName, ColumnSample s)
        {
            if (s.NonNull < 5) return null;
            var name = (columnName ?? "").ToLowerInvariant();
            PatternMatch? Hit(string pattern, string key, string what, double min = 0.9) =>
                s.Patterns.TryGetValue(pattern, out var r) && r >= min
                    ? new PatternMatch(key, Math.Round(Math.Min(0.99, r), 2), $"{Math.Round(r * 100)}% of {s.NonNull} sampled values are {what}")
                    : null;
            return Hit("card", "class.credit_card", "valid card numbers (checksum passes)")
                ?? Hit("iban", "class.iban_code", "valid IBANs (checksum passes)")
                ?? Hit("email", "class.email_address", "email addresses")
                ?? Hit("ssn", "class.ssn", "in the US Social Security number format")
                ?? Hit("uuid", "class.uuid", "UUIDs")
                ?? Hit("ip", "class.ip_address", "IP addresses")
                ?? Hit("currency", "class.currency_code", "ISO currency codes")
                ?? (Regex.IsMatch(name, "phone|mobile|tel|fax") ? Hit("phone", "class.phone_number", "phone numbers", 0.8) : null)
                ?? (Regex.IsMatch(name, "airport|iata|icao|origin|dest|station|hub") ? Hit("upper3", "class.icao_iata_code", "3-letter airport codes") ?? Hit("upper4", "class.icao_iata_code", "4-letter ICAO codes") : null)
                ?? (s.Patterns.TryGetValue("boolean", out var b) && b >= 0.99 && s.Distinct == 2 ? new PatternMatch("class.status_flag", 0.95, $"Only two values ({string.Join(", ", s.Values ?? new())})") : null);
        }

        /// <summary>True when the pattern found makes the column sensitive (its values must not be shown to the AI).</summary>
        public static bool LooksSensitive(string columnName, ColumnSample s)
        {
            foreach (var p in new[] { "email", "card", "iban", "ssn", "phone", "ip" })
                if (s.Patterns.TryGetValue(p, out var r) && r >= 0.5) return true;
            return Regex.IsMatch((columnName ?? "").ToLowerInvariant(),
                @"(^|_)(name|first|last|full_name|email|phone|mobile|dob|birth|ssn|passport|license|address|street|zip|postal|ip|password|secret|token|card|iban|account_number|salary|gender|religion|ethnic|diagnos|patient|mrn)($|_)");
        }

        /// <summary>A storage problem the values reveal: numbers or dates kept as text.</summary>
        public static string? StorageIssue(string? dataType, ColumnSample s)
        {
            if (!IsTextType(dataType) || s.NonNull < 5) return null;
            if (s.NumericRate >= 0.95 && !(s.Patterns.TryGetValue("boolean", out var b) && b >= 0.99)) return "Numbers stored as text: range checks and sums can't use it until the type is fixed";
            if (s.DateRate >= 0.95) return "Dates stored as text: freshness checks and time filters can't use it until the type is fixed";
            return null;
        }

        private static bool Luhn(string v)
        {
            var digits = v.Where(char.IsDigit).Select(c => c - '0').ToArray();
            if (digits.Length is < 13 or > 19 || digits.Distinct().Count() == 1) return false;
            var sum = 0;
            for (int i = 0; i < digits.Length; i++)
            {
                var d = digits[digits.Length - 1 - i];
                if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
                sum += d;
            }
            return sum % 10 == 0;
        }

        private static bool IbanValid(string iban)
        {
            var r = iban[4..] + iban[..4];
            var mod = 0;
            foreach (var ch in r)
            {
                var part = char.IsLetter(ch) ? (ch - 'A' + 10).ToString(CultureInfo.InvariantCulture) : ch.ToString();
                foreach (var c in part) mod = (mod * 10 + (c - '0')) % 97;
            }
            return mod == 1;
        }
    }
}
