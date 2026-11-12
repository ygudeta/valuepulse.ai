namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a glossary document.
    /// Based on TypeProducts.Glossary.
    /// </summary>
    public class Glossary
    {
        public object Id { get; set; }
        public string Content { get; set; } // MarkdownDocument
        /// <summary>Versions, ownership, certification, a held-back AI suggestion.</summary>
        public GlossaryGovernance? Governance { get; set; }
        /// <summary>Who can be asked to certify it (everyone in the company but the current user).</summary>
        public object? Reviewers { get; set; }
        /// <summary>The current user's id (the dialog tells requester, reviewer and others apart).</summary>
        public long? Me { get; set; }
    }

    public class GlossaryCertifyInput
    {
        /// <summary>request | cancel | certify | reject | withdraw</summary>
        public string? Action { get; set; }
        public string? Note { get; set; }
        public long? ReviewerId { get; set; }
        /// <summary>business | technical</summary>
        public string? ReviewerRole { get; set; }
    }

    public class GlossarySuggestionInput
    {
        /// <summary>accept | dismiss</summary>
        public string? Action { get; set; }
    }




}
