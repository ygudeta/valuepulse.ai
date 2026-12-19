namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A named set of business objects in the object explorer. "live" stores the filters only and re-runs them each time;
/// "snapshot" stores the object keys (identity values) at the time it was saved. Never row values: the viewer's own
/// visibility rules decide what a reopened set shows.
/// </summary>
public class ExplorerSavedSetDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProductId { get; set; }
    /// <summary>The ontology entity (object type) id.</summary>
    public string EntityId { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>live | snapshot</summary>
    public string Mode { get; set; } = "live";
    /// <summary>The explorer query (search, property filters, link filters) as JSON.</summary>
    public string QueryJson { get; set; } = "{}";
    /// <summary>Snapshot only: the object keys as a JSON array.</summary>
    public string? KeysJson { get; set; }
    public long CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A saved set shared with one person who can read the product.</summary>
public class ExplorerSavedSetShareDb
{
    public long Id { get; set; }
    public long SavedSetId { get; set; }
    public long UserId { get; set; }
    public long SharedById { get; set; }
    public DateTime SharedAt { get; set; } = DateTime.UtcNow;
}
