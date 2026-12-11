using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{ 

    /// <summary>
    /// Defines the type of countable figure for a repository resource.
    /// The [EnumMember] attribute ensures this is serialized to a lowercase string in JSON.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum FigureType
    {
        [EnumMember(Value = "size")]
        Size,

        [EnumMember(Value = "rows")]
        Rows,

        [EnumMember(Value = "columns")]
        Columns,

        [EnumMember(Value = "charts")]
        Charts,

        [EnumMember(Value = "queries")]
        Queries,

        [EnumMember(Value = "requests")]
        Requests,

        [EnumMember(Value = "views")]
        Views,

        [EnumMember(Value = "transferred")]
        Transferred,

        [EnumMember(Value = "storage")]
        Storage,

        [EnumMember(Value = "tables")]
        Tables,

        [EnumMember(Value = "schemas")]
        Schemas,

        [EnumMember(Value = "databases")]
        Databases,

        [EnumMember(Value = "assets")]
        Assets
    }
}
