using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public enum ColumnClass
    {
        Metric,
        Time,
        Dimension,
        GeoLatitude,
        GeoLongitude,
        Identifier
    }

    public class ClassifiedColumn
    {
        public string Name { get; set; }
        public ColumnClass Classification { get; set; }
        public string CardinalityClass { get; set; }
        public int DistinctCount { get; set; }
        public bool IsConstant { get; set; }
        public bool IsCurrency { get; set; }
        public bool IsPercent { get; set; }
    }

    public static class ColumnClassifier
    {
        private static readonly HashSet<string> GeoLatNames = new(StringComparer.OrdinalIgnoreCase)
            { "lat", "latitude" };

        private static readonly HashSet<string> GeoLonNames = new(StringComparer.OrdinalIgnoreCase)
            { "lon", "lng", "longitude" };

        private static readonly string[] TimeNamePatterns =
            { "_date", "_at", "_ts", "created", "modified", "timestamp", "year", "month", "quarter", "day_of" };

        private static readonly string[] IdentifierSuffixes =
            { "_id", "_key", "_code", "_pk", "_fk" };

        internal static readonly System.Text.RegularExpressions.Regex OrdinalName = new(
            @"^(hour|hour_of_day|.*_hour|weekday|.*_weekday|day_of_week|.*_day_of_week|dow|month_of_year|week_of_year|quarter_of_year)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>a column that names a level, not an amount ("thrombosis_grade", "stage", "risk_tier")</summary>
        internal static readonly System.Text.RegularExpressions.Regex LevelName = new(
            @"(^|_)(grade|stage|level|tier|severity|class|rank|rating|category|priority|phase)(_|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static readonly string[] CurrencyNames =
            { "revenue", "cost", "price", "amount", "total", "salary", "budget", "profit", "income", "expense", "payment", "fee" };

        /// <summary>Heuristic: column name suggests a percentage metric (word-boundary for "rate" to avoid "strategy").</summary>
        private static bool NameSuggestsPercentMetric(string nameLower)
        {
            if (nameLower.Contains('%')) return true;
            if (nameLower.Contains("percent") || nameLower.Contains("pct") || nameLower.Contains("share") || nameLower.Contains("ratio"))
                return true;
            if (nameLower.Contains("margin")) return true;
            return Regex.IsMatch(nameLower, @"\brate\b");
        }

        public static List<ClassifiedColumn> Classify(List<ColumnInfo> columns, List<List<object>> rows)
        {
            if (columns == null) return new List<ClassifiedColumn>();
            var sampleRows = rows?.Take(50).ToList() ?? new List<List<object>>();
            var results = new List<ClassifiedColumn>();

            for (int i = 0; i < columns.Count; i++)
            {
                var col = columns[i];
                var nameLower = (col.Name ?? "").ToLowerInvariant();

                var values = sampleRows
                    .Where(r => r != null && r.Count > i)
                    .Select(r => r[i])
                    .Where(v => v != null && !string.IsNullOrWhiteSpace(v.ToString()))
                    .ToList();

                int distinctCount = values.Select(v => v.ToString()).Distinct().Count();
                int totalSampled = sampleRows.Count > 0 ? sampleRows.Count : 1;
                double uniqueRatio = (double)distinctCount / totalSampled;
                bool isConstant = distinctCount <= 1 && values.Count > 1;

                string cardinalityClass = distinctCount switch
                {
                    <= 5 => "Low",
                    <= 20 => "Medium",
                    <= 100 => "High",
                    _ => "VeryHigh"
                };

                // --- Priority 1: Geo detection by name (before value scanning) ---
                if (IsGeoLatitude(nameLower))
                {
                    results.Add(Build(col.Name, ColumnClass.GeoLatitude, cardinalityClass, distinctCount, isConstant));
                    continue;
                }
                if (IsGeoLongitude(nameLower))
                {
                    results.Add(Build(col.Name, ColumnClass.GeoLongitude, cardinalityClass, distinctCount, isConstant));
                    continue;
                }

                // --- Priority 2: Value-based scanning (dialect-agnostic) ---
                var classification = ScanValues(values);

                // --- Priority 3: Name heuristic overrides ---
                if (classification == ColumnClass.Metric && IsTimeName(nameLower))
                    classification = ColumnClass.Time;

                if (classification == ColumnClass.Dimension && IsTimeName(nameLower))
                    classification = ColumnClass.Time;

                if (classification == ColumnClass.Dimension && IsIdentifierName(nameLower) && uniqueRatio >= 0.9)
                    classification = ColumnClass.Identifier;
                // a numeric key (id 637, hero_id) is a label, never an amount to plot
                if (classification == ColumnClass.Metric && IsIdentifierName(nameLower))
                    classification = ColumnClass.Identifier;

                // an hour of day / weekday number is a position on a clock, not an amount
                if (OrdinalName.IsMatch(nameLower)) classification = ColumnClass.Dimension;

                // a coded level held as a small whole number (thrombosis grade 0-3, stage, tier, severity) is a category:
                // "examinations by grade" is one column per grade, not dots on a grade x count plane
                if (classification == ColumnClass.Metric && LevelName.IsMatch(nameLower) && distinctCount is > 1 and <= 12
                    && values.All(v => long.TryParse(v.ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= -1 and <= 20))
                    classification = ColumnClass.Dimension;

                // --- Priority 4: Metadata tiebreaker ---
                if (classification == ColumnClass.Dimension && !OrdinalName.IsMatch(nameLower))
                {
                    var kind = (col.Kind ?? "").ToLowerInvariant();
                    var format = (col.Format ?? "").ToLowerInvariant();

                    if (kind == "time" || format == "date")
                        classification = ColumnClass.Time;
                    else if (kind == "metric")
                        classification = ColumnClass.Metric;
                }

                // --- Format detection ---
                bool isCurrency = false;
                bool isPercent = false;

                if (classification == ColumnClass.Metric)
                {
                    var colFormat = (col.Format ?? "").ToLowerInvariant();
                    isCurrency = colFormat == "currency" || CurrencyNames.Any(k => nameLower.Contains(k));
                    isPercent = colFormat == "percent" || NameSuggestsPercentMetric(nameLower);
                }

                results.Add(new ClassifiedColumn
                {
                    Name = col.Name,
                    Classification = classification,
                    CardinalityClass = cardinalityClass,
                    DistinctCount = distinctCount,
                    IsConstant = isConstant,
                    IsCurrency = isCurrency,
                    IsPercent = isPercent
                });
            }

            return results;
        }

        private static ColumnClass ScanValues(List<object> values)
        {
            if (!values.Any()) return ColumnClass.Dimension;

            int numericCount = 0, temporalCount = 0;

            foreach (var val in values)
            {
                if (val is int or long or short or decimal or double or float)
                {
                    numericCount++;
                    continue;
                }
                if (val is DateTime)
                {
                    temporalCount++;
                    continue;
                }

                var s = val.ToString()?.Trim();
                if (string.IsNullOrEmpty(s)) continue;

                if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
                    numericCount++;
                else if (ViewBuilderHelper.LooksLikeDate(s))
                    temporalCount++;
            }

            double total = values.Count;
            if (temporalCount / total > 0.85) return ColumnClass.Time;
            if (numericCount / total > 0.85) return ColumnClass.Metric;
            return ColumnClass.Dimension;
        }

        /// <summary>
        /// True if the column name matches latitude or longitude heuristics (shared with schema scoping).
        /// </summary>
        public static bool IsGeoCoordinateDimensionName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var nameLower = name.ToLowerInvariant();
            return IsGeoLatitude(nameLower) || IsGeoLongitude(nameLower);
        }

        /// <summary>Name words: "dep_lat" -> dep, lat; "pickupLatitude" -> pickup, latitude.</summary>
        private static string[] Words(string name) =>
            System.Text.RegularExpressions.Regex.Replace(name ?? "", "([a-z0-9])([A-Z])", "$1 $2")
                .ToLowerInvariant()
                .Split(new[] { '_', ' ', '-', '.', '/' }, StringSplitOptions.RemoveEmptyEntries);

        // whole words only: "cancellation_rate", "relation", "population", "salon" are not coordinates
        public static bool IsGeoLatitude(string nameLower)
        {
            if (GeoLatNames.Contains(nameLower)) return true;
            return Words(nameLower).Any(w => w is "lat" or "latitude");
        }

        public static bool IsGeoLongitude(string nameLower)
        {
            if (GeoLonNames.Contains(nameLower)) return true;
            return Words(nameLower).Any(w => w is "lon" or "lng" or "longitude");
        }

        private static bool IsTimeName(string nameLower)
        {
            return TimeNamePatterns.Any(p => nameLower.Contains(p))
                || nameLower == "date"
                || nameLower == "year"
                || nameLower == "month"
                || nameLower == "quarter";
        }

        private static bool IsIdentifierName(string nameLower)
        {
            return IdentifierSuffixes.Any(s => nameLower.EndsWith(s))
                || nameLower == "id";
        }

        private static ClassifiedColumn Build(string name, ColumnClass cls, string cardinality, int distinct, bool isConst)
        {
            return new ClassifiedColumn
            {
                Name = name,
                Classification = cls,
                CardinalityClass = cardinality,
                DistinctCount = distinct,
                IsConstant = isConst,
                IsCurrency = false,
                IsPercent = false
            };
        }
    }
}
