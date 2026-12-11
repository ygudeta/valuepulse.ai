using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;
namespace ValuePulse.Backend.Models.API.BI
{
    // Board classes
    public class BoardLight : Common
    {
        [JsonPropertyName("status")]
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public FlagsEntityStatus Status { get; set; }

        [JsonPropertyName("created")]
        public DateTime Created { get; set; }

        [JsonPropertyName("owner")]
        public UserLight? Owner { get; set; }

        [JsonPropertyName("images")]
        public BoardImagesDto? Images { get; set; }

        /// <summary>The data was refreshed (or the board edited) after the picture was taken: it isn't shown until a new
        /// capture (stored with the board; cleared by PUT /bi/{id}/thumbnail).</summary>
        [JsonPropertyName("imagesStale")]
        public bool? ImagesStale { get; set; }

        /// <summary>What the card shows for this viewer: "picture" (images sent) or "sketch" (images omitted) (list only).</summary>
        [JsonPropertyName("thumbnail")]
        public string? Thumbnail { get; set; }

        /// <summary>The board's data may appear in a picture (no restricted / PII sources, same data for everyone) (list only).</summary>
        [JsonPropertyName("pictureSafe")]
        public bool? PictureSafe { get; set; }

        /// <summary>Why not picture-safe: "restricted" or "unknown" (list only).</summary>
        [JsonPropertyName("pictureWhy")]
        public string? PictureWhy { get; set; }

        [JsonPropertyName("counts")]
        public BoardCountsDto? Counts { get; set; }

        [JsonPropertyName("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();

        [JsonPropertyName("palette")]
        public string? Palette { get; set; }

        /// <summary>Tab names, in order (list only; the full board has its pages).</summary>
        [JsonPropertyName("tabs")]
        public List<string>? Tabs { get; set; }

        /// <summary>The board's first headline number, live (list only).</summary>
        [JsonPropertyName("headline")]
        public BoardHeadline? Headline { get; set; }

        /// <summary>The analyst's data warnings: how many and the first one (list only).</summary>
        [JsonPropertyName("warnings")]
        public List<string>? Warnings { get; set; }

        /// <summary>Data products behind the board, by name (list only).</summary>
        [JsonPropertyName("products")]
        public List<string>? Products { get; set; }

        /// <summary>Last refresh, or creation (list only).</summary>
        [JsonPropertyName("updated")]
        public DateTime? UpdatedAt { get; set; }

        /// <summary>When the current user last opened it (list only).</summary>
        [JsonPropertyName("viewed")]
        public DateTime? Viewed { get; set; }

        /// <summary>The current user starred it (list only).</summary>
        [JsonPropertyName("favorite")]
        public bool? Favorite { get; set; }

        /// <summary>Signed off as the governed version (stored with the board).</summary>
        [JsonPropertyName("certified")]
        public BoardCertification? Certified { get; set; }

        /// <summary>Someone asked for this board to be certified (stored with the board).</summary>
        [JsonPropertyName("certRequest")]
        public BoardCertification? CertRequest { get; set; }

        /// <summary>Requests, certifications, withdrawals and rejections, newest first (stored with the board).</summary>
        [JsonPropertyName("certHistory")]
        public List<BoardCertEvent>? CertHistory { get; set; }

        /// <summary>Who the board is for (CEO / Executive, Revenue, Operations…), read from its name and tabs (list only).</summary>
        [JsonPropertyName("audiences")]
        public List<string>? Audiences { get; set; }

        /// <summary>Each tab's headline numbers, for the card's hover preview (list only).</summary>
        [JsonPropertyName("preview")]
        public List<BoardPreviewTab>? Preview { get; set; }

        /// <summary>The first tab's widgets as type + grid cell: the card draws a live miniature of the layout.</summary>
        [JsonPropertyName("outline")]
        public List<BoardOutlineItem>? Outline { get; set; }
    }

    public class BoardHeadline
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("value")] public double? Value { get; set; }
        [JsonPropertyName("format")] public string? Format { get; set; }
        /// <summary>Change vs the previous period, as a fraction (0.021 = +2.1%).</summary>
        [JsonPropertyName("change")] public double? Change { get; set; }
        [JsonPropertyName("days")] public int? Days { get; set; }
        /// <summary>higher | lower: which direction is good.</summary>
        [JsonPropertyName("better")] public string? Better { get; set; }
    }

    public class BoardCertification
    {
        [JsonPropertyName("by")] public string? By { get; set; }
        [JsonPropertyName("byId")] public long? ById { get; set; }
        [JsonPropertyName("at")] public DateTime At { get; set; }
        /// <summary>Why: what was checked, or what the request is for.</summary>
        [JsonPropertyName("note")] public string? Note { get; set; }
        /// <summary>The board was edited after it was certified: the sign-off may no longer hold.</summary>
        [JsonPropertyName("stale")] public bool? Stale { get; set; }
        [JsonPropertyName("editedAt")] public DateTime? EditedAt { get; set; }
        /// <summary>Request: the person asked to certify (only they can certify or reject it).</summary>
        [JsonPropertyName("reviewerId")] public long? ReviewerId { get; set; }
        [JsonPropertyName("reviewer")] public string? Reviewer { get; set; }
        /// <summary>business | technical: what kind of review was asked for.</summary>
        [JsonPropertyName("reviewerRole")] public string? ReviewerRole { get; set; }
        /// <summary>The trust checks as they stood at sign-off (what was checked, with evidence).</summary>
        [JsonPropertyName("checks")] public List<TrustCheck>? Checks { get; set; }
        /// <summary>What the certifier confirmed by hand (totals reconciled, filters right).</summary>
        [JsonPropertyName("attested")] public List<string>? Attested { get; set; }
    }

    /// <summary>One trust check: automated (sources, definitions, freshness, warnings, production, data) or attested.</summary>
    public class TrustCheck
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("label")] public string Label { get; set; } = "";
        /// <summary>pass | warn | fail</summary>
        [JsonPropertyName("status")] public string Status { get; set; } = "pass";
        [JsonPropertyName("detail")] public string? Detail { get; set; }
    }

    public class BoardCertEvent
    {
        /// <summary>requested | certified | withdrawn | rejected | cancelled | edited</summary>
        [JsonPropertyName("action")] public string Action { get; set; } = "";
        [JsonPropertyName("by")] public string? By { get; set; }
        [JsonPropertyName("byId")] public long? ById { get; set; }
        [JsonPropertyName("at")] public DateTime At { get; set; }
        [JsonPropertyName("note")] public string? Note { get; set; }
    }

    public class BoardPreviewTab
    {
        [JsonPropertyName("tab")] public string Tab { get; set; } = "";
        [JsonPropertyName("widgets")] public int Widgets { get; set; }
        [JsonPropertyName("numbers")] public List<BoardHeadline> Numbers { get; set; } = new();
    }

    public class BoardOutlineItem
    {
        [JsonPropertyName("t")] public string T { get; set; } = "";
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("w")] public int W { get; set; }
        [JsonPropertyName("h")] public int H { get; set; }
    }

    public class BoardCountsDto
    {
        [JsonPropertyName("widgets")]
        public int Widgets { get; set; }
    }
}


