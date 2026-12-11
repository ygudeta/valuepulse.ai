using System.Text.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.BI;
/// <summary>
/// Defines a single data source for the BoardRequest.
/// </summary>
public class SourceRequest
{
    /// <summary>
    /// The origin of the data source ("product", "repository", or "query").
    /// </summary>
    [JsonPropertyName("from")] 
    public string From { get; set; }

    /// <summary>
    /// The ID of the corresponding source entity.
    /// </summary>
    [JsonPropertyName("entity")]
    [JsonConverter(typeof(NumberOrStringConverter))]
    public string Entity { get; set; }
}

/// <summary>Ids arrive as 214 or "214": a number used to fail the whole hub call before it reached the method.</summary>
public class NumberOrStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Number => reader.TryGetInt64(out var l) ? l.ToString() : reader.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture),
        JsonTokenType.Null => null,
        _ => JsonDocument.ParseValue(ref reader).RootElement.GetRawText(),
    };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}