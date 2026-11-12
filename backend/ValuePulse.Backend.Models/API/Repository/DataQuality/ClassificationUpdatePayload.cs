using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    public class ClassificationUpdatePayload
    {
        [JsonPropertyName("semantic")]
        [JsonConverter(typeof(ClassificationFieldPayloadConverter))]
        public ClassificationFieldPayload? Semantic { get; set; }

        [JsonPropertyName("attribute")]
        [JsonConverter(typeof(ClassificationFieldPayloadConverter))]
        public ClassificationFieldPayload? Attribute { get; set; }

        /// <summary>public | internal | confidential | restricted (never below what the classification implies). Null: unchanged.</summary>
        [JsonPropertyName("sensitivity")]
        public string? Sensitivity { get; set; }

        /// <summary>For measures: the unit. Null: unchanged.</summary>
        [JsonPropertyName("unit")]
        public string? Unit { get; set; }
    }

    public class ClassificationFieldPayload
    {
        [JsonPropertyName("key")]
        public string? Key { get; set; }

        [JsonPropertyName("label")]
        public string? Label { get; set; }
    }

    /// <summary>
    /// Handles both flat string values ("location") and object values ({ "key": "location", "label": "Location" }).
    /// </summary>
    public class ClassificationFieldPayloadConverter : JsonConverter<ClassificationFieldPayload>
    {
        public override ClassificationFieldPayload? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            if (reader.TokenType == JsonTokenType.String)
            {
                var value = reader.GetString();
                return new ClassificationFieldPayload { Key = value };
            }

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                string? key = null;
                string? label = null;

                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject)
                        break;

                    if (reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var propName = reader.GetString();
                        reader.Read();

                        switch (propName?.ToLowerInvariant())
                        {
                            case "key":
                                key = reader.GetString();
                                break;
                            case "label":
                                label = reader.GetString();
                                break;
                        }
                    }
                }

                return new ClassificationFieldPayload { Key = key, Label = label };
            }

            throw new JsonException($"Unexpected token type {reader.TokenType} for ClassificationFieldPayload.");
        }

        public override void Write(Utf8JsonWriter writer, ClassificationFieldPayload value, JsonSerializerOptions options)
        {
            JsonSerializer.Serialize(writer, value, typeof(ClassificationFieldPayload), options);
        }
    }
}
