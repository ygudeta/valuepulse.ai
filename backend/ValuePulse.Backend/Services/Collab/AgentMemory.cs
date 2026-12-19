using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

/// <summary>What an agent has learned. Only lessons a person accepted are ever added.</summary>
public interface IAgentMemory
{
    Task<List<AgentLessonDb>> ListAsync(long companyId, IReadOnlyCollection<long> agentIds, CancellationToken ct);
    Task<AgentLessonDb> AddAsync(long companyId, long agentId, long ceremonyId, string text, long acceptedBy, CancellationToken ct);
    Task RemoveAsync(long companyId, long lessonId, CancellationToken ct);
}

/// <summary>Stored lessons, until agents have a memory of their own.</summary>
public sealed class CeremonyAgentMemory(AppDbContext db) : IAgentMemory
{
    public Task<List<AgentLessonDb>> ListAsync(long companyId, IReadOnlyCollection<long> agentIds, CancellationToken ct) =>
        db.AgentLessons.AsNoTracking().Where(l => l.CompanyId == companyId && l.RemovedAt == null && agentIds.Contains(l.AgentId))
            .OrderBy(l => l.Id).ToListAsync(ct);

    public async Task<AgentLessonDb> AddAsync(long companyId, long agentId, long ceremonyId, string text, long acceptedBy, CancellationToken ct)
    {
        var row = new AgentLessonDb { CompanyId = companyId, AgentId = agentId, CeremonyId = ceremonyId, Text = text, CreatedBy = acceptedBy };
        db.AgentLessons.Add(row);
        await db.SaveChangesAsync(ct);
        return row;
    }

    public async Task RemoveAsync(long companyId, long lessonId, CancellationToken ct)
    {
        var row = await db.AgentLessons.FirstOrDefaultAsync(l => l.Id == lessonId && l.CompanyId == companyId && l.RemovedAt == null, ct)
                  ?? throw new CollabException(404, "Lesson not found.");
        row.RemovedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
