using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// One transformation-project manifest imported onto a connection's catalog (the same project name on the same connection
/// is one import: uploading again updates it in place). Everything the import adds is kept in <see cref="ProjectImportItemDb"/>
/// so it can be marked with its origin and removed cleanly; no existing field of the catalog is changed to store it.
/// </summary>
public class ProjectImportDb
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ConnectionId { get; set; }
    /// <summary>The project's name from the manifest.</summary>
    [MaxLength(200)] public string Name { get; set; } = "";
    public long CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public bool HasRunResults { get; set; }
    public int Matched { get; set; }
    public int Unmatched { get; set; }
    public int Stale { get; set; }
    /// <summary>JSON list of { name, reason } for every model that matched no catalog table.</summary>
    public string UnmatchedJson { get; set; } = "[]";
}

/// <summary>
/// One thing an import put on a catalog table: description | column | tag | lineage | test. A description row remembers the
/// text the import wrote (<see cref="AppliedText"/>), so a later different text is known to be a person's and is kept.
/// </summary>
public class ProjectImportItemDb
{
    public long Id { get; set; }
    public long ImportId { get; set; }
    [MaxLength(200)] public string TableKey { get; set; } = "";
    /// <summary>Key of the column for a column description; empty otherwise.</summary>
    [MaxLength(200)] public string ColumnKey { get; set; } = "";
    [MaxLength(12)] public string Kind { get; set; } = "";
    /// <summary>Model name, column name, tag, upstream table or test name.</summary>
    [MaxLength(300)] public string Name { get; set; } = "";
    /// <summary>Description text, upstream table key, or a test's status (passed | failed | warning | unknown).</summary>
    public string Value { get; set; } = "";
    /// <summary>The description text the import itself wrote into the catalog.</summary>
    public string? AppliedText { get; set; }
    /// <summary>True when the table's model is no longer in the project.</summary>
    public bool Stale { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
