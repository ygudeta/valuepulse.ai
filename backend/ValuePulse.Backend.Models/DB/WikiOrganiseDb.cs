using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Models.DB;

/// <summary>A page pinned to the top of its space's home (at most 10 per space), chosen by an owner or editor.</summary>
public class WikiPagePinDb
{
    public long Id { get; set; }
    public long SpaceId { get; set; }
    public long PageId { get; set; }
    public int Order { get; set; }
    public long PinnedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}

/// <summary>A space's own page template: the page's title, structure and content without comments, verification, attachments or data results.</summary>
public class WikiSpaceTemplateDb
{
    public long Id { get; set; }
    public long SpaceId { get; set; }
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    public string Html { get; set; } = "";
    public long CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}
