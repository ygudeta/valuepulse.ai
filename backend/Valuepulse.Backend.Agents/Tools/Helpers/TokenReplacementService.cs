using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.BI;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static class TokenReplacementService
    {
        /// <summary>
        /// Replaces {{GF_ID_ACTIVE}} and {{GF_ID_VALUES}} with actual runtime values.
        /// Performs Boolean Short-Circuit injection: (0=0 OR Col IN (..))
        /// </summary>
        //public static string HydrateTokens(string rawSql, List<GlobalFilterDefinition> definitions, Dictionary<string, List<string>> activeFilters)
        //{
        //    if (string.IsNullOrWhiteSpace(rawSql)) return rawSql;
        //    if (definitions == null || !definitions.Any()) return rawSql;

        //    var sb = new StringBuilder(rawSql);

        //    foreach (var def in definitions)
        //    {
        //        string activeToken = $"{{{{{def.Id}_ACTIVE}}}}";  
        //        string valuesToken = $"{{{{{def.Id}_VALUES}}}}"; 

        //        // Check if user has selected values for this filter
        //        // Criteria: Key exists, List is not null, List has items, and item isn't "All"
        //        bool isActive = activeFilters != null
        //                        && activeFilters.ContainsKey(def.Id)
        //                        && activeFilters[def.Id] != null
        //                        && activeFilters[def.Id].Any()
        //                        && !activeFilters[def.Id].Contains("All", StringComparer.OrdinalIgnoreCase);

        //        if (isActive)
        //        {
        //            // CASE: ACTIVE -> (1 = 0 OR Col IN ('A', 'B'))
        //            // The '1=0' is false, so DB checks the IN clause.
        //            sb.Replace(activeToken, "1");

        //            var rawValues = activeFilters[def.Id];
        //            var sanitizedValues = FormatValuesForSql(rawValues, def.SemanticTarget.DataType);
        //            sb.Replace(valuesToken, sanitizedValues);
        //        }
        //        else
        //        {
        //            // CASE: INACTIVE -> (0 = 0 OR Col IN ('ALL'))
        //            // The '0=0' is true, DB short-circuits and returns everything. 
        //            // 'ALL' is a dummy value to keep syntax valid.
        //            sb.Replace(activeToken, "0");
        //            sb.Replace(valuesToken, "'ALL'");
        //        }
        //    }

        //    return sb.ToString();
        //}

        public static string HydrateTokens(string rawSql, List<GlobalFilterDefinition> definitions, Dictionary<string, List<string>> activeFilters)
        {
            if (string.IsNullOrWhiteSpace(rawSql)) return rawSql;
            if (definitions == null || !definitions.Any()) return rawSql;

            var sb = new StringBuilder(rawSql);

            foreach (var def in definitions)
            {
                string activeToken = $"{{{{{def.Id}_ACTIVE}}}}";
                string valuesToken = $"{{{{{def.Id}_VALUES}}}}";

                // Initialize filterValues to avoid CS0165 error
                List<string> filterValues = null;

                // Safely extract the filter values using TryGetValue
                bool hasFilterValues = activeFilters != null && activeFilters.TryGetValue(def.Id, out filterValues);

                // Criteria: Key exists, List is not null, List has items, and doesn't just say "All"
                bool isActive = hasFilterValues
                                && filterValues != null
                                && filterValues.Any()
                                && !filterValues.Contains("All", StringComparer.OrdinalIgnoreCase);

                if (isActive)
                {
                    var sanitizedValues = FormatValuesForSql(filterValues, def.SemanticTarget?.DataType);

                    // Robustness check: if sanitized values end up empty, fallback to inactive state
                    if (string.IsNullOrWhiteSpace(sanitizedValues))
                    {
                        sb.Replace(activeToken, "0");
                        sb.Replace(valuesToken, "NULL");
                    }
                    else
                    {
                        // CASE: ACTIVE -> (1 = 0 OR Col IN ('A', 'B'))
                        // The '1=0' is false, so DB evaluates the IN clause.
                        sb.Replace(activeToken, "1");
                        sb.Replace(valuesToken, sanitizedValues);
                    }
                }
                else
                {
                    // CASE: INACTIVE -> (0 = 0 OR Col IN (NULL))
                    // The '0=0' is true, DB short-circuits and returns everything. 
                    // NULL is universally type-safe to prevent [CAST_INVALID_INPUT] on numeric/date columns!
                    sb.Replace(activeToken, "0");
                    sb.Replace(valuesToken, "NULL");
                }
            }

            return sb.ToString();
        }

        private static string FormatValuesForSql(List<string> values, string dataType)
        {
            if (values == null || !values.Any()) return "''";

            bool isNumeric = dataType?.ToLower().Contains("int") == true
                          || dataType?.ToLower().Contains("number") == true
                          || dataType?.ToLower().Contains("decimal") == true;

            var formattedList = new List<string>();

            foreach (var v in values)
            {
                if (string.IsNullOrWhiteSpace(v)) continue;

                if (isNumeric)
                {
                    // Strict numeric sanitization: Only allow digits, dot, and minus sign
                    var cleanNum = new string(v.Where(c => char.IsDigit(c) || c == '.' || c == '-').ToArray());
                    if (!string.IsNullOrEmpty(cleanNum))
                    {
                        formattedList.Add(cleanNum);
                    }
                }
                else
                {
                    // String sanitization: Escape single quotes (O'Reilly -> O''Reilly)
                    formattedList.Add($"'{v.Replace("'", "''")}'");
                }
            }

            if (!formattedList.Any()) return "''";

            return string.Join(", ", formattedList);
        }

       
        private static string Sanitize(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            // Basic SQL escape for single quotes to prevent breaking the query
            return input.Replace("'", "''");
        }
    }
}