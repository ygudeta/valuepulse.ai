using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Connectors.AI
{
    public class ColumnClassifierAgent
    {
        private readonly OpenAIService _openAIService;
        private readonly string _classificationsForPrompt;

        public ColumnClassifierAgent(OpenAIService openAIService)
        {
            _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
            _classificationsForPrompt = ClassificationTaxonomy.FormatForPrompt();
        }

        public Task<List<UnifiedColumn>> ClassifyAsync(string tableName, List<UnifiedColumn> columns) =>
            ClassifyAsync(tableName, columns, null);

        /// <summary>
        /// Classifies columns from evidence: sampled values first (formats that prove themselves, such as card numbers
        /// with a valid checksum, are classified without the AI), then the AI for the rest, given each column's name,
        /// type, description, statistics and a few example values (never for columns that look sensitive). Each result
        /// carries what kind of column it is, the unit, sensitivity, regulations, a confidence and the reason. Columns go
        /// to the AI in batches; a column missing from a reply is asked again once.
        /// </summary>
        public async Task<List<UnifiedColumn>> ClassifyAsync(string tableName, List<UnifiedColumn> columns, IReadOnlyDictionary<string, ColumnSample>? samples)
        {
            if (columns == null || !columns.Any())
                return new List<UnifiedColumn>();

            ColumnSample? SampleOf(UnifiedColumn c) => samples != null && samples.TryGetValue(c.Name, out var s) ? s : null;

            object Input(UnifiedColumn col)
            {
                var s = SampleOf(col);
                var sensitive = s != null && ColumnEvidence.LooksSensitive(col.Name, s);
                return new
                {
                    col.Name,
                    col.DataType,
                    col.IsNullable,
                    col.IsPrimaryKey,
                    col.IsForeignKey,
                    col.Description,
                    heuristicType = InferSemanticTypeFromName(col.Name),
                    sample = s == null || s.NonNull == 0 ? null : new
                    {
                        sampled = s.Rows,
                        filled = s.NonNull,
                        distinct = s.Distinct,
                        numeric = Math.Round(s.NumericRate, 2),
                        min = s.Min,
                        max = s.Max,
                        formats = s.Patterns.Where(p => p.Value >= 0.5).ToDictionary(p => p.Key, p => p.Value),
                        // example values only for columns that don't look personal or secret
                        examples = sensitive ? null : (s.Values != null && s.Values.Count <= 12 ? s.Values.Take(12).ToList() : s.Examples),
                    },
                };
            }

            var results = new Dictionary<string, ColumnClassificationResult>(StringComparer.OrdinalIgnoreCase);
            async Task AskAsync(List<UnifiedColumn> batch)
            {
                try
                {
                    var raw = await _openAIService.GetChatCompletionAsync(BuildPrompt(tableName, batch.Select(Input).ToList()), new AiModelRequestContext { ComponentId = "column-classifier", ComponentName = "Column Classifier", TierKey = "tier2" });
                    var parsed = JsonSerializer.Deserialize<List<ColumnClassificationResult>>(StripMarkdownJsonBlock(raw), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    foreach (var r in parsed ?? new()) if (!string.IsNullOrWhiteSpace(r.Name)) results[r.Name] = r;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Column classification batch failed for {tableName}: {ex.Message}");
                }
            }

            const int BatchSize = 40;
            for (int i = 0; i < columns.Count; i += BatchSize)
                await AskAsync(columns.Skip(i).Take(BatchSize).ToList());
            var missing = columns.Where(c => !results.ContainsKey(c.Name)).ToList();
            if (missing.Any())
                for (int i = 0; i < missing.Count; i += BatchSize)
                    await AskAsync(missing.Skip(i).Take(BatchSize).ToList());

            foreach (var col in columns)
            {
                var s = SampleOf(col);
                var pattern = s == null ? null : ColumnEvidence.Match(col.Name, s);
                results.TryGetValue(col.Name, out var ai);
                if (ai != null)
                {
                    col.BusinessRole = ai.Role ?? col.BusinessRole;
                    col.BusinessMeaning = ai.BusinessMeaning ?? col.BusinessMeaning;
                }

                // a proven format beats a guess; otherwise the AI's answer, or "unclassified" when it gave none
                DataClassification c;
                if (pattern != null && ClassificationTaxonomy.ResolveByAttributeKey(pattern.AttributeKey) is { } byPattern)
                {
                    c = byPattern;
                    c.Method = "pattern";
                    c.Confidence = pattern.Confidence;
                    c.Evidence = pattern.Evidence;
                }
                else if (ai != null && ClassificationTaxonomy.ResolveByAttributeKey(ai.ClassificationKey) is { } byAi)
                {
                    c = byAi;
                    c.Method = "ai";
                    c.Confidence = ai.Confidence is > 0 and <= 1 ? Math.Round(ai.Confidence.Value, 2) : 0.6;
                    c.Evidence = string.IsNullOrWhiteSpace(ai.Evidence) ? null : ai.Evidence.Trim();
                }
                else
                {
                    c = ClassificationTaxonomy.Unclassified() ?? new DataClassification { CategoryKey = "unclassified", AttributeKey = "class.unclassified", CategoryLabel = "Unclassified", AttributeLabel = "Unclassified" };
                    c.Method = "ai";
                    c.Confidence = 0;
                    c.Evidence = ai == null ? "The AI gave no answer for this column" : $"The AI answered an unknown class \"{ai.ClassificationKey}\"";
                }

                c.Kind = new[] { "identifier", "measure", "category", "datetime", "location", "text", "flag" }.Contains(ai?.Kind?.ToLowerInvariant())
                    && c.Method != "pattern" ? ai!.Kind!.ToLowerInvariant() : ClassificationTaxonomy.KindFor(c, ai?.Role);
                c.Unit = c.Kind == "measure" && !string.IsNullOrWhiteSpace(ai?.Unit) ? ai!.Unit!.Trim() : null;
                // never less sensitive than what the class is; the AI may raise it
                var floor = ClassificationTaxonomy.DefaultSensitivity(c);
                c.Sensitivity = ClassificationTaxonomy.SensitivityRank(ai?.Sensitivity) > ClassificationTaxonomy.SensitivityRank(floor) ? ai!.Sensitivity!.ToLowerInvariant() : floor;
                c.Regulations = ClassificationTaxonomy.RegulationsFor(c)
                    .Concat((ai?.Regulations ?? new()).Select(r => r.ToUpperInvariant()).Where(r => r is "PII" or "PCI" or "PHI" or "GDPR" or "CCPA"))
                    .Distinct().ToList();
                if (c.Regulations.Count > 0 && ClassificationTaxonomy.SensitivityRank(c.Sensitivity) < ClassificationTaxonomy.SensitivityRank("confidential"))
                    c.Sensitivity = "confidential";
                c.StorageIssue = s == null ? null : ColumnEvidence.StorageIssue(col.DataType, s);
                c.AllowedValues = c.Kind is "category" or "flag" && s?.Values != null && ClassificationTaxonomy.SensitivityRank(c.Sensitivity) < 2 ? s.Values : null;
                col.Classification = c;
            }

            return columns;
        }

        private string InferSemanticTypeFromName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var lower = name.ToLowerInvariant();
            if (Regex.IsMatch(lower, @"(_at$|_on$|_date$|timestamp|time|_ts$)")) return "timestamp";
            if (Regex.IsMatch(lower, "(amount|price|total|fee|cost|balance|paid|salary|wage|bonus|tax)")) return "monetary_amount";
            if (Regex.IsMatch(lower, "(currency|ccy|cur|usd|eur|gbp)")) return "currency_code";
            if (Regex.IsMatch(lower, "(credit_card|pan|cc_num)")) return "credit_card";
            if (Regex.IsMatch(lower, "(bank_account|iban|swift|bic)")) return "bank_account";
            if (Regex.IsMatch(lower, "(transaction_id|invoice_id|order_id)")) return "business_identifier";
            if (Regex.IsMatch(lower, "(first_name|last_name|ssn|passport)")) return "pii_name";
            if (Regex.IsMatch(lower, "(_id$|^id$|uuid|guid)")) return "identifier";
            if (Regex.IsMatch(lower, "(email|phone|dob|date_of_birth|ssn)")) return "person_pii";
            if (Regex.IsMatch(lower, "(ip_address|username|mac_address|device_id|user|owner)")) return "digital_identity";
            if (Regex.IsMatch(lower, "(medical_record|mrn|hipaa|phi)")) return "health_phi";
            if (Regex.IsMatch(lower, "(type|category|code|status)")) return "category";
            return null;
        }

        private string BuildPrompt(string tableName, object columnInput)
        {
            var sb = new StringBuilder();
            sb.AppendLine("You are a data modeling and data protection expert. Your task is to analyze the provided database columns and classify them based on their likely business purpose and data sensitivity.");
            sb.AppendLine("Follow a two-step reasoning process for each column:");
            sb.AppendLine("1.  Determine the column's business role (`measure`, `dimension`, or `time`) and infer its business meaning.");
            sb.AppendLine("2.  Based on its name, data type, and inferred meaning, map it to the most specific and relevant `classificationKey` from the comprehensive list provided below.");
            sb.AppendLine();
            sb.AppendLine("Key Instructions:");
            sb.AppendLine("-   **Specificity is Crucial**: Always choose the most specific classification key possible. For example, prefer `class.order_id` over the generic `class.identifier`. Prefer `class.date_of_birth` over `class.date` if applicable.");
            sb.AppendLine("-   **Prioritize Sensitivity**: Be vigilant in identifying and correctly classifying sensitive data types, including PII, financial details (PCI, bank info), health information (PHI), and security credentials.");
            sb.AppendLine("-   **Use the evidence**: each column may carry a `sample` (filled and distinct counts, share of numeric values, min/max, matched `formats`, and a few `examples`). Prefer what the values show over what the name suggests. A measure gets a specific class (count, quantity, duration, distance, percentage, rate, score, monetary amount); use `class.numeric` only when none fits.");
            sb.AppendLine("-   **Age of a thing is not personal**: the age of an aircraft, vehicle, asset or account is `class.duration`; only a person's birth date or age is `class.date_of_birth`.");
            sb.AppendLine("-   **Output Format**: Your entire response MUST be a single JSON array of objects, one per column, with keys: `name`, `role` (measure | dimension | time), `businessMeaning`, `classificationKey`, `kind` (identifier | measure | category | datetime | location | text | flag), `unit` (for measures: years, hours, nm, km, seats, USD, % … else null), `sensitivity` (public | internal | confidential | restricted), `regulations` (array of PII, PCI, PHI, GDPR, CCPA; empty if none), `confidence` (0 to 1: how sure you are of `classificationKey`), and `evidence` (one short sentence: what in the name, description or values decided it). Do not include any text, commentary, or markdown formatting outside of the JSON array.");
            sb.AppendLine();
            sb.AppendLine("Available Data Classifications (use the exact `classificationKey` value):");
            sb.AppendLine(_classificationsForPrompt);
            sb.AppendLine();
            sb.AppendLine("Now, classify the following columns for the table:");
            sb.AppendLine($"Table: {tableName}");
            sb.AppendLine("Columns to Classify:");
            sb.AppendLine(JsonSerializer.Serialize(columnInput, new JsonSerializerOptions { WriteIndented = true }));

            sb.AppendLine();
            sb.AppendLine("Example Response Format:");
            sb.AppendLine(@"[
              { ""name"": ""updated_at"", ""role"": ""time"", ""businessMeaning"": ""Timestamp of the last record update"", ""classificationKey"": ""class.timestamp"", ""kind"": ""datetime"", ""unit"": null, ""sensitivity"": ""internal"", ""regulations"": [], ""confidence"": 0.95, ""evidence"": ""Name ends in _at and values are timestamps"" },
              { ""name"": ""range_nm"", ""role"": ""measure"", ""businessMeaning"": ""Maximum flying distance"", ""classificationKey"": ""class.distance"", ""kind"": ""measure"", ""unit"": ""nm"", ""sensitivity"": ""internal"", ""regulations"": [], ""confidence"": 0.9, ""evidence"": ""Suffix _nm and values 2,000–8,000 fit nautical miles"" },
              { ""name"": ""dob"", ""role"": ""dimension"", ""businessMeaning"": ""Customer's date of birth"", ""classificationKey"": ""class.date_of_birth"" },
              { ""name"": ""subtotal_eur"", ""role"": ""measure"", ""businessMeaning"": ""Order subtotal amount in Euros"", ""classificationKey"": ""class.monetary_amount"" },
              { ""name"": ""cc_token"", ""role"": ""dimension"", ""businessMeaning"": ""Tokenized customer credit card number"", ""classificationKey"": ""class.pan_token"" },
              { ""name"": ""mrn"", ""role"": ""dimension"", ""businessMeaning"": ""Patient Medical Record Number"", ""classificationKey"": ""class.medical_record_number"" },
              { ""name"": ""last_login_ip"", ""role"": ""dimension"", ""businessMeaning"": ""IP address used for the last user login"", ""classificationKey"": ""class.ip_address"" },
              { ""name"": ""api_secret"", ""role"": ""dimension"", ""businessMeaning"": ""Secret key for API authentication"", ""classificationKey"": ""class.client_secret"" }
            ]");

            return sb.ToString();
        }

        private string StripMarkdownJsonBlock(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            raw = raw.Replace("\r\n", "\n").Trim();

            if (raw.StartsWith("```"))
            {
                var firstNewLine = raw.IndexOf('\n');
                var lastBacktick = raw.LastIndexOf("```");

                if (firstNewLine != -1 && lastBacktick > firstNewLine)
                {
                    return raw.Substring(firstNewLine + 1, lastBacktick - (firstNewLine + 1)).Trim();
                }
            }

            if (raw.StartsWith("[") && raw.EndsWith("]"))
            {
                return raw;
            }

            return raw;
        }

        #region DTOs
        private class ColumnClassificationResult
        {
            public string Name { get; set; }
            public string Role { get; set; }
            public string BusinessMeaning { get; set; }
            public string ClassificationKey { get; set; }
            public string? Kind { get; set; }
            public string? Unit { get; set; }
            public string? Sensitivity { get; set; }
            public List<string>? Regulations { get; set; }
            public double? Confidence { get; set; }
            public string? Evidence { get; set; }
        }
        #endregion
    }
}
