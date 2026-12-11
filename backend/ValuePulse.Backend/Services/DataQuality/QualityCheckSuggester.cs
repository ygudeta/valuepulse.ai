using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Services.DataQuality;

/// <summary>A suggested check, in the rule catalog's terms (type + conditions), with why.</summary>
public sealed class SuggestedCheck
{
    [JsonPropertyName("column")] public string Column { get; set; } = "";
    [JsonPropertyName("columnId")] public string ColumnId { get; set; } = "";
    /// <summary>completeness | uniqueness | plausibility | conformity | timeliness</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("conditions")] public Dictionary<string, object?> Conditions { get; set; } = new();
    /// <summary>blocking | warning</summary>
    [JsonPropertyName("severity")] public string Severity { get; set; } = "warning";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

/// <summary>
/// Suggests checks from what each column is (its classification), with no AI call: identifiers are unique and filled;
/// categories take only the values seen; counts, durations, distances and money are not negative; load timestamps are
/// recent; emails and airport codes follow their format. Columns the business would stop on get "blocking".
/// </summary>
public static class QualityCheckSuggester
{
    public static List<SuggestedCheck> Suggest(IEnumerable<ColumnVertex> columns)
    {
        var list = new List<SuggestedCheck>();
        foreach (var col in columns)
        {
            var c = col.Classification;
            if (c == null || c.AttributeKey == "class.unclassified") continue;
            var kind = c.Kind ?? ClassificationTaxonomy.KindFor(c);
            var attr = (c.AttributeKey ?? "").ToLowerInvariant();
            var name = col.Name;
            void Add(string type, Dictionary<string, object?> cond, string sev, string why) =>
                list.Add(new SuggestedCheck { Column = name, ColumnId = col.Key, Type = type, Conditions = cond, Severity = sev, Reason = why });

            switch (kind)
            {
                case "identifier":
                    var key = col.IsPrimaryKey || attr == "class.identifier";
                    Add("completeness", new() { ["nullCheck"] = "enabled", ["maxMissing"] = 0 }, key ? "blocking" : "warning", "An identifier should always be filled");
                    if (key) Add("uniqueness", new() { ["maxDuplicatePercent"] = 0 }, "blocking", "Each row should have its own key");
                    break;
                case "category":
                case "flag":
                    if (c.AllowedValues is { Count: > 0 and <= 30 })
                        Add("conformity", new() { ["allowedValues"] = c.AllowedValues }, "warning", $"Only these {c.AllowedValues.Count} values were seen");
                    Add("completeness", new() { ["nullCheck"] = "enabled", ["maxMissing"] = 0 }, "warning", "A category should be set on every row");
                    break;
                case "measure":
                    if (attr is "class.count" or "class.quantity" or "class.duration" or "class.distance" or "class.monetary_amount" or "class.rate")
                        Add("plausibility", new() { ["minValue"] = 0 }, "warning", c.Unit != null ? $"Can't be negative (it counts {c.Unit})" : "Can't be negative");
                    else if (attr == "class.percentage")
                        Add("plausibility", new() { ["minValue"] = 0 }, "warning", "A percentage can't be negative");
                    break;
                case "datetime":
                    if (attr.Contains("ingestion") || attr.Contains("timestamp") && name.Contains("ingest", StringComparison.OrdinalIgnoreCase) || name.Contains("loaded", StringComparison.OrdinalIgnoreCase) || name.Contains("updated", StringComparison.OrdinalIgnoreCase))
                        Add("timeliness", new() { ["maxAgeDays"] = 2 }, "warning", "Load times show whether the data is being refreshed");
                    break;
            }

            if (attr == "class.email_address")
                Add("conformity", new() { ["format"] = @"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$" }, "warning", "Emails should be valid addresses");
            if (attr == "class.icao_iata_code")
                Add("conformity", new() { ["format"] = "^[A-Z]{3,4}$" }, "warning", "Airport codes are 3 (IATA) or 4 (ICAO) capital letters");
            if (attr == "class.currency_code")
                Add("conformity", new() { ["format"] = "^[A-Z]{3}$" }, "warning", "Currency codes are 3 capital letters");
        }
        return list;
    }
}
