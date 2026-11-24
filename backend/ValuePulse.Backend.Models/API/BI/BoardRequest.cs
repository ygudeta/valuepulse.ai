using System.Collections.Generic;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.BI;

/// <summary>
/// NEW: BoardRequest Class
/// This class models the request to create or update a dashboard/board.
/// </summary>
public class BoardRequest
{
    [JsonPropertyName("sessionId")]
    public string SessionId { get; set; }
    /// <summary>
    /// The natural language prompt from the user describing the desired board.
    /// </summary>
    [JsonPropertyName("userPrompt")]
    public string UserPrompt { get; set; }

    /// <summary>
    /// An array of data sources to be used for generating the board.
    /// </summary>
    [JsonPropertyName("sources")]
    public List<SourceRequest> Sources { get; set; }

    /// <summary>
    /// Optional. Widget id + grid patches so session layout matches the UI before generation.
    /// Omit on first run.
    /// </summary>
    [JsonPropertyName("widgetPlacements")]
    public List<WidgetLayoutPatch>? WidgetPlacements { get; set; }

    /// <summary>The board's pages as the client has them (pages added or renamed before saving).</summary>
    [JsonPropertyName("pages")]
    public List<BoardPage>? Pages { get; set; }

    /// <summary>Page the user is looking at: new widgets go there unless the request names another page.</summary>
    [JsonPropertyName("activePage")]
    public string? ActivePage { get; set; }

    /// <summary>The board's filters as the client has them (page scope changed or filters removed in the builder).</summary>
    [JsonPropertyName("filters")]
    public List<object>? Filters { get; set; }

    /// <summary>Dashboards to rebuild (read by POST /bi/reference): a Power BI report, a Tableau workbook, a screenshot or PDF.</summary>
    [JsonPropertyName("references")]
    public List<string>? References { get; set; }
}
 


