using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    /// <summary>
    /// Deserializes <see cref="Metrics"/> from either legacy string arrays (x/y/single) or full <see cref="SemanticView"/> objects.
    /// </summary>
    public sealed class MetricsInputJsonConverter : JsonConverter<Metrics?>
    {
        private static readonly JsonSerializerOptions SemanticOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public override Metrics? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            if (reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException("Expected JSON object for metrics.");

            var m = new Metrics();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    return m;

                if (reader.TokenType != JsonTokenType.PropertyName)
                    continue;

                var prop = reader.GetString();
                reader.Read();

                if (string.Equals(prop, "x", StringComparison.OrdinalIgnoreCase))
                    m.X = ReadSemanticList(ref reader, "dimension");
                else if (string.Equals(prop, "y", StringComparison.OrdinalIgnoreCase))
                    m.Y = ReadSemanticList(ref reader, "measure");
                else if (string.Equals(prop, "single", StringComparison.OrdinalIgnoreCase))
                    m.Single = ReadSemanticList(ref reader, "measure");
                else
                    reader.Skip();
            }

            return m;
        }

        private static List<SemanticView>? ReadSemanticList(ref Utf8JsonReader reader, string defaultFlag)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException("Expected JSON array for metrics axis.");

            var list = new List<SemanticView>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.String:
                    {
                        var s = reader.GetString()!;
                        list.Add(new SemanticView { Id = s, Name = s, Flag = defaultFlag });
                        break;
                    }
                    case JsonTokenType.StartObject:
                    {
                        var sv = JsonSerializer.Deserialize<SemanticView>(ref reader, SemanticOptions);
                        if (sv != null)
                        {
                            if (string.IsNullOrEmpty(sv.Flag))
                                sv.Flag = defaultFlag;
                            list.Add(sv);
                        }
                        break;
                    }
                    default:
                        reader.Skip();
                        break;
                }
            }

            return list;
        }

        public override void Write(Utf8JsonWriter writer, Metrics? value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            JsonSerializer.Serialize(writer, value, options);
        }
    }
}
