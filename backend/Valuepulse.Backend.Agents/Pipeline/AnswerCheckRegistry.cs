using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>An answer whose number may be checked: the SQL the server ran for it, and whom and what it belongs to.</summary>
    public sealed class AnswerCheckEntry
    {
        public string Sql { get; init; } = "";
        public long CompanyId { get; init; }
        public long UserId { get; init; }
        public long ProductId { get; init; }
        public long ConnectionId { get; init; }
        public string? Platform { get; init; }
        /// <summary>The saved thread and the chat session the answer belongs to (either may be unknown): where the thread's choices and edits are kept.</summary>
        public string? ThreadId { get; init; }
        public string? SessionId { get; init; }
        public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
        /// <summary>Results already computed for this answer (by the thread's choices), so showing it again costs nothing.</summary>
        public ConcurrentDictionary<string, object> Results { get; } = new();
    }

    /// <summary>
    /// The SQL of each answer PulseIQ showed, kept on the server under a random id. The browser only ever names an answer
    /// by that id: it never sends SQL to run. An id is usable only by the person (and company) the answer was made for.
    /// Entries live a working day; the oldest are dropped when there are too many. After a restart an id is unknown and
    /// the answer simply shows no check.
    /// </summary>
    public sealed class AnswerCheckRegistry
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
        private const int MaxEntries = 20000;
        private readonly ConcurrentDictionary<string, AnswerCheckEntry> _entries = new(StringComparer.Ordinal);
        private readonly Func<DateTime> _now;

        /// <summary>The app's one registry (answers are made and checked in the same API process).</summary>
        public static AnswerCheckRegistry Shared { get; } = new();

        public AnswerCheckRegistry() : this(() => DateTime.UtcNow) { }
        public AnswerCheckRegistry(Func<DateTime> now) => _now = now;

        public string Register(AnswerCheckEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.Sql)) throw new ArgumentException("An answer without SQL can't be checked.", nameof(entry));
            if (_entries.Count >= MaxEntries) Prune();
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            _entries[id] = new AnswerCheckEntry
            {
                Sql = entry.Sql, CompanyId = entry.CompanyId, UserId = entry.UserId, ProductId = entry.ProductId,
                ConnectionId = entry.ConnectionId, Platform = entry.Platform, ThreadId = entry.ThreadId, SessionId = entry.SessionId, CreatedUtc = _now(),
            };
            return id;
        }

        /// <summary>The answer, only for the person and company it was made for, and only while it is fresh; otherwise null.</summary>
        public AnswerCheckEntry? Get(string? id, long companyId, long? userId)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || userId == null || !_entries.TryGetValue(id, out var e)) return null;
            if (_now() - e.CreatedUtc > Lifetime) { _entries.TryRemove(id, out _); return null; }
            return e.CompanyId == companyId && e.UserId == userId.Value ? e : null;
        }

        private void Prune()
        {
            var now = _now();
            foreach (var (k, v) in _entries)
                if (now - v.CreatedUtc > Lifetime) _entries.TryRemove(k, out _);
            if (_entries.Count < MaxEntries) return;
            foreach (var k in _entries.OrderBy(x => x.Value.CreatedUtc).Take(_entries.Count - MaxEntries / 2).Select(x => x.Key).ToList())
                _entries.TryRemove(k, out _);
        }
    }
}
