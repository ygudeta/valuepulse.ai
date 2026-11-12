using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArangoDBNetStandard.Serialization;

namespace ValuePulse.Backend.Repository.Graph
{


    public class SystemTextJsonSerializer : IApiClientSerialization
    {
        private readonly JsonSerializerOptions _options;

        public SystemTextJsonSerializer(JsonSerializerOptions options = null)
        {
            _options = options ?? new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                IgnoreNullValues = true,
                WriteIndented = false
            };
        }

        public T DeserializeFromStream<T>(Stream stream)
        {
            if (stream == null || !stream.CanRead) return default;

            using (var reader = new StreamReader(stream))
            {
                var text = reader.ReadToEnd();
                return JsonSerializer.Deserialize<T>(text, _options);
            }
        }

        public byte[] Serialize<T>(T item)
        {
            return JsonSerializer.SerializeToUtf8Bytes(item, _options);
        }

        public async Task<T> DeserializeFromStreamAsync<T>(Stream stream)
        {
            if (stream == null || !stream.CanRead) return default;

            return await JsonSerializer.DeserializeAsync<T>(stream, _options);
        }

        public async Task<byte[]> SerializeAsync<T>(T item, ApiClientSerializationOptions serializationOptions)
        {
            using (var memoryStream = new MemoryStream())
            {
                await JsonSerializer.SerializeAsync(memoryStream, item, _options);
                return memoryStream.ToArray();
            }
        }

        public async Task<string> SerializeToStringAsync<T>(T item, ApiClientSerializationOptions serializationOptions)
        {
            using (var memoryStream = new MemoryStream())
            {
                await JsonSerializer.SerializeAsync(memoryStream, item, _options);
                memoryStream.Position = 0;
                using (var reader = new StreamReader(memoryStream))
                {
                    return await reader.ReadToEndAsync();
                }
            }
        }
    }
}
