using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A person's private, autosaved draft of a wiki page: one per page per person. Readers never see it.</summary>
public class WikiPageDraftDb
{
    public long Id { get; set; }
    public long PageId { get; set; }
    public long UserId { get; set; }
    /// <summary>The published version the draft started from (the base of the three-way merge).</summary>
    public int BaseVersion { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    public string ContentHtml { get; set; } = "";
    /// <summary>Page settings being edited (type, category, summary, review date) as JSON; null when untouched.</summary>
    public string? SettingsJson { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>Who has a page open in the editor: a row is refreshed every few seconds and counts only while recent.</summary>
public class WikiPageEditorDb
{
    public long Id { get; set; }
    public long PageId { get; set; }
    public long UserId { get; set; }
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;
}
