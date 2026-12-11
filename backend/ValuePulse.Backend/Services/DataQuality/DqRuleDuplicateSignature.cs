using System.Text.Json;
using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.Services.DataQuality;

/// <summary>
/// Detects duplicate DQ rule instances (same definition, target, and condition payload).
/// </summary>
public static class DqRuleDuplicateSignature
{
    public static string Compute(DQRuleVertex rule)
    {
        var norm = NormalizeConditionsJson(rule.ConfiguredConditionsJson);
        return $"{rule.RuleDefinitionId?.ToLowerInvariant()}|{rule.TargetType?.ToLowerInvariant()}|{rule.TargetName?.ToLowerInvariant()}|{norm}";
    }

    public static string NormalizeConditionsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = false });
        }
        catch
        {
            return json.Trim();
        }
    }
}
