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

        /// <summary>Wiki spaces the person can read (owner, member, their role, or company-wide).</summary>
        private async Task<List<EverythingHit>> WikiSpaceHitsAsync(List<string> terms, long companyId, long? userId, CancellationToken ct)
        {
            var user = _http.HttpContext?.User;
            if (userId == null || user == null || !JwtScopeClaims.HasScope(user, "workiq", "workiqAccess")) return new();
            using var scope = _scopes.CreateScope();
            var spaces = await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Wiki.WikiService>()
                .SpacesAsync(companyId, userId.Value, JwtScopeClaims.HasScope(user, "company", "companyUpdate"), ct);
            var hits = new List<EverythingHit>();
            foreach (var sp in spaces)
            {
                var (score, matched) = Score(terms, (sp.Name, 7), (sp.Description, 3));
                if (matched < terms.Count) continue;
                hits.Add(new EverythingHit { Kind = "wikispace", Id = sp.Id.ToString(), Name = sp.Name, Subtitle = "Wiki space", Snippet = Passage(sp.Description, terms), Route = $"/workiq/wiki?space={sp.Id}", Score = score });
            }
            return hits;
        }

        /// <summary>WorkIQ folders the person can open (their own, or shared with them).</summary>
        private async Task<List<EverythingHit>> FolderHitsAsync(List<string> terms, long companyId, long? userId, CancellationToken ct)
        {
            var user = _http.HttpContext?.User;
            if (userId == null || user == null || !JwtScopeClaims.HasScope(user, "workiq", "workiqAccess")) return new();
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var folders = await db.WorkIqFiles.AsNoTracking().Where(f => f.CompanyId == companyId && f.Kind == "folder" && f.TrashedAt == null)
                .Select(f => new { f.Id, f.Name, f.UpdatedDate }).ToListAsync(ct);
            var hits = new List<(Guid Id, EverythingHit Hit)>();
            foreach (var f in folders)
            {
                var (score, matched) = Score(terms, (f.Name, 7));
                if (matched < terms.Count) continue;
                hits.Add((f.Id, new EverythingHit { Kind = "folder", Id = f.Id.ToString(), Name = f.Name, Subtitle = $"Folder · WorkIQ · updated {f.UpdatedDate:MMM d}", Route = $"/workiq?folder={f.Id}", Score = score }));
            }
            if (hits.Count == 0) return new();
            var visible = await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>()
                .VisibleAsync(companyId, userId.Value, hits.Select(h => h.Id), ct);
            return hits.Where(h => visible.Contains(h.Id)).Select(h => h.Hit).ToList();
        }

        /// <summary>Chat messages from conversations the person can read (member, or a public channel), every word in the text.</summary>
        private async Task<List<EverythingHit>> ChatMessageHitsAsync(List<string> terms, long companyId, long? userId, CancellationToken ct)
        {
            if (userId == null) return new();
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var channels = (await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Collab.CollabChatService>()
                .VisibleChannelIdsAsync(companyId, userId.Value, ct)).ToList();
            if (channels.Count == 0) return new();
            var q = db.CollabMessages.AsNoTracking().Where(m => channels.Contains(m.ChannelId) && !m.Deleted);
            foreach (var t in terms)
            {
                var like = "%" + t.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                q = q.Where(m => EF.Functions.ILike(m.Body, like));
            }
            var rows = await q.OrderByDescending(m => m.CreatedAt).Take(20).Select(m => new { m.Id, m.ChannelId, m.ParentId, m.Body, m.UserId, m.CreatedAt }).ToListAsync(ct);
            if (rows.Count == 0) return new();
            var ids = rows.Select(r => r.ChannelId).Distinct().ToList();
            var names = await db.CollabChannels.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Kind == "dm" ? "Direct message" : "#" + c.Name, ct);
            var people = rows.Select(r => r.UserId).Distinct().ToList();
            var who = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
            var hits = new List<EverythingHit>();
            foreach (var r in rows)
            {
                var text = System.Text.RegularExpressions.Regex.Replace(r.Body ?? "", @"<[^>]+>", " ");
                var (score, _) = Score(terms, (text, 3));
                hits.Add(new EverythingHit
                {
                    Kind = "message",
                    Id = r.Id.ToString(),
                    Name = Passage(text, terms, 90) ?? text[..Math.Min(90, text.Length)],
                    Subtitle = $"{who.GetValueOrDefault(r.UserId) ?? "Someone"} in {names.GetValueOrDefault(r.ChannelId)} · {r.CreatedAt:MMM d}",
                    Route = $"/collab/chat?c={r.ChannelId}&m={r.Id}" + (r.ParentId != null ? $"&t={r.ParentId}" : ""),
                    Score = score + (r.CreatedAt > DateTime.UtcNow.AddDays(-30) ? 1 : 0),
                });
            }
            return hits;
        }

        /// <summary>The person's own inbox (subject, sender, recipients, body), at most 2.5 s so a slow mail server never holds search up.</summary>
        private async Task<List<EverythingHit>> MailHitsAsync(List<string> terms, long companyId, long? userId, CancellationToken ct)
        {
            if (userId == null || terms.Count == 0) return new();
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.CollabMailboxes.AsNoTracking().AnyAsync(x => x.CompanyId == companyId && x.UserId == userId, ct)) return new();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(2.5));
            object result;
            try
            {
                // the server matches one phrase; the longest word narrows best, the rest are checked here
                var key = terms.OrderByDescending(t => t.Length).First();
                result = await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Collab.CollabMailService>()
                    .MessagesAsync(companyId, userId.Value, null, key, 0, limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { _logger.LogInformation("Enterprise search: mail took too long, skipped"); return new(); }
            var json = System.Text.Json.JsonSerializer.SerializeToElement(result);
            var hits = new List<EverythingHit>();
            if (!json.TryGetProperty("items", out var items)) return hits;
            foreach (var it in items.EnumerateArray().Take(50))
            {
                string Str(string n) => it.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
                var from = it.TryGetProperty("from", out var f) && f.ValueKind == System.Text.Json.JsonValueKind.Object
                    ? ((f.TryGetProperty("name", out var nm) ? nm.GetString() : null) ?? (f.TryGetProperty("email", out var em) ? em.GetString() : "")) : "";
                var subject = Str("subject");
                var preview = Str("preview");
                var (score, matched) = Score(terms, (subject, 7), (from, 4), (preview, 2));
                if (matched < terms.Count) continue;
                var uid = it.GetProperty("uid").GetUInt32();
                var date = it.TryGetProperty("date", out var d) && d.TryGetDateTime(out var dt) ? dt : DateTime.UtcNow;
                hits.Add(new EverythingHit
                {
                    Kind = "email",
                    Id = uid.ToString(),
                    Name = string.IsNullOrWhiteSpace(subject) ? "(no subject)" : subject,
                    Subtitle = $"Email from {from} · {date:MMM d}",
                    Snippet = Passage(preview, terms),
                    Route = $"/collab/mail?uid={uid}",
                    Score = score,
                });
            }
            return hits.OrderByDescending(h => h.Score).Take(8).ToList();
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
            // invitations go to the CollabIQ mailbox address, so a person is their sign-in email and their mailbox address(es)
            var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var login = await db.Users.AsNoTracking().Where(u => u.Id == me).Select(u => u.Email).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(login)) emails.Add(login);
            foreach (var a in await db.CollabMailboxes.AsNoTracking().Where(x => x.UserId == me && x.CompanyId == companyId).Select(x => x.Address).ToListAsync(ct))
                if (!string.IsNullOrWhiteSpace(a)) emails.Add(a);
            bool Attends(ValuePulse.Backend.Models.DB.CollabMeetingDb m) =>
                m.OrganizerUserId == me || m.Attendees.Any(a => a.Email != null && emails.Contains(a.Email));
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
            var trimmedIds = (await ValuePulse.Backend.API.Services.Collab.CollabTrims.ForAsync(db, recordings.Select(x => x.Id), ct)).Keys.ToHashSet();
            foreach (var r in recordings.Where(r => r.UserId == me || r.Visibility == "company" || (r.MeetingId != null && mine.Contains(r.MeetingId.Value))))
            {
                // the stored summary may hold text from a trimmed-out range: trimmed recordings match on the title only
                var summary = trimmedIds.Contains(r.Id) ? null : r.Summary;
                var (score, matched) = Score(terms, (r.Title, 7), (summary, 2));
                if (matched < terms.Count) continue; // every word: one shared word is about something else
                hits.Add(new EverythingHit
                {
                    Kind = "recording",
                    Id = r.Id.ToString(),
                    Name = r.Title,
                    Subtitle = $"Recording · {r.StartedAt:MMM d, yyyy}",
                    Snippet = Passage(summary, terms),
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
