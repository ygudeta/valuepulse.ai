using System;

namespace ValuePulse.Backend.Models.DB
{
    /// <summary>
    /// A person's connection to an outside app for PulseIQ (Gmail, Google Drive, Google Calendar, Microsoft 365, or a
    /// remote MCP server such as Atlassian, Notion, Linear, GitHub or a custom one). Tokens are stored encrypted.
    /// </summary>
    public class UserConnectorDB
    {
        public long Id { get; set; }
        public long CompanyId { get; set; }
        public long UserId { get; set; }
        /// <summary>catalog key: gmail, google-drive, google-calendar, microsoft-365, atlassian, notion, linear, github, custom</summary>
        public string Provider { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>remote MCP server URL (custom and hosted MCP providers)</summary>
        public string? ServerUrl { get; set; }
        /// <summary>oauth | token | none</summary>
        public string AuthKind { get; set; } = "oauth";
        /// <summary>connected | needs-auth | error</summary>
        public string Status { get; set; } = "needs-auth";
        /// <summary>the account it's connected as (email or login), shown to the person</summary>
        public string? Account { get; set; }
        public string? AccessTokenProtected { get; set; }
        public string? RefreshTokenProtected { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public string? TokenEndpoint { get; set; }
        /// <summary>dynamically registered OAuth client (MCP authorization)</summary>
        public string? ClientId { get; set; }
        public string? ClientSecretProtected { get; set; }
        public string? Scopes { get; set; }
        public string? LastError { get; set; }
        /// <summary>cached tool list (JSON) from the last successful listing</summary>
        public string? ToolsJson { get; set; }
        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
        public DateTime? LastUsedAt { get; set; }
    }
}
