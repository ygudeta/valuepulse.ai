namespace ValuePulse.Backend.API.Configuration;

/// <summary>First-run provisioning for per-user and per-role resource grants.</summary>
public sealed class ResourceGrantBootstrapOptions
{
    public const string SectionName = "Governance:Bootstrap";

    /// <summary>
    /// When true, <c>ResourceGrantService</c> skips the usual owner/JWT checks for
    /// <c>user_delegate</c> and <c>role_delegate</c> grant CRUD. Use only in controlled environments (e.g. local first-run).
    /// </summary>
    public bool SkipRoleUserGrantManageAuthorization { get; set; }
}
