using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>A chip edit a thread keeps: the condition it replaced, and the comparison and value that replaced it.</summary>
    public sealed record ThreadChipEdit(string From, string Operator, string Value);

    /// <summary>
    /// What a thread has decided about its answers, kept on the server (never in the browser): which reading it chose for
    /// each ambiguous ranking and which assumption chips it edited. It belongs to one person in one company, is found by
    /// the thread's id (or, before the first answer is saved as a thread, by the chat session's id, and moves to the
    /// thread's id as soon as an answer carries both), and so survives a reload, a remount or reopening the thread.
    /// Kept for a week of no use; after an API restart the thread simply starts with no memory.
    /// </summary>
    public sealed class AnswerThreadMemory
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
        private const int MaxThreads = 20000;
        private const int MaxItems = 50;

        private sealed class Slot
        {
            public readonly object Gate = new();
            public Dictionary<string, string> Choices = new(StringComparer.Ordinal);
            public Dictionary<string, ThreadChipEdit> Edits = new(StringComparer.Ordinal);
            public DateTime TouchedUtc;
        }

        private readonly ConcurrentDictionary<string, Slot> _slots = new(StringComparer.Ordinal);
        private readonly Func<DateTime> _now;

        public static AnswerThreadMemory Shared { get; } = new();
        public AnswerThreadMemory() : this(() => DateTime.UtcNow) { }
        public AnswerThreadMemory(Func<DateTime> now) => _now = now;

        /// <summary>SQL text compared as the same condition however its names are quoted or it is spaced.</summary>
        public static string SameSql(string? sql) => Regex.Replace(Regex.Replace(sql ?? "", "[`\"\\[\\]]", ""), "\\s+", " ").Trim();

        /// <summary>The key an edit is remembered under: the chip's kind and its column (or label), as the browser writes it.</summary>
        public static string EditKey(string kind, string? column, string label) => $"{kind}|{SameSql(string.IsNullOrWhiteSpace(column) ? label : column)}";

        private string? SlotKey(long companyId, long userId, string? threadId, string? sessionId)
        {
            var thread = string.IsNullOrWhiteSpace(threadId) ? null : $"{companyId}/{userId}/t:{threadId}";
            var session = string.IsNullOrWhiteSpace(sessionId) ? null : $"{companyId}/{userId}/s:{sessionId}";
            if (thread == null) return session;
            // the session's memory (from before the thread had an id) becomes the thread's
            if (session != null && !_slots.ContainsKey(thread) && _slots.TryRemove(session, out var early)) _slots.TryAdd(thread, early);
            return thread;
        }

        private Slot? Find(long companyId, long userId, string? threadId, string? sessionId, bool create)
        {
            var key = SlotKey(companyId, userId, threadId, sessionId);
            if (key == null) return null;
            if (_slots.Count >= MaxThreads) Prune();
            Slot? slot;
            if (create) slot = _slots.GetOrAdd(key, _ => new Slot { TouchedUtc = _now() });
            else if (!_slots.TryGetValue(key, out slot)) return null;
            if (_now() - slot.TouchedUtc > Lifetime)
            {
                lock (slot.Gate) { slot.Choices = new(StringComparer.Ordinal); slot.Edits = new(StringComparer.Ordinal); }
                if (!create) return null;
            }
            slot.TouchedUtc = _now();
            return slot;
        }

        public Dictionary<string, string> Choices(long companyId, long userId, string? threadId, string? sessionId)
        {
            var s = Find(companyId, userId, threadId, sessionId, false);
            if (s == null) return new(StringComparer.Ordinal);
            lock (s.Gate) return new Dictionary<string, string>(s.Choices, StringComparer.Ordinal);
        }

        public Dictionary<string, ThreadChipEdit> Edits(long companyId, long userId, string? threadId, string? sessionId)
        {
            var s = Find(companyId, userId, threadId, sessionId, false);
            if (s == null) return new(StringComparer.Ordinal);
            lock (s.Gate) return new Dictionary<string, ThreadChipEdit>(s.Edits, StringComparer.Ordinal);
        }

        public void Choose(long companyId, long userId, string? threadId, string? sessionId, string term, string readingKey)
        {
            if (string.IsNullOrWhiteSpace(term) || string.IsNullOrWhiteSpace(readingKey) || term.Length > 200 || readingKey.Length > 100) return;
            var s = Find(companyId, userId, threadId, sessionId, true);
            if (s == null) return;
            lock (s.Gate) { if (s.Choices.Count < MaxItems || s.Choices.ContainsKey(term)) s.Choices[term] = readingKey; }
        }

        public void Edit(long companyId, long userId, string? threadId, string? sessionId, string key, ThreadChipEdit edit)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 300) return;
            var s = Find(companyId, userId, threadId, sessionId, true);
            if (s == null) return;
            lock (s.Gate) { if (s.Edits.Count < MaxItems || s.Edits.ContainsKey(key)) s.Edits[key] = edit; }
        }

        private void Prune()
        {
            var now = _now();
            foreach (var (k, v) in _slots) if (now - v.TouchedUtc > Lifetime) _slots.TryRemove(k, out _);
            if (_slots.Count < MaxThreads) return;
            foreach (var k in _slots.OrderBy(x => x.Value.TouchedUtc).Take(_slots.Count - MaxThreads / 2).Select(x => x.Key).ToList()) _slots.TryRemove(k, out _);
        }
    }
}
