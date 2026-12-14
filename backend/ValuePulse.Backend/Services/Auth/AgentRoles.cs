namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>
/// AI agents are integrations (service accounts) named "… (AI agent)"; they hold agent roles ("Agent · …"), which are
/// kept apart from people's roles.
/// </summary>
public static class AgentRoles
{
    public const string RolePrefix = "Agent · ";
    public const string NameSuffix = "(AI agent)";

    public static bool IsAiAgent(string? name) => name?.TrimEnd().EndsWith(NameSuffix, StringComparison.OrdinalIgnoreCase) == true;
    public static bool IsAgentRole(string? roleName) => roleName?.TrimStart().StartsWith(RolePrefix, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Why an integration of this name can't hold this role (null = fine).</summary>
    public static string? IntegrationProblem(string? integrationName, string? roleName) => (IsAiAgent(integrationName), IsAgentRole(roleName)) switch
    {
        (true, false) => "AI agents take agent roles only (names starting \"Agent · \").",
        (false, true) => "Agent roles are only for AI agents (integrations named \"… (AI agent)\").",
        _ => null,
    };

    public const string PersonProblem = "Agent roles are only for AI agents. Pick one of the roles for people.";
    public const string AgentProblem = "AI agents take agent roles only. Change an agent's role under Integrations.";
}
