using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkTracker;

/// <summary>CollabIQ and WorkIQ decide who sees what; the tracker only asks them.</summary>
public sealed class WorkLinkTargets(AppDbContext db, WorkIqService workIq, CollabChatService chat) : IWorkLinkTargets
{
    public async Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct)
    {
        if (kind == "WorkDocument")
        {
            if (!JwtScopeClaims.HasScope(actor.Principal, "workiq", "workiqAccess")) return null;
            try { return (await workIq.GetAsync(actor.CompanyId, actor.UserId, id, ct)).Name; }
            catch (WorkIqException) { return null; }
        }
        if (kind == "CollabThread")
        {
            if (!JwtScopeClaims.HasScope(actor.Principal, "collabiq", "collabAccess")) return null;
            if (!(await chat.VisibleChannelIdsAsync(actor.CompanyId, actor.UserId, ct)).Contains(id)) return null;
            var name = await db.CollabChannels.AsNoTracking().Where(c => c.Id == id && c.CompanyId == actor.CompanyId).Select(c => c.Name).FirstOrDefaultAsync(ct);
            return string.IsNullOrWhiteSpace(name) ? "Conversation" : name;
        }
        return null;
    }
}
