using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// The rest of ValuePulse in enterprise search: connections, people, DecisionIQ scenarios and CollabIQ (meetings,
    /// recordings, chat channels). Each source applies the same rule as its own page, so search never shows something its
    /// page would hide: connections need connection read, scenarios their product's ontology read, meetings the organiser
    /// or an attendee, recordings the owner / company visibility / an attendee, channels public or membership.
    /// </summary>
    public partial class InternalSearchService
    {
        private async Task<List<EverythingHit>> ConnectionHitsAsync(List<string> terms, long companyId, CancellationToken ct)
        {
            var user = _http.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return new();
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.Connections.AsNoTracking().Where(c => c.CompanyId == companyId && c.Status != "deleted")
                .Select(c => new { c.Id, c.Name, c.Type, c.Note, c.PlatformName }).ToListAsync(ct);
            var hits = new List<EverythingHit>();
            foreach (var c in rows)
            {
                var (score, matched) = Score(terms, (c.Name, 7), (c.PlatformName, 4), (c.Type, 4), (c.Note, 2));
                if (matched < terms.Count) continue; // every word: one shared word is about something else
                hits.Add(new EverythingHit
                {
                    Kind = "connection",
                    Id = c.Id.ToString(),
                    Name = c.Name,
                    Subtitle = $"Connection · {c.PlatformName ?? c.Type}",
                    Snippet = Passage(c.Note, terms),
                    Open = "connection",
                    Route = "/connections",
                    Score = score,
                });
            }
            if (hits.Count == 0) return hits;
            using var quiet = AccessEventLog.Quiet();
            var evaluator = scope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>();
            var r = await evaluator.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Connection, hits.Select(h => h.Id).ToList(), new[] { "connectionDetailsRead" }, user, ct);
            return hits.Where(h => r.TryGetValue(h.Id, out var f) && f.TryGetValue("connectionDetailsRead", out var ok) && ok).ToList();
        }

        private async Task<List<EverythingHit>> PeopleHitsAsync(List<string> terms, long companyId, CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Status != "deleted" && u.Status != "removed")
                .Select(u => new { u.Id, u.Name, u.Email }).ToListAsync(ct);
            var hits = new List<EverythingHit>();
            foreach (var u in rows)
            {
                var local = (u.Email ?? "").Split('@')[0];
                var (score, matched) = Score(terms, (u.Name, 7), (local, 5));
                if (matched == 0) continue;
                hits.Add(new EverythingHit
                {
                    Kind = "person",
                    Id = u.Id.ToString(),
                    Name = string.IsNullOrWhiteSpace(u.Name) ? u.Email ?? "Person" : u.Name,
                    Subtitle = u.Email,
                    Open = "person",
                    Route = $"/collab/chat?with={u.Id}",
                    Score = score,
                });
            }
            return hits;
        }

        private async Task<List<EverythingHit>> ScenarioHitsAsync(List<string> terms, long companyId, CancellationToken ct)
        {
            var user = _http.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return new();
            var docs = await _graph.QueryAsync<ScenarioRow>(
                "FOR s IN DecisionScenario FILTER s.companyId == @co RETURN { key: s._key, productId: s.productId, name: s.name, description: s.description, template: s.template }",
                new Dictionary<string, object> { { "co", companyId } });
            var hits = new List<EverythingHit>();
            foreach (var s in docs)
            {
                var (score, matched) = Score(terms, (s.Name, 7), (s.Description, 3), (s.Template?.Replace('_', ' '), 2));
                if (matched < terms.Count) continue; // every word: one shared word is about something else
                hits.Add(new EverythingHit
                {
                    Kind = "scenario",
                    Id = s.Key ?? "",
                    Name = s.Name ?? "Scenario",
                    Subtitle = "DecisionIQ scenario",
                    Snippet = Passage(s.Description, terms),
                    Route = $"/decisioniq/{s.ProductId}/{s.Key}",
                    Score = score,
                    Doc = new UniversalSearchDocument { Type = "Scenario", Id = s.ProductId ?? "" },
                });
            }
            if (hits.Count == 0) return hits;
            using var quiet = AccessEventLog.Quiet();
            using var scope = _scopes.CreateScope();
            var evaluator = scope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>();
            var ids = hits.Select(h => h.Doc.Id).Distinct().ToList();
            var r = await evaluator.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, ids, new[] { "productOntologyRead" }, user, ct);
            return hits.Where(h => r.TryGetValue(h.Doc.Id, out var f) && f.TryGetValue("productOntologyRead", out var ok) && ok).ToList();
        }

        private sealed class ScenarioRow
        {
            public string? Key { get; set; }
            public string? ProductId { get; set; }
            public string? Name { get; set; }
            public string? Description { get; set; }
            public string? Template { get; set; }
        }

        private async Task<List<EverythingHit>> CollabHitsAsync(List<string> terms, long companyId, long? userId, CancellationToken ct)
        {
            if (userId == null) return new();
            var me = userId.Value;
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var email = (await db.Users.AsNoTracking().Where(u => u.Id == me).Select(u => u.Email).FirstOrDefaultAsync(ct) ?? "").ToLowerInvariant();
            bool Attends(ValuePulse.Backend.Models.DB.CollabMeetingDb m) =>
                m.OrganizerUserId == me || m.Attendees.Any(a => string.Equals(a.Email, email, StringComparison.OrdinalIgnoreCase));
            var hits = new List<EverythingHit>();

            // meetings I organise or attend (one hit per series: the next or latest occurrence)
            var meetings = (await db.CollabMeetings.AsNoTracking().Where(m => m.CompanyId == companyId && m.Status != "cancelled")
                .OrderByDescending(m => m.StartsAt).Take(2000).ToListAsync(ct)).Where(Attends).ToList();
            foreach (var g in meetings.GroupBy(m => m.SeriesId?.ToString() ?? m.Id.ToString()))
            {
                var now = DateTime.UtcNow;
                var m = g.Where(x => x.StartsAt >= now).OrderBy(x => x.StartsAt).FirstOrDefault() ?? g.OrderByDescending(x => x.StartsAt).First();
                var (score, matched) = Score(terms, (m.Title, 7), (m.Agenda, 2));
                if (matched < terms.Count) continue; // every word: one shared word is about something else
                hits.Add(new EverythingHit
                {
                    Kind = "meeting",
                    Id = m.Id.ToString(),
                    Name = m.Title,
                    Subtitle = $"Meeting · {m.StartsAt:MMM d, HH:mm} UTC" + (g.Count() > 1 ? " · repeats" : ""),
                    Snippet = Passage(m.Agenda, terms),
                    Route = $"/collab/calendar?event={m.Id}",
                    Score = score,
                });
            }

            // recordings: mine, shared with the company, or of a meeting I was in
            var mine = meetings.Select(m => m.Id).ToHashSet();
            var recordings = await db.CollabRecordings.AsNoTracking().Where(r => r.CompanyId == companyId)
                .OrderByDescending(r => r.StartedAt).Take(1000)
                .Select(r => new { r.Id, r.Title, r.Summary, r.UserId, r.Visibility, r.MeetingId, r.StartedAt }).ToListAsync(ct);
            foreach (var r in recordings.Where(r => r.UserId == me || r.Visibility == "company" || (r.MeetingId != null && mine.Contains(r.MeetingId.Value))))
            {
                var (score, matched) = Score(terms, (r.Title, 7), (r.Summary, 2));
                if (matched < terms.Count) continue; // every word: one shared word is about something else
                hits.Add(new EverythingHit
                {
                    Kind = "recording",
                    Id = r.Id.ToString(),
                    Name = r.Title,
                    Subtitle = $"Recording · {r.StartedAt:MMM d, yyyy}",
                    Snippet = Passage(r.Summary, terms),
                    Route = $"/collab/recordings?r={r.Id}",
                    Score = score,
                });
            }

            // channels: public ones, and private ones I'm in (direct messages aren't searched by name)
            var memberOf = await db.CollabChannelMembers.AsNoTracking().Where(x => x.UserId == me).Select(x => x.ChannelId).ToListAsync(ct);
            var channels = await db.CollabChannels.AsNoTracking()
                .Where(c => c.CompanyId == companyId && c.Kind == "channel" && (!c.Private || memberOf.Contains(c.Id)))
                .Select(c => new { c.Id, c.Name, c.Topic, c.Private }).ToListAsync(ct);
            foreach (var c in channels)
            {
                var (score, matched) = Score(terms, (c.Name + " " + c.Name?.Replace('-', ' ').Replace('_', ' '), 7), (c.Topic, 3));
                if (matched < terms.Count) continue; // every word: one shared word is about something else
                hits.Add(new EverythingHit
                {
                    Kind = "channel",
                    Id = c.Id.ToString(),
                    Name = "#" + c.Name,
                    Subtitle = c.Private ? "Private channel" : "Channel",
                    Snippet = Passage(c.Topic, terms),
                    Route = $"/collab/chat?c={c.Id}",
                    Score = score,
                });
            }
            return hits;
        }
    }
}
