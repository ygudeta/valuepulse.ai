using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization; // Added for explicit mapping
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.Connectors.AI
{
    public class SemanticDiscoveryAgent
    {
        private readonly OpenAIService _openAIService;
        private readonly ILogger<SemanticDiscoveryAgent> _logger;

        public SemanticDiscoveryAgent(OpenAIService openAIService, ILogger<SemanticDiscoveryAgent> logger)
        {
            _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
            _logger = logger;
        }

        public class DiscoveryResult
        {
            public List<Measure> Measures { get; set; } = new List<Measure>();
            public List<Dimension> Dimensions { get; set; } = new List<Dimension>();
        }

        public async Task<DiscoveryResult> DiscoverSemanticAssetsAsync(
            TableVertex table,
            List<ColumnVertex> columns,
            List<ColumnProfileSnapshotVertex> profiles,
            string? platform = null)
        {
            if (columns == null || !columns.Any())
                return new DiscoveryResult();

            var prompt = BuildDiscoveryPrompt(table, columns, profiles, platform);
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "metric-discovery-agent", ComponentName = "Metric Discovery Agent", TierKey = "tier2" });

            try
            {
                // 1. Strip Markdown
                var cleanJson = StripMarkdownJsonBlock(rawResponse);

                // 2. Remove C# String Concatenation ("..." + "...")
                // We do this via Regex first because it involves structure modification (removing quotes)
                cleanJson = Regex.Replace(cleanJson, @"""\s*\+\s*[\r\n]*\s*""", "");

                // 3. Robust Character-Level Sanitization (The Fix for 0x0A)
                cleanJson = SanitizeJsonRobust(cleanJson);

                var aiOutput = JsonSerializer.Deserialize<AiDiscoveryResponse>(cleanJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });

                var result = new DiscoveryResult();

                if (aiOutput?.Measures != null)
                {
                    result.Measures = aiOutput.Measures.Select(m => new Measure
                    {
                        Name = m.Name,
                        Label = m.Label,
                        Description = m.Description,
                        Expression = m.Expression ?? m.Sql, // Fallback if AI hallucinates 'sql'
                        DataType = m.DataType ?? "DECIMAL",
                        IsValid = true,
                        Synonyms = m.Synonyms ?? new List<string>(),
                    }).ToList();
                }

                if (aiOutput?.Dimensions != null)
                {
                    result.Dimensions = aiOutput.Dimensions.Select(d => new Dimension
                    {
                        Name = d.Name,
                        Label = d.Label,
                        Description = d.Description,
                        Expression = d.Expression ?? d.Sql, // Fallback
                        DataType = d.DataType,
                        IsTimeHierarchy = d.DataType?.ToLower().Contains("date") ?? false,
                        DerivationType = d.DerivationType,
                        SourceColumn = d.SourceColumns?.FirstOrDefault(),
                        SourceColumns = d.SourceColumns ?? new List<string>(),
                        IsValid = true
                        ,
                        Synonyms = d.Synonyms ?? new List<string>()
                    }).ToList();
                }

                // a column written as 'Some Column' is a text literal, not a column: quote it as an identifier
                var columnNames = columns.Select(c => c.Name).ToList();
                foreach (var m in result.Measures) m.Expression = QuotedColumnFixer.Fix(m.Expression, columnNames, platform);
                foreach (var d in result.Dimensions) d.Expression = QuotedColumnFixer.Fix(d.Expression, columnNames, platform);

                return result;
            }
            catch (Exception ex)
            {
                // Log the sanitized JSON so you can see exactly what failed in the logs
                _logger.LogError(ex, "Failed to parse semantic discovery. CleanJson Preview: {Json}", rawResponse.Substring(0, Math.Min(rawResponse.Length, 500)));
                return new DiscoveryResult();
            }
        }

        /// <summary>
        /// Iterates char-by-char to safely remove invalid newlines (0x0A) ONLY inside JSON strings,
        /// ensuring strictly valid JSON structure.
        /// </summary>
        private string SanitizeJsonRobust(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;

            var sb = new StringBuilder(json.Length);
            bool inString = false;
            bool isEscaped = false;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];

                if (inString)
                {
                    if (isEscaped)
                    {
                        // Pass through the escaped character (e.g. \" or \\ or \n written as two chars)
                        // Note: If the AI wrote literal backslash then literal newline, we strip the newline below
                        sb.Append(c);
                        isEscaped = false;
                    }
                    else
                    {
                        if (c == '\\')
                        {
                            isEscaped = true;
                            sb.Append(c);
                        }
                        else if (c == '"')
                        {
                            inString = false; // Closing the string
                            sb.Append(c);
                        }
                        else if (c == '\n' || c == '\r')
                        {
                            // === THE FIX === 
                            // We are inside a string and found a raw newline. 
                            // Replace it with a space to preserve SQL syntax without breaking JSON.
                            sb.Append(' ');
                        }
                        else if (c == '\t')
                        {
                            // Optional: standard JSON allows tab in string? Technically no, expected \t.
                            // Safest to replace with space if it's a raw tab char.
                            sb.Append(' ');
                        }
                        else
                        {
                            sb.Append(c);
                        }
                    }
                }
                else
                {
                    // Not inside a string: Just look for the start of a new string
                    if (c == '"')
                    {
                        inString = true;
                    }
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        /// <summary>One line of observed facts for a prompt: rows, empty share, distinct count, range and text format.</summary>
        public static string? ObservedLine(ColumnVertex col)
        {
            var p = col.DataProfile;
            if (p == null) return null;
            var parts = new List<string>();
            if (p.Rows != null) parts.Add($"{p.Rows:N0} rows");
            if (p.EmptyPct != null) parts.Add($"{p.EmptyPct}% empty");
            if (p.Distinct != null) parts.Add($"{p.Distinct:N0} distinct");
            if (!string.IsNullOrWhiteSpace(p.Min) || !string.IsNullOrWhiteSpace(p.Max)) parts.Add($"range {p.Min} .. {p.Max}");
            if (!string.IsNullOrWhiteSpace(p.Format)) parts.Add($"format {p.Format}");
            if (!string.IsNullOrWhiteSpace(col.Classification?.Unit)) parts.Add($"unit {col.Classification!.Unit}");
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        /// <summary>Observed facts plus the value dictionary in one prompt-ready string (null when nothing is known).</summary>
        public static string? ObservedAndValues(ColumnVertex col)
        {
            var obs = ObservedLine(col);
            var vals = col.Values is { Count: > 0 } v
                ? "values: " + string.Join("; ", v.Select(x => $"'{x.Value}' ({x.Count})" + (string.IsNullOrWhiteSpace(x.Meaning) ? "" : $" = {x.Meaning}{(x.MeaningBy == "person" ? " (confirmed by a person)" : "")}")))
                : null;
            return obs == null && vals == null ? null : string.Join(" | ", new[] { obs, vals }.Where(x => x != null));
        }

        private string BuildDiscoveryPrompt(TableVertex table, List<ColumnVertex> columns, List<ColumnProfileSnapshotVertex> profiles, string? platform = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Analyze `{table.FullName}`. Generate Measures and Dimensions.");
            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(table.Summary))
            {
                sb.AppendLine("### TABLE CONTEXT");
                sb.AppendLine(table.Summary);
                sb.AppendLine();
            }

            sb.AppendLine("### COLUMNS");
            foreach (var col in columns)
            {
                var primaryRole = col.SemanticProfile?.PrimaryRole ?? "Unknown";
                var description = string.IsNullOrWhiteSpace(col.Description) ? "N/A" : col.Description;
                var classification = FormatClassification(col);
                var nullable = bool.TryParse(col.IsNullable, out var isNullable) && isNullable ? "nullable" : "not nullable";

                sb.AppendLine(
                    $"- `{col.Name}` ({col.DataType}, {nullable}) | role={primaryRole} | classification={classification} | description={description}");
                var observed = ObservedLine(col);
                if (observed != null) sb.AppendLine("    observed: " + observed);
                if (col.Values is { Count: > 0 } vals)
                    sb.AppendLine("    values: " + string.Join("; ", vals.Select(v =>
                        $"'{v.Value}' ({v.Count})" + (string.IsNullOrWhiteSpace(v.Meaning) ? "" : $" = {v.Meaning}{(v.MeaningBy == "person" ? " (confirmed by a person)" : "")}"))));
            }

            if (profiles != null && profiles.Any())
            {
                sb.AppendLine();
                sb.AppendLine("### COLUMN STATISTICS");
                foreach (var profile in profiles.Where(p => !string.IsNullOrWhiteSpace(p.ColumnName)))
                {
                    sb.AppendLine(
                        $"- `{profile.ColumnName}` | distinct={FormatNullable(profile.DistinctCount)} | nullCount={FormatNullable(profile.NullCount)} | nullPct={FormatNullable(profile.NullPercentage)} | min={FormatNullable(profile.MinValue)} | max={FormatNullable(profile.MaxValue)} | avg={FormatNullable(profile.AverageValue)}");
                }
            }

            sb.AppendLine();

            sb.AppendLine("### STRICT OUTPUT RULES");
            sb.AppendLine("1. Return valid JSON only.");
            sb.AppendLine("2. **Flatten all SQL expressions**: Do not use newlines inside string values.");
            sb.AppendLine("3. Use the property name 'expression', NOT 'sql'.");
            sb.AppendLine("4. 'label' must be a human-friendly display name, such as 'Total Revenue' for 'total_revenue'.");
            sb.AppendLine("5. 'synonyms' must be an array of alternate business-friendly names for the measure or dimension.");
            sb.AppendLine("7. **Build on what the data holds**: filter codes and categories only with the values listed under `values` (use their meanings; meanings confirmed by a person are authoritative), " +
                          "and parse or bucket dates only according to the `observed` format and range. Never assume a coding scheme or a date format that is not shown. " +
                          "Do not create measures that repeat another one (same expression) or buckets whose limits fall outside the observed range.");
            var example = QuotedColumnFixer.QuoteIdentifier("Enrollment (K-12)", platform);
            sb.AppendLine($"6. **Column names are identifiers, never text**: single quotes make a text value, so 'Enrollment (K-12)' is a string, not a column. " +
                          $"Write column names with spaces or symbols as {example}{(string.IsNullOrWhiteSpace(platform) ? "" : $" ({platform} SQL)")}, and plain names unquoted.");

            sb.AppendLine("### OUTPUT JSON STRUCTURE");
            sb.AppendLine(@"{
              ""measures"": [
                {
                  ""name"": ""total_revenue"",
                  ""label"": ""Total Revenue"",
                  ""description"": ""Sum of all revenue values."",
                  ""expression"": ""SUM(revenue)"",
                  ""dataType"": ""DECIMAL"",
                  ""synonyms"": [""gross revenue"", ""sales total""]
                }
              ],
              ""dimensions"": [
                {
                  ""name"": ""order_status_group"",
                  ""label"": ""Order Status Group"",
                  ""description"": ""Groups orders into Completed, Pending, or Cancelled."",
                  ""expression"": ""CASE WHEN status IN ('shipped','delivered') THEN 'Completed' ELSE 'Other' END"",
                  ""dataType"": ""STRING"",
                  ""derivationType"": ""Binning"",
                  ""sourceColumns"": [""status""],
                  ""synonyms"": [""status category""]
                }
              ]
            }");

            return sb.ToString();
        }

        private static string FormatClassification(ColumnVertex column)
        {
            if (column?.Classification == null)
            {
                return "Unknown";
            }

            var labels = new[]
            {
                column.Classification.CategoryLabel,
                column.Classification.AttributeLabel
            }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToList();

            return labels.Count == 0 ? "Unknown" : string.Join(" / ", labels);
        }

        private static string FormatNullable<T>(T value)
        {
            if (value == null)
            {
                return "n/a";
            }

            return value.ToString();
        }

        private string StripMarkdownJsonBlock(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "{}";
            raw = raw.Trim();
            if (raw.StartsWith("```json", StringComparison.OrdinalIgnoreCase)) raw = raw.Substring(7);
            else if (raw.StartsWith("```")) raw = raw.Substring(3);
            if (raw.EndsWith("```")) raw = raw.Substring(0, raw.Length - 3);
            return raw.Trim();
        }

        // --- DTOs with Fallback Properties ---

        private class AiDiscoveryResponse
        {
            public List<AiMeasure> Measures { get; set; }
            public List<AiDimension> Dimensions { get; set; }
        }

        private class AiMeasure
        {
            public string Name { get; set; }
            public string Label { get; set; }
            public string Description { get; set; }
            public string DataType { get; set; }
            public List<string> Synonyms { get; set; }

            [JsonPropertyName("expression")]
            public string Expression { get; set; }

            // Fallback if AI gets confused and uses "sql"
            [JsonPropertyName("sql")]
            public string Sql { get; set; }
        }

        private class AiDimension
        {
            public string Name { get; set; }
            public string Label { get; set; }
            public string Description { get; set; }

            [JsonPropertyName("expression")]
            public string Expression { get; set; }

            [JsonPropertyName("sql")]
            public string Sql { get; set; }

            public string DataType { get; set; }
            public string DerivationType { get; set; }
            public List<string> SourceColumns { get; set; }
            public List<string> Synonyms { get; set; }
        }
    }
}