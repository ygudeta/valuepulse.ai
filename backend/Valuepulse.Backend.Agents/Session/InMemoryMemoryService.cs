using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using Valuepulse.Backend.Agents.Agents.Dashboard;

namespace Valuepulse.Backend.Agents.Session
{
    public class InMemoryMemoryService : IMemoryService, IDisposable
    {
        // Use ConcurrentDictionary for thread-safety, which is essential for a singleton.
        private readonly ConcurrentDictionary<string, SessionCacheEntry> _cache = new ConcurrentDictionary<string, SessionCacheEntry>();
        private readonly ILogger<InMemoryMemoryService> _logger;
        private readonly Timer _cleanupTimer;

        // Define how old a session can be before it's considered expired.
        private readonly TimeSpan _expirationTime = TimeSpan.FromHours(2);

        // A simple wrapper to store the state along with its last access time.
        private class SessionCacheEntry
        {
            public UserSessionState State { get; set; }
            public DateTime LastAccessedUtc { get; set; }
        }

        public InMemoryMemoryService(ILogger<InMemoryMemoryService> logger)
        {
            _logger = logger;
            // Set up a background timer to run the cleanup task every 5 minutes.
            _cleanupTimer = new Timer(CleanupExpiredSessions, null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
            _logger.LogInformation("In-Memory Session Service initialized with a {Hours} hour expiration policy.", _expirationTime.TotalHours);
        }

        public Task<UserSessionState> GetStateAsync(string sessionId)
        {
            if (_cache.TryGetValue(sessionId, out var entry))
            {
                // IMPORTANT: We update the timestamp on every access, implementing a "sliding expiration".
                entry.LastAccessedUtc = DateTime.UtcNow;
                return Task.FromResult(entry.State);
            }

            return Task.FromResult<UserSessionState>(null);
        }

        public Task SaveStateAsync(string sessionId, UserSessionState state)
        {
            var entry = new SessionCacheEntry
            {
                State = state,
                LastAccessedUtc = DateTime.UtcNow
            };

            // AddOrUpdate is a thread-safe way to insert or replace an item.
            _cache[sessionId] = entry;

            return Task.CompletedTask;
        }

        public Task RemoveStateAsync(string sessionId)
        {
            _cache.TryRemove(sessionId, out _);
            return Task.CompletedTask;
        }

        private void CleanupExpiredSessions(object state)
        {
            var now = DateTime.UtcNow;
            var expiredKeys = _cache
                .Where(pair => (now - pair.Value.LastAccessedUtc) > _expirationTime)
                .Select(pair => pair.Key)
                .ToList();

            if (expiredKeys.Any())
            {
                _logger.LogInformation("Cleaning up {Count} expired sessions.", expiredKeys.Count);
                foreach (var key in expiredKeys)
                {
                    _cache.TryRemove(key, out _);
                }
            }

            var expiredKpiKeys = _kpiCache
              .Where(pair => (now - pair.Value.LastAccessedUtc) > _expirationTime)
              .Select(pair => pair.Key)
              .ToList();

            foreach (var key in expiredKpiKeys)
            {
                _kpiCache.TryRemove(key, out _);
            }
        }

        // 1. Add this alongside your existing _cache dictionary
        private readonly ConcurrentDictionary<string, KpiCacheEntry> _kpiCache = new();

        private class KpiCacheEntry
        {
            public Dictionary<string, CachedKpi> Kpis { get; set; }
            public DateTime LastAccessedUtc { get; set; }
        }

        // 2. Add these methods to interface and implementation
        public Task CacheInitialKpisAsync(string connectionId, IEnumerable<CachedKpi> kpis)
        {
            _kpiCache[connectionId] = new KpiCacheEntry
            {
                // StringComparer.OrdinalIgnoreCase handles slight casing issues
                Kpis = kpis.ToDictionary(k => k.Title, StringComparer.OrdinalIgnoreCase),
                LastAccessedUtc = DateTime.UtcNow
            };
            return Task.CompletedTask;
        }

        public Task<CachedKpi?> GetCachedKpiAsync(string connectionId, string title)
        {
            if (_kpiCache.TryGetValue(connectionId, out var entry))
            {
                entry.LastAccessedUtc = DateTime.UtcNow; // Sliding expiration
                if (entry.Kpis.TryGetValue(title, out var kpi))
                {
                    return Task.FromResult<CachedKpi?>(kpi);
                }
            }
            return Task.FromResult<CachedKpi?>(null);
        }

        
        // Ensure the timer is stopped gracefully when the application shuts down.
        public void Dispose()
        {
            _cleanupTimer?.Dispose();
        }
    }
}
