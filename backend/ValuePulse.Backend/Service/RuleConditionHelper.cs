using System.Text.Json;
/// <summary>
/// A helper class to generically access rule conditions without needing a
/// separate deserialization class for every rule type.
/// </summary>
public class RuleConditionHelper
{
    private readonly Dictionary<string, JsonElement> _conditions;
    private static readonly JsonSerializerOptions _options = new() { PropertyNameCaseInsensitive = true };

    public RuleConditionHelper(string configuredConditionsJson)
    {
        if (string.IsNullOrWhiteSpace(configuredConditionsJson) || configuredConditionsJson.Trim() == "{}")
        {
            _conditions = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            _conditions = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(configuredConditionsJson, _options)
                          ?? new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Safely gets a condition value of a specified type.
    /// </summary>
    /// <typeparam name="T">The target type (e.g., string, double?, int?).</typeparam>
    /// <param name="key">The condition ID (e.g., "maxMissing").</param>
    /// <returns>The value if found and convertible, otherwise the default for the type.</returns>
    public T? GetValue<T>(string key)
    {
        if (!_conditions.TryGetValue(key, out var element))
        {
            return default;
        }

        try
        {
            return element.Deserialize<T>(_options);
        }
        catch (JsonException)
        {
            // Handle cases where the value is present but in the wrong format.
            return default;
        }
    }
}


