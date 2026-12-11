using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static partial class VizDataHelper
    {

        /// <summary>
        /// Safely extracts a double, regardless of whether it's a JsonElement, string, or primitive.
        /// </summary>
        public static double ExtractDouble(object value)
        {
            if (value == null || value is DBNull) return 0.0;

            if (value is double d) return d;
            if (value is int i) return i;
            if (value is long l) return l;
            if (value is float f) return f;
            if (value is decimal dec) return (double)dec;

            if (value is JsonElement el)
            {
                if (el.ValueKind == JsonValueKind.Number) return el.GetDouble();
                if (el.ValueKind == JsonValueKind.String)
                {
                    if (double.TryParse(el.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double dRes))
                        return dRes;
                }
                return 0.0;
            }

            // Fallback string parsing
            string s = value.ToString();
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed))
                return parsed;

            return 0.0;
        }

        public static string ExtractString(object value)
        {
            if (value == null || value is DBNull) return "";
            if (value is JsonElement el) return el.ToString();
            return value.ToString();
        }

        // --- 2. INTELLIGENT COLUMN RESOLUTION ---

        /// <summary>
        /// Scans columns tags (added by SQL Tool) to find X, Y, and Series indices.
        /// </summary>
        public static (int xIndex, int yIndex, int seriesIndex) ResolveIndices(List<ColumnInfo> columns)
        {
            int x = -1, y = -1, series = -1;

            for (int i = 0; i < columns.Count; i++)
            {
                var col = columns[i];

                // Y-Axis: Priority to "Metric"
                if (y == -1 && col.Kind == "Metric")
                    y = i;

                // X-Axis: Priority to "Time" or "Dimension" (if not used as Y)
                else if (x == -1 && (col.Kind == "Time" || col.Kind == "Dimension"))
                    x = i;

                // Series: Any remaining Dimension
                else if (series == -1 && col.Kind == "Dimension")
                    series = i;
            }

            // Fallbacks if data is messy
            if (y == -1 && columns.Count > 1) y = columns.Count - 1; // Assume last is value
            if (x == -1 && columns.Count > 0) x = 0; // Assume first is name

            return (x, y, series);
        }

        // --- 3. FORMATTING (UI DECORATION) ---

        /// <summary>
        /// returns ECharts formatter string based on metadata
        /// </summary>
        public static string GetEChartsTooltipFormatter(string formatType)
        {
            return formatType switch
            {
                "Currency" => "${c}",
                "Percent" => "{c}%",
                "Date" => null, // Default
                _ => "{c}" // Default
            };
        }

        /// <summary>
        /// Returns a C# string format for the KPI card or Table
        /// </summary>
        public static string FormatValueForDisplay(double value, string formatType)
        {
            // 1. Handle explicit formats
            if (formatType == "Currency")
            {
                // If big number (>1000), drop decimals: $1,250
                // If small number (<100), keep decimals: $12.50
                return Math.Abs(value) > 1000
                    ? value.ToString("C0", CultureInfo.CreateSpecificCulture("en-US"))
                    : value.ToString("C2", CultureInfo.CreateSpecificCulture("en-US"));
            }

            if (formatType == "Percent")
            {
                // 0.125 -> 12.5%
                return value.ToString("0.0") + "%";
            }

            // 2. Handle generic numbers (The "Long Decimal" Fix)
            // If it's an integer (150.00), show "150"
            // If it has decimals (150.2345), show "150.23"
            // If it's huge (1,000,000), show "1,000,000"

            if (Math.Abs(value % 1) <= (Double.Epsilon * 100))
            {
                return value.ToString("N0", CultureInfo.InvariantCulture); // Integer
            }

            return value.ToString("N2", CultureInfo.InvariantCulture); // Max 2 decimals
        }

    }
}