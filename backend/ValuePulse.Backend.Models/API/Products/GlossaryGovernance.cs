using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Who wrote a product's glossary, its versions and its certification. Once a person has edited or certified the
    /// glossary, the AI no longer overwrites it: a regeneration becomes a suggested update to accept or dismiss.
    /// </summary>
    public class GlossaryGovernance
    {
        [JsonPropertyName("version")] public int Version { get; set; }
        /// <summary>A person saved it (it is theirs now: the AI only suggests).</summary>
        [JsonPropertyName("edited")] public bool Edited { get; set; }
        [JsonPropertyName("updatedAt")] public DateTime? UpdatedAt { get; set; }
        [JsonPropertyName("updatedBy")] public string? UpdatedBy { get; set; }
        /// <summary>ai | person</summary>
        [JsonPropertyName("source")] public string? Source { get; set; }
        [JsonPropertyName("certified")] public GlossarySignOff? Certified { get; set; }
        [JsonPropertyName("request")] public GlossarySignOff? Request { get; set; }
        /// <summary>An AI regeneration held back because a person owns the glossary.</summary>
        [JsonPropertyName("suggestion")] public GlossarySuggestion? Suggestion { get; set; }
        /// <summary>Newest first (capped).</summary>
        [JsonPropertyName("history")] public List<GlossaryEvent> History { get; set; } = new();
    }

    public class GlossarySignOff
    {
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("by")] public string? By { get; set; }
        [JsonPropertyName("byId")] public long? ById { get; set; }
        [JsonPropertyName("at")] public DateTime At { get; set; }
        [JsonPropertyName("note")] public string? Note { get; set; }
        [JsonPropertyName("reviewerId")] public long? ReviewerId { get; set; }
        [JsonPropertyName("reviewer")] public string? Reviewer { get; set; }
        /// <summary>business | technical</summary>
        [JsonPropertyName("reviewerRole")] public string? ReviewerRole { get; set; }
        /// <summary>Certified: the glossary changed since (this version no longer the one signed off).</summary>
        [JsonPropertyName("stale")] public bool? Stale { get; set; }
    }

    public class GlossarySuggestion
    {
        [JsonPropertyName("content")] public string Content { get; set; } = "";
        [JsonPropertyName("at")] public DateTime At { get; set; }
        /// <summary>Why it was generated: product saved, tables changed, regenerate clicked.</summary>
        [JsonPropertyName("reason")] public string? Reason { get; set; }
    }

    public class GlossaryEvent
    {
        /// <summary>generated | edited | suggested | accepted | dismissed | requested | certified | rejected | cancelled | withdrawn</summary>
        [JsonPropertyName("action")] public string Action { get; set; } = "";
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("by")] public string? By { get; set; }
        [JsonPropertyName("at")] public DateTime At { get; set; }
        [JsonPropertyName("note")] public string? Note { get; set; }
    }

    /// <summary>The single rule for writing a glossary: people's versions are kept, the AI suggests.</summary>
    public static class GlossaryRules
    {
        private static void Log(GlossaryGovernance g, string action, string? by, string? note = null)
        {
            g.History.Insert(0, new GlossaryEvent { Action = action, Version = g.Version, By = by, At = DateTime.UtcNow, Note = note });
            if (g.History.Count > 60) g.History = g.History.Take(60).ToList();
        }

        /// <summary>A person saved the glossary: a new version, theirs; a certification on an older version goes stale.</summary>
        public static void PersonSaved(GlossaryGovernance g, string? by)
        {
            g.Version++;
            g.Edited = true;
            g.Source = "person";
            g.UpdatedAt = DateTime.UtcNow;
            g.UpdatedBy = by;
            if (g.Certified != null && g.Certified.Version != g.Version) g.Certified.Stale = true;
            Log(g, "edited", by);
        }

        /// <summary>
        /// The AI produced a glossary. Returns true when it may replace the current one (nobody edited or certified it,
        /// or it is empty); otherwise it is kept as a suggested update.
        /// </summary>
        public static bool AiGenerated(GlossaryGovernance g, string content, bool currentEmpty, string reason)
        {
            // replace only an empty glossary, or one the AI wrote and nobody touched since; a glossary from before this
            // tracking (version 0) may hold people's edits, so it is protected too
            if (currentEmpty || (g.Version > 0 && !g.Edited && g.Certified == null))
            {
                g.Version++;
                g.Source = "ai";
                g.UpdatedAt = DateTime.UtcNow;
                g.UpdatedBy = "AI";
                g.Suggestion = null;
                Log(g, "generated", "AI", reason);
                return true;
            }
            g.Suggestion = new GlossarySuggestion { Content = content, At = DateTime.UtcNow, Reason = reason };
            Log(g, "suggested", "AI", reason);
            return false;
        }

        public static void Event(GlossaryGovernance g, string action, string? by, string? note = null) => Log(g, action, by, note);
    }
}
