using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>A thread's PulseIQ memory (readings chosen, chips edited) in the database, one row per person and thread.</summary>
    public sealed class EfAnswerThreadMemoryStore : IAnswerThreadMemoryStore
    {
        private readonly AppDbContext _db;
        public EfAnswerThreadMemoryStore(AppDbContext db) => _db = db;

        public async Task<ThreadMemoryRecord?> LoadAsync(long companyId, long userId, string key, CancellationToken ct)
        {
            var row = await _db.AnswerThreadMemories.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == companyId && r.UserId == userId && r.ThreadKey == key, ct);
            if (row == null) return null;
            try
            {
                return new ThreadMemoryRecord(
                    JsonSerializer.Deserialize<Dictionary<string, string>>(row.ChoicesJson) ?? new(),
                    JsonSerializer.Deserialize<Dictionary<string, ThreadChipEdit>>(row.EditsJson) ?? new(),
                    DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc));
            }
            catch (JsonException) { return null; }
        }

        public async Task SaveAsync(long companyId, long userId, string key, ThreadMemoryRecord record, CancellationToken ct)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var row = await _db.AnswerThreadMemories.FirstOrDefaultAsync(r => r.CompanyId == companyId && r.UserId == userId && r.ThreadKey == key, ct);
                if (row == null)
                {
                    row = new AnswerThreadMemoryDb { CompanyId = companyId, UserId = userId, ThreadKey = key };
                    _db.AnswerThreadMemories.Add(row);
                }
                row.ChoicesJson = JsonSerializer.Serialize(record.Choices);
                row.EditsJson = JsonSerializer.Serialize(record.Edits);
                row.UpdatedAt = record.UpdatedUtc;
                try { await _db.SaveChangesAsync(ct); return; }
                catch (DbUpdateException) when (attempt == 0)
                {
                    // another request created the same row first: update that one instead
                    _db.Entry(row).State = EntityState.Detached;
                }
            }
        }

        public async Task DeleteAsync(long companyId, long userId, string key, CancellationToken ct) =>
            await _db.AnswerThreadMemories.Where(r => r.CompanyId == companyId && r.UserId == userId && r.ThreadKey == key).ExecuteDeleteAsync(ct);
    }
}
