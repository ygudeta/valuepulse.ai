using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Explorer
{
    /// <summary>
    /// Defines the payload for the bulk delete operation.
    /// Corresponds to 'Explorer.Delete["payload"]'.
    /// </summary>
    public class ExplorerDeleteModel
        {
            [JsonPropertyName("queries")]
            public List<string> Queries { get; set; } // List of Query IDs to delete
        } 
}
