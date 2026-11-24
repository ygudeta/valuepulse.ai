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
    public string Entity { get; set; }
}