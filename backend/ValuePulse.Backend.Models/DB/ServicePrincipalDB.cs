namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// An integration (connected app, CI job, MCP client): a company account of kind "service" (its UserDB row holds the
/// company, role and status, so roles, grants and audit apply as to a person) plus a public client id.
/// </summary>
public class ServicePrincipalDB
{
    /// <summary>The UserDB row of kind "service".</summary>
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    /// <summary>Public identifier used at /oauth/token (client_id).</summary>
    public string ClientId { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>The person responsible for it.</summary>
    public long? OwnerUserId { get; set; }
    /// <summary>A second person who watches what it asks for (sees its approval requests).</summary>
    public long? SupervisorUserId { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>A client secret of a service principal: only its SHA-256 is kept; the value is shown once.</summary>
public class ServicePrincipalSecretDB
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    public string Label { get; set; } = "";
    public string Hash { get; set; } = "";
    /// <summary>Last characters, to recognise it in the list.</summary>
    public string Hint { get; set; } = "";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
