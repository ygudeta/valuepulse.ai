using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;

namespace ValuePulse.Backend.API.Services.AiModels;

/// <summary>The signed-in user's company and id for AI calls that don't name them (null outside a web request).</summary>
public sealed class AiCallerContext : IAiCallerContext
{
    private readonly ICurrentUserContext _user;
    public AiCallerContext(ICurrentUserContext user) => _user = user;

    public long? CompanyId { get { try { return _user.CompanyId; } catch { return null; } } }
    public long? UserId { get { try { return _user.UserId; } catch { return null; } } }
}
