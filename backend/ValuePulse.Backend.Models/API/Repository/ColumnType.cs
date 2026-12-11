using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ColumnType
    {
        // From TypeEnums.FlagsColumns
        Int,
        Varchar,
        Text,
        Date,
        Timestamp,
        Boolean,
        Decimal,
        Float,
        Double,
        Primarykey,
        Foreignkey
    }

    /// <summary>The one mapping from a platform's data type name to the UI column type (used everywhere).</summary>
    public static class ColumnTypes
    {
        // Databricks/Spark/BigQuery names (LONG, SHORT, BYTE, FLOAT64, DOUBLE PRECISION, DECIMAL(10,2) …) are numbers, not text
        public static ColumnType FromDataType(string? dataType) => (dataType ?? "").ToLowerInvariant().Trim() switch
        {
            var s when s.Contains("int") || s is "long" or "short" or "byte" => ColumnType.Int,
            var s when s.StartsWith("decimal") || s.StartsWith("numeric") || s.StartsWith("number") || s == "money" => ColumnType.Decimal,
            var s when s.StartsWith("double") || s == "float64" => ColumnType.Double,
            var s when s.StartsWith("float") || s == "real" => ColumnType.Float,
            var s when s.Contains("timestamp") || s.StartsWith("datetime") => ColumnType.Timestamp,
            "date" => ColumnType.Date,
            "boolean" or "bool" => ColumnType.Boolean,
            _ => ColumnType.Varchar
        };
    }
}
