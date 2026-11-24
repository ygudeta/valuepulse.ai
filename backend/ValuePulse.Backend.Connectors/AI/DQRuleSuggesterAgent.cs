using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.Connectors.AI
{
    public enum ConditionInferenceMode { Heuristic, AI, Hybrid }

    public class DQRuleSuggesterAgent
    {
        private readonly OpenAIService _openAIService;
        public readonly List<RuleDefinition> _ruleDefinitions;
        private readonly string _ruleDefinitionsForPrompt;
        private readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonElementConverter() }
        };

        private const string RuleDefinitionsJson = @"
        [
            { ""id"": ""accuracy"", ""label"": ""Accuracy"", ""color"": ""tertiary"", ""note"": ""Data should accurately represent real-world entities."",
                ""conditions"": [ { ""id"": ""minScore"", ""type"": ""number"", ""label"": ""Minimum Accuracy Score"" }, { ""id"": ""maxScore"", ""type"": ""number"", ""label"": ""Maximum Accuracy Score"" } ]
            },
            { ""id"": ""completeness"", ""label"": ""Completeness"", ""color"": ""success"", ""note"": ""Identifies empty, null, or missing data."",
                ""conditions"": [ { ""id"": ""nullCheck"", ""type"": ""select"", ""label"": ""Check for Null Values"", ""options"": [ { ""id"": ""enabled"", ""label"": ""Enabled"" }, { ""id"": ""disabled"", ""label"": ""Disabled"" } ] }, { ""id"": ""maxMissing"", ""type"": ""number"", ""label"": ""Maximum Missing Fields Allowed"" } ]
            },
            { ""id"": ""conformity"", ""label"": ""Conformity"", ""color"": ""base"", ""note"": ""Ensures data follows formatting standards."",
                ""conditions"": [ { ""id"": ""format"", ""type"": ""text"", ""label"": ""Required Format or Pattern"" }, { ""id"": ""allowedValues"", ""type"": ""check"", ""label"": ""Allowed Values"", ""value"": [], ""options"": [] } ]
            },
            { ""id"": ""consistency"", ""label"": ""Consistency"", ""color"": ""info"", ""note"": ""Checks for contradictions within or across records (reviewed by a person; not checked automatically yet)."",
                ""conditions"": [ { ""id"": ""checkAcrossSystems"", ""type"": ""radio"", ""label"": ""Check Consistency Across Systems"", ""options"": [ { ""id"": ""yes"", ""label"": ""Yes"" }, { ""id"": ""no"", ""label"": ""No"" } ] } ]
            },
            { ""id"": ""timeliness"", ""label"": ""Timeliness"", ""color"": ""warning"", ""note"": ""Ensures data is up to date and accessible promptly."",
                ""conditions"": [ { ""id"": ""maxAgeDays"", ""type"": ""number"", ""label"": ""Maximum Data Age (days)"" }, { ""id"": ""updateFrequencyHours"", ""type"": ""number"", ""label"": ""Expected Update Frequency (hours)"" } ]
            },
            { ""id"": ""uniqueness"", ""label"": ""Uniqueness"", ""color"": ""error"", ""note"": ""Checks for duplicated values where none should exist."",
                ""conditions"": [ { ""id"": ""uniqueFields"", ""type"": ""text"", ""label"": ""Fields to Enforce Uniqueness"" }, { ""id"": ""maxDuplicatePercent"", ""type"": ""number"", ""label"": ""Repeated values allowed (%)"" } ]
            },
            { ""id"": ""integrity"", ""label"": ""Integrity"", ""color"": ""muted"", ""note"": ""Foreign key and referential integrity checks."",
                ""conditions"": [ { ""id"": ""fkReferenceTable"", ""type"": ""text"", ""label"": ""Reference Table"" }, { ""id"": ""fkReferenceField"", ""type"": ""text"", ""label"": ""Reference Field"" } ]
            },
            { ""id"": ""validity"", ""label"": ""Validity"", ""color"": ""violet"", ""note"": ""Domain and lookup-based validation."",
                ""conditions"": [ { ""id"": ""lookupTable"", ""type"": ""text"", ""label"": ""Lookup Table"" }, { ""id"": ""lookupField"", ""type"": ""text"", ""label"": ""Lookup Field"" } ]
            },
            { ""id"": ""plausibility"", ""label"": ""Plausibility"", ""color"": ""cyan"", ""note"": ""Plausibility, range, and outlier checks."",
                ""conditions"": [ { ""id"": ""minValue"", ""type"": ""number"", ""label"": ""Minimum Plausible Value"" }, { ""id"": ""maxValue"", ""type"": ""number"", ""label"": ""Maximum Plausible Value"" } ]
            }
        ]
        ";

        public DQRuleSuggesterAgent(OpenAIService openAIService)
        {
            _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
            _ruleDefinitions = JsonSerializer.Deserialize<List<RuleDefinition>>(RuleDefinitionsJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<RuleDefinition>();
            _ruleDefinitionsForPrompt = FormatRuleDefinitionsForPrompt(_ruleDefinitions);
        }

        public async Task<List<SuggestedRule>> SuggestRulesAsync(UnifiedTable table, QueryResultTable sampleData = null, ConditionInferenceMode mode = ConditionInferenceMode.Hybrid)
        {
            if (table?.Columns == null || !table.Columns.Any()) return new List<SuggestedRule>();

            var columnInput = table.Columns
                .Select(col => new { col.Name, col.DataType, col.Description, col.BusinessMeaning, col.BusinessRole, col.Classification })
                .ToList();

            var profiling = ComputeProfiling(sampleData, table);

            var sampleDataSection = "";
            if (sampleData != null && sampleData.Rows.Any())
            {
                var sampleJson = new { columns = sampleData.Columns.Select(c => c.Name), rows = sampleData.Rows };
                sampleDataSection = $"**SampleData**:\n```json\n{JsonSerializer.Serialize(sampleJson, new JsonSerializerOptions { WriteIndented = true })}\n```\n";
            }

            var profilingJson = JsonSerializer.Serialize(profiling, new JsonSerializerOptions { WriteIndented = true });

            var fullPrompt = new StringBuilder();
            fullPrompt.AppendLine("You are a Senior Data Quality Engineer. Given column metadata and profiling statistics, propose DQ rules and fully specify condition parameters.");
            fullPrompt.AppendLine("Available Dimensions:");
            fullPrompt.AppendLine(_ruleDefinitionsForPrompt);
            fullPrompt.AppendLine("Instructions:");
            fullPrompt.AppendLine("- Use profiling stats (nullRatio, uniqueRatio, distinctCount, min, max, topValues) to infer parameters.");
            fullPrompt.AppendLine("- For conformity infer regex or allowedValues from topValues.");
            fullPrompt.AppendLine("- For uniqueness set uniqueFields when appropriate and include a confidence score between 0 and 1 as `confidence`.");
            fullPrompt.AppendLine("- For completeness set `nullCheck` to enabled when nullRatio > 0.01 and propose `maxMissing` as percentage or absolute count based on sample size.");
            fullPrompt.AppendLine("- For timeliness infer `maxAgeDays` from data range and `updateFrequencyHours` from update patterns or column naming heuristics.");
            fullPrompt.AppendLine("- Output ONLY a JSON array where each object contains: targetType, targetName, ruleDefinitionId, suggestionReason, suggestedConditions (object), confidence (0-1).");
            fullPrompt.AppendLine("- If profiling statistics are empty or sampleCount = 0, infer reasonable baseline DQ rules using column name, description, and domain knowledge.\r\n");
            fullPrompt.AppendLine();
            fullPrompt.AppendLine($"Table: {table.Name}");
            fullPrompt.AppendLine("Columns:");
            fullPrompt.AppendLine(JsonSerializer.Serialize(columnInput, new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
            fullPrompt.AppendLine();
            fullPrompt.AppendLine("Profiling summary per column:");
            fullPrompt.AppendLine("```json");
            fullPrompt.AppendLine(profilingJson);
            fullPrompt.AppendLine("```");
            if (!string.IsNullOrEmpty(sampleDataSection)) fullPrompt.AppendLine(sampleDataSection);

            var rawResponse = await _openAIService.GetChatCompletionAsync(fullPrompt.ToString(), new AiModelRequestContext { ComponentId = "dq-rule-suggester", ComponentName = "Data Quality Rule Suggester", TierKey = "tier2" });
            var cleanJson = StripMarkdownJsonBlock(rawResponse);

            List<LLMSuggestedRule> aiSuggestions;
            try
            {
                aiSuggestions = JsonSerializer.Deserialize<List<LLMSuggestedRule>>(cleanJson, _jsonOptions) ?? new List<LLMSuggestedRule>();
            }
            catch (JsonException)
            {
                return new List<SuggestedRule>();
            }

            var final = PostProcessAISuggestions(aiSuggestions, table, profiling, mode);
            return final;
        }

        private Dictionary<string, ColumnProfile> ComputeProfiling(QueryResultTable sampleData, UnifiedTable table)
        {
            var profiles = new Dictionary<string, ColumnProfile>(StringComparer.OrdinalIgnoreCase);
            foreach (var col in table.Columns)
            {
                profiles[col.Name] = new ColumnProfile
                {
                    ColumnName = col.Name,
                    DataType = col.DataType,
                    SampleCount = 0,
                    NullCount = 0,
                    DistinctCount = 0,
                    UniqueRatio = 0,
                    NullRatio = 0,
                    Min = null,
                    Max = null,
                    TopValues = new List<KeyValuePair<string, int>>()
                };
            }

            if (sampleData == null || sampleData.Rows == null || !sampleData.Rows.Any()) return profiles;

            foreach (var col in sampleData.Columns)
            {
                var colName = col.Name;

                var values = sampleData.Rows
                    .Select(r => sampleData.Columns.IndexOf(col) >= 0 && sampleData.Columns.IndexOf(col) < r.Count ? r[sampleData.Columns.IndexOf(col)] : null)
                    .ToList();

                var nonNull = values.Where(v => v != null).ToList();
                var sampleCount = values.Count;
                var nullCount = values.Count(v => v == null);
                var distinct = nonNull.Select(v => v?.ToString()).Where(s => s != null).Distinct().Count();
                var uniqueRatio = sampleCount == 0 ? 0 : (double)distinct / sampleCount;
                object min = null, max = null;

                var numericParsed = nonNull.Select(v =>
                {
                    if (v == null) return (double?)null;
                    if (double.TryParse(v.ToString(), out var d)) return (double?)d;
                    return (double?)null;
                }).Where(d => d.HasValue).Select(d => d.Value).ToList();

                if (numericParsed.Any())
                {
                    min = numericParsed.Min();
                    max = numericParsed.Max();
                }
                else
                {
                    DateTime parsedDate;
                    var dateParsed = nonNull.Where(v => DateTime.TryParse(v?.ToString(), out parsedDate)).Select(v => DateTime.Parse(v.ToString())).ToList();
                    if (dateParsed.Any())
                    {
                        min = dateParsed.Min().ToString("o");
                        max = dateParsed.Max().ToString("o");
                    }
                }

                var topValues = nonNull
                    .GroupBy(v => v?.ToString() ?? "")
                    .Select(g => new KeyValuePair<string, int>(g.Key, g.Count()))
                    .OrderByDescending(kv => kv.Value)
                    .Take(10)
                    .ToList();

                if (!profiles.ContainsKey(colName))
                    profiles[colName] = new ColumnProfile { ColumnName = colName };

                var p = profiles[colName];
                p.SampleCount = sampleCount;
                p.NullCount = nullCount;
                p.DistinctCount = distinct;
                p.UniqueRatio = uniqueRatio;
                p.NullRatio = sampleCount == 0 ? 0 : (double)nullCount / sampleCount;
                p.Min = min;
                p.Max = max;
                p.TopValues = topValues;
            }

            return profiles;
        }

        private List<SuggestedRule> PostProcessAISuggestions(List<LLMSuggestedRule> aiSuggestions, UnifiedTable table, Dictionary<string, ColumnProfile> profiling, ConditionInferenceMode mode)
        {
            var processed = new List<SuggestedRule>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var s in aiSuggestions)
            {
                if (string.IsNullOrWhiteSpace(s.TargetName) || string.IsNullOrWhiteSpace(s.RuleDefinitionId)) continue;
                if (!table.Columns.Any(c => c.Name.Equals(s.TargetName, StringComparison.OrdinalIgnoreCase))) continue;

                var key = $"{s.TargetName}_{s.RuleDefinitionId}";
                if (!seen.Add(key)) continue;

                var ruleDef = _ruleDefinitions.FirstOrDefault(r => r.Id.Equals(s.RuleDefinitionId, StringComparison.OrdinalIgnoreCase));
                var suggestedConditionsElement = s.SuggestedConditions.ValueKind != JsonValueKind.Undefined
                    ? s.SuggestedConditions
                    : JsonSerializer.SerializeToElement(new { });

                var validatedConditions = ValidateAndNormalizeConditions(suggestedConditionsElement, ruleDef, profiling.GetValueOrDefault(s.TargetName), out double validationScore);

                double aiConfidence = s.Confidence.HasValue ? s.Confidence.Value : 0.5;
                double finalConfidence = aiConfidence * 0.7 + validationScore * 0.3;

                if (mode == ConditionInferenceMode.Heuristic)
                {
                    var heuristic = HeuristicDefaultsForColumn(ruleDef, table.Columns.First(c => c.Name.Equals(s.TargetName, StringComparison.OrdinalIgnoreCase)));
                    validatedConditions = heuristic;
                    finalConfidence = 0.6;
                }
                else if (mode == ConditionInferenceMode.Hybrid)
                {
                    if (finalConfidence < 0.5)
                    {
                        var heuristic = HeuristicDefaultsForColumn(ruleDef, table.Columns.First(c => c.Name.Equals(s.TargetName, StringComparison.OrdinalIgnoreCase)));
                        foreach (var kv in heuristic.EnumerateObject())
                        {
                            if (!validatedConditions.TryGetProperty(kv.Name, out _))
                            {
                                var obj = kv.Value.Clone();
                                var dict = JsonElementToDictionary(validatedConditions);
                                dict[kv.Name] = obj;
                                validatedConditions = JsonSerializer.SerializeToElement(dict);
                            }
                        }
                        finalConfidence = Math.Max(finalConfidence, 0.6);
                    }
                }

                var suggestedRule = new SuggestedRule
                {
                    TargetType = s.TargetType ?? "Column",
                    TargetName = s.TargetName,
                    RuleDefinitionId = s.RuleDefinitionId,
                    SuggestionReason = s.SuggestionReason,
                    SuggestedConditions = validatedConditions,
                    Confidence = finalConfidence
                };

                var ruleColor = ruleDef?.Color ?? "secondary";
                suggestedRule.Color = ruleColor;

                processed.Add(suggestedRule);
            }

            return processed;
        }

        private JsonElement ValidateAndNormalizeConditions(JsonElement conditionsElement, RuleDefinition ruleDef, ColumnProfile profile, out double score)
        {
            var dict = JsonElementToDictionary(conditionsElement);
            score = 0.5;
            int checks = 0;
            int passes = 0;

            if (ruleDef?.Conditions != null)
            {
                foreach (var cond in ruleDef.Conditions)
                {
                    checks++;
                    if (dict.TryGetValue(cond.Id, out var value))
                    {
                        bool pass = true;
                        if (cond.Id.Equals("format", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.String)
                        {
                            var pattern = value.GetString();
                            try { _ = new Regex(pattern); }
                            catch { pass = false; dict[cond.Id] = JsonSerializer.SerializeToElement<string>(""); }
                        }
                        if (cond.Id.Equals("maxMissing", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.Number)
                        {
                            var v = value.GetDouble();
                            if (v < 0 || v > 10000) { pass = false; dict[cond.Id] = JsonSerializer.SerializeToElement<int>(GetSafeMaxMissing(profile)); }
                        }
                        if (cond.Id.Equals("maxAgeDays", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.Number)
                        {
                            var v = value.GetDouble();
                            if (v < 0 || v > 36500) { pass = false; dict[cond.Id] = JsonSerializer.SerializeToElement<int>(365); }
                        }
                        if (pass) passes++;
                    }
                    else
                    {
                        checks++;
                        var defaultVal = InferConditionFromProfile(cond, profile);
                        if (defaultVal.ValueKind != JsonValueKind.Undefined)
                        {
                            dict[cond.Id] = defaultVal;
                            passes++;
                        }
                    }
                }
            }

            if (checks > 0) score = (double)passes / checks;
            return JsonSerializer.SerializeToElement(dict);
        }

        private IDictionary<string, JsonElement> JsonElementToDictionary(JsonElement element)
        {
            var dict = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            if (element.ValueKind != JsonValueKind.Object) return dict;
            foreach (var p in element.EnumerateObject()) dict[p.Name] = p.Value.Clone();
            return dict;
        }

        private JsonElement HeuristicDefaultsForColumn(RuleDefinition ruleDef, UnifiedColumn column)
        {
            var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (ruleDef == null) return JsonSerializer.SerializeToElement(dict);
            foreach (var cond in ruleDef.Conditions)
            {
                switch (cond.Id)
                {
                    case "nullCheck":
                        dict[cond.Id] = column.IsPrimaryKey == true || column.Name.ToLowerInvariant().Contains("id") ? "enabled" : "disabled";
                        break;
                    case "maxMissing":
                        dict[cond.Id] = 5;
                        break;
                    case "format":
                        var n = column.Name.ToLowerInvariant();
                        if (n.Contains("email")) dict[cond.Id] = @"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$";
                        else if (n.Contains("phone")) dict[cond.Id] = @"^\+?[1-9]\d{1,14}$";
                        break;
                    case "allowedValues":
                        dict[cond.Id] = new { value = new List<string>(), options = new List<Option>() };
                        break;
                    case "maxAgeDays":
                        dict[cond.Id] = column.Name.ToLowerInvariant().Contains("created") ? 3650 : 365;
                        break;
                    case "updateFrequencyHours":
                        dict[cond.Id] = 24;
                        break;
                    case "uniqueFields":
                        dict[cond.Id] = column.Name;
                        break;
                    default:
                        break;
                }
            }
            return JsonSerializer.SerializeToElement(dict);
        }

        private JsonElement InferConditionFromProfile(ConditionDefinition cond, ColumnProfile profile)
        {
            if (profile == null) return default;
            switch (cond.Id)
            {
                case "nullCheck":
                    return JsonSerializer.SerializeToElement(profile.NullRatio > 0.01 ? "enabled" : "disabled");
                case "maxMissing":
                    if (profile.SampleCount > 0)
                    {
                        var pct = Math.Round(profile.NullRatio * 100, 2);
                        return JsonSerializer.SerializeToElement(pct);
                    }
                    return JsonSerializer.SerializeToElement(5);
                case "allowedValues":
                    if (profile.DistinctCount > 0 && profile.DistinctCount <= 50 && profile.TopValues != null)
                    {
                        var vals = profile.TopValues.Select(kv => kv.Key).Where(k => !string.IsNullOrEmpty(k)).Take(50).ToList();
                        var options = vals.Select(v => new Option { Id = v, Label = v }).ToList();
                        var obj = new { value = vals, options = options };
                        return JsonSerializer.SerializeToElement(obj);
                    }
                    return JsonSerializer.SerializeToElement(new { value = new List<string>(), options = new List<Option>() });
                case "format":
                    if (profile.TopValues != null && profile.TopValues.Count > 0 && profile.DistinctCount <= 200 && profile.TopValues.Count >= 3)
                    {
                        var sample = profile.TopValues.Take(10).Select(kv => kv.Key).Where(k => !string.IsNullOrEmpty(k)).ToList();
                        if (sample.All(s => IsIsoDate(s))) return JsonSerializer.SerializeToElement(@"^\d{4}-\d{2}-\d{2}$");
                        if (sample.All(s => s.Contains("@"))) return JsonSerializer.SerializeToElement(@"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$");
                    }
                    return default;
                case "maxAgeDays":
                    if (profile.Min != null && profile.Max != null && DateTime.TryParse(profile.Max.ToString(), out var maxDate))
                    {
                        var days = (DateTime.UtcNow - maxDate.ToUniversalTime()).TotalDays;
                        return JsonSerializer.SerializeToElement((int)Math.Max(1, Math.Ceiling(days)));
                    }
                    return JsonSerializer.SerializeToElement(365);
                case "updateFrequencyHours":
                    return JsonSerializer.SerializeToElement(24);
                case "uniqueFields":
                    return JsonSerializer.SerializeToElement(profile.ColumnName);
                default:
                    return default;
            }
        }

        private int GetSafeMaxMissing(ColumnProfile profile)
        {
            if (profile == null) return 5;
            if (profile.SampleCount == 0) return 5;
            return (int)Math.Round(profile.NullRatio * profile.SampleCount);
        }

        private static bool IsIsoDate(string s)
        {
            return DateTime.TryParse(s, out _);
        }

        private string FormatRuleDefinitionsForPrompt(List<RuleDefinition> definitions)
        {
            var sb = new StringBuilder();
            foreach (var d in definitions)
            {
                sb.AppendLine($"- id: {d.Id} ({d.Label})");
                sb.AppendLine("  conditions:");
                foreach (var c in d.Conditions) sb.AppendLine($"    - {c.Id} ({c.Type})");
            }
            return sb.ToString();
        }

        private string StripMarkdownJsonBlock(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            raw = raw.Replace("\r\n", "\n").Trim();
            if (raw.StartsWith("```"))
            {
                var lines = raw.Split('\n').ToList();
                if (lines.Count > 0 && lines[0].Trim().StartsWith("```")) lines.RemoveAt(0);
                if (lines.Count > 0 && lines[^1].Trim() == "```") lines.RemoveAt(lines.Count - 1);
                raw = string.Join('\n', lines).Trim();
            }
            return raw;
        }

        private class ColumnProfile
        {
            public string ColumnName { get; set; }
            public string DataType { get; set; }
            public int SampleCount { get; set; }
            public int NullCount { get; set; }
            public int DistinctCount { get; set; }
            public double UniqueRatio { get; set; }
            public double NullRatio { get; set; }
            public object Min { get; set; }
            public object Max { get; set; }
            public List<KeyValuePair<string, int>> TopValues { get; set; }
        }

        private class LLMSuggestedRule
        {
            public string TargetType { get; set; }
            public string TargetName { get; set; }
            public string RuleDefinitionId { get; set; }
            public string SuggestionReason { get; set; }
            public JsonElement SuggestedConditions { get; set; }
            public double? Confidence { get; set; }
        }

        public class RuleDefinition
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public string Color { get; set; }
            public string Note { get; set; }
            public List<ConditionDefinition> Conditions { get; set; }
        }

        public class ConditionDefinition
        {
            public string Id { get; set; }
            public string Type { get; set; }
            public string Label { get; set; }
            public List<Option>? Options { get; set; }
            public List<string>? Value { get; set; }
        }


    }

    public class JsonElementConverter : JsonConverter<JsonElement>
    {
        public override JsonElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            return doc.RootElement.Clone();
        }

        public override void Write(Utf8JsonWriter writer, JsonElement value, JsonSerializerOptions options)
        {
            value.WriteTo(writer);
        }
    }
}
