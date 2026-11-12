using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// A custom JsonConverter to handle the polymorphic serialization and deserialization
    /// of the RepositoryBase class hierarchy. This provides a programmatic and robust
    /// alternative to using [JsonDerivedType] attributes.
    /// </summary>
    public class RepositoryBaseConverter : JsonConverter<RepositoryBase>
    {
        /// <summary>
        /// Reads the JSON and deserializes it into the correct derived type based on the "type" property.
        /// </summary>
        public override RepositoryBase? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            // First, parse the JSON into a JsonElement so we can inspect it without consuming the reader.
            using var jsonDoc = JsonDocument.ParseValue(ref reader);
            var jsonObject = jsonDoc.RootElement;

            // Get the "type" property which acts as our discriminator.
            if (!jsonObject.TryGetProperty("type", out var typeProperty))
            {
                throw new JsonException("The 'type' property is missing from the repository item JSON.");
            }

            var typeString = typeProperty.GetString();
            if (string.IsNullOrEmpty(typeString))
            {
                throw new JsonException("The 'type' property cannot be null or empty.");
            }

            // Based on the type string, deserialize the raw JSON text into the correct C# object.
            return typeString switch
            {
                "catalog" => JsonSerializer.Deserialize<RepositoryCatalog>(jsonObject.GetRawText(), options),
                "schema" => JsonSerializer.Deserialize<RepositorySchema>(jsonObject.GetRawText(), options),
                "database" => JsonSerializer.Deserialize<RepositoryDatabase>(jsonObject.GetRawText(), options),
                "table" => JsonSerializer.Deserialize<RepositoryTable>(jsonObject.GetRawText(), options),
                "view" => JsonSerializer.Deserialize<RepositoryView>(jsonObject.GetRawText(), options),
                "procedure" => JsonSerializer.Deserialize<RepositoryProcedure>(jsonObject.GetRawText(), options),
                "file" => JsonSerializer.Deserialize<RepositoryFile>(jsonObject.GetRawText(), options),
                _ => throw new NotSupportedException($"The repository type '{typeString}' is not supported.")
            };
        }

        /// <summary>
        /// Writes the C# object to JSON, ensuring it is serialized as its actual derived type.
        /// </summary>
        public override void Write(Utf8JsonWriter writer, RepositoryBase value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            // This is a robust pattern: we re-delegate to the main serializer, but this time
            // we provide the object's *actual* runtime type (e.g., RepositoryCatalog).
            // This ensures all properties of the derived type are correctly serialized.
            var type = value.GetType();
            JsonSerializer.Serialize(writer, value, type, options);
        }
    }
}
