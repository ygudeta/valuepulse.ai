using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Query
{
    /// <summary>
    /// Represents a tabular query result, like the output of a SELECT statement.
    /// Based on TypeData.QueryResultTable in types_02.d.ts.
    /// </summary>
    public class QueryResultTable : QueryResultCompound
    {
        public QueryResultTable()
        {
            Type = "table"; // Sets the type discriminator for this class.
        }

        /// <summary>
        /// A list of column definitions for the result set.
        /// </summary>
        [JsonPropertyName("columns")]
        public List<QueryResultColumn> Columns { get; set; } = new List<QueryResultColumn>();

        /// <summary>
        /// The data rows of the result set. Each inner list represents a single row,
        /// and its values are stored as objects to accommodate different data types (string, number, bool, etc.).
        /// </summary>
        [JsonPropertyName("rows")]
        public List<List<object>> Rows { get; set; } = new List<List<object>>();
    }
}
