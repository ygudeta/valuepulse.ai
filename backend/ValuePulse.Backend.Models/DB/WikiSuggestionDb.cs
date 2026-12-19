using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A proposed edit of a wiki page, made by someone who may only read it (or by an editor who prefers to suggest).
/// The page is never touched until an editor accepts a change. Visible only to the suggester and the space's editors and owners.
/// </summary>
public class WikiSuggestionDb
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long PageId { get; set; }
    public long SuggesterId { get; set; }
    /// <summary>The published version the suggestion was made on.</summary>
    public int BaseVersion { get; set; }
    /// <summary>The whole proposed page (kept for the record; each change is applied on its own).</summary>
    public string ProposedHtml { get; set; } = "";
    [MaxLength(500)] public string? Note { get; set; }
    /// <summary>An AI agent made it: labelled for the editor, and (like every suggestion) it needs a human editor to accept.</summary>
    public bool AiDrafted { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    /// <summary>Set when every change has been decided.</summary>
    public DateTime? ClosedDate { get; set; }
}

/// <summary>One change inside a suggestion (a changed, added or removed block, list item or table row).</summary>
public class WikiSuggestionChangeDb
{
    public long Id { get; set; }
    public Guid SuggestionId { get; set; }
    /// <summary>Position in the suggestion (0, 1, 2 ...).</summary>
    public int Index { get; set; }
    /// <summary>added | removed | changed</summary>
    [MaxLength(12)] public string Kind { get; set; } = "changed";
    /// <summary>heading | paragraph | list item | table row | data block | quote | code | other: the words shown to the reader.</summary>
    [MaxLength(24)] public string Label { get; set; } = "";
    /// <summary>The block as it was when the suggestion was made (empty for an addition).</summary>
    public string OriginalHtml { get; set; } = "";
    /// <summary>The block as proposed (empty for a removal).</summary>
    public string ProposedHtml { get; set; } = "";
    /// <summary>Neighbouring blocks (as JSON), used to place an addition on a page that has moved on.</summary>
    public string? AnchorsJson { get; set; }
    /// <summary>open | accepted | rejected | needs-review</summary>
    [MaxLength(16)] public string Status { get; set; } = "open";
    [MaxLength(300)] public string? Reason { get; set; }
    public long? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    /// <summary>The page version an accepted change created.</summary>
    public int? ResultVersion { get; set; }
    /// <summary>What the editor chose for a Verified page when accepting: keep | recheck.</summary>
    [MaxLength(8)] public string? VerifiedChoice { get; set; }
}
