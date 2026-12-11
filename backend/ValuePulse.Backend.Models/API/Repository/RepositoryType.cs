using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum RepositoryType
    {
        
        [EnumMember(Value = "datalake")]
        Datalake,

        [EnumMember(Value = "warehouse")]
        Warehouse,

        [EnumMember(Value = "catalog")]
        Catalog,

        [EnumMember(Value = "schema")]
        Schema,

        [EnumMember(Value = "database")]
        Database,

        [EnumMember(Value = "table")]
        Table,

        [EnumMember(Value = "view")]
        View,

        [EnumMember(Value = "procedure")]
        Procedure,

        [EnumMember(Value = "file")]
        File,

        [EnumMember(Value = "folder")]
        Folder,

        [EnumMember(Value = "dashboard")]
        Dashboard,

        [EnumMember(Value = "api")]
        Api,

        [EnumMember(Value = "column")]
        Column,

        [EnumMember(Value = "job")]
        Job
    }
   

public static class RepositoryTypeConverter
    {
        // A thread-safe, lazily-initialized dictionary to cache the mapping.
        // This reflection logic runs only once, the first time it's accessed.
        private static readonly Lazy<Dictionary<string, RepositoryType>> StringToEnumMap =
            new Lazy<Dictionary<string, RepositoryType>>(() =>
            {
                var enumType = typeof(RepositoryType);

                // Get all public static fields (the enum members).
                return enumType.GetFields(BindingFlags.Public | BindingFlags.Static)
                    .ToDictionary(
                        // Key: The value from the [EnumMember] attribute.
                        fieldInfo => fieldInfo.GetCustomAttribute<EnumMemberAttribute>()?.Value ?? fieldInfo.Name,

                        // Value: The actual enum value.
                        fieldInfo => (RepositoryType)fieldInfo.GetValue(null)!,

                        // Use a case-insensitive comparer for robustness.
                        StringComparer.OrdinalIgnoreCase
                    );
            });

        /// <summary>
        /// Converts a string to its corresponding RepositoryType enum value.
        /// The conversion is case-insensitive and uses the [EnumMember(Value="...")] attribute.
        /// </summary>
        /// <param name="value">The string value to convert (e.g., "database", "table").</param>
        /// <returns>The matching RepositoryType enum member.</returns>
        /// <exception cref="ArgumentNullException">Thrown if the input value is null or empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown if the string does not match any RepositoryType.</exception>
        public static RepositoryType ToRepositoryType(this string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                throw new ArgumentNullException(nameof(value), "Input string cannot be null or empty.");
            }

            if (StringToEnumMap.Value.TryGetValue(value, out var enumValue))
            {
                return enumValue;
            }

            // If not found, throw a descriptive exception.
            throw new ArgumentOutOfRangeException(nameof(value), $"'{value}' is not a valid value for the RepositoryType enum.");
        }
    }
}
