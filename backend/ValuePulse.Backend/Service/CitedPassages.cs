using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Service
{
    public enum CitedIntent { None, Decision, Actions, Missed }

    /// <summary>One readable stretch of a source the asker may open, with the place a citation opens.</summary>
    /// <param name="Kind">recording | message | wiki | file | mail</param>
    /// <param name="Place">the human place: "at 4:12", "message of Dec 18", "section Launch", "slide 3"</param>
    public sealed record Passage(int N, string Kind, string Title, string Place, string? Who, string Text, string Href, string? SourceId, int? Second, long? MessageId, string? MeetingKey);

    public sealed class PassageSet
    {
        public List<Passage> Items { get; } = new();
        /// <summary>some source matched but the asker may not open it (never counted or named)</summary>
        public bool Dropped { get; set; }
        /// <summary>readable meetings (id → title) whose only readable material is their chat: no transcript exists</summary>
        public Dictionary<string, string> ChatOnly { get; } = new();
    }

    /// <summary>
    /// Passages of what was said or decided, read at question time from the sources the asker may open: recording
    /// transcripts (with the second), chat messages (with the message id), wiki pages (with the nearest heading), file
    /// text (with the slide or page) and the asker's own mail. Each source applies its own page's rule through the same
    /// methods; a source that fails the rule is dropped here, before any text can reach the model.
    /// </summary>
    public sealed class CitedPassages
    {
        public const int MaxPassages = 30, MaxChars = 500;
        private readonly AppDbContext _db;
        private readonly CollabRecordingService _recordings;
        private readonly CollabChatService _chat;
        private readonly ValuePulse.Backend.API.Services.Wiki.WikiService? _wiki;
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public CitedPassages(AppDbContext db, CollabRecordingService recordings, CollabChatService chat, ValuePulse.Backend.API.Services.Wiki.WikiService? wiki)
        {
            _db = db; _recordings = recordings; _chat = chat; _wiki = wiki;
        }

        // ------------------------------------------------------------------ the question

        private static readonly Regex MissedRx = new(@"\b(missed|catch me up|catch up|what happened in|what.s new in|summari[sz]e .*\b(channel|thread|conversation))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ActionsRx = new(@"\b(action items?|to-?dos?|follow-?ups?|my tasks|assigned to me|next steps|what do i (need|have) to do)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DecisionRx = new(@"\b(decid\w*|decisions?|agreed|who owns|who is responsible|who.s responsible|owner of)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex IntentWords = new(
            @"\b(decid\w*|decisions?|agreed?|owns?|owner|responsible|action|items?|to-?dos?|follow-?ups?|tasks?|next|steps?|missed|catch|summari[sz]e|happened|new|this|last|week|today|yesterday|month|made|make|did|my|channel|thread|conversation|meeting|meetings|chat|mail|email|wiki|who|what|are|from|about|need|have|assigned)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Cue = new(
            @"\b(action|to-?do|will|shall|needs? to|must|should|decid\w*|agree\w*|approved|owner|owns|deadline|due|follow-?up|next step|by (mon|tue|wed|thu|fri|sat|sun)\w*|by \d)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Questions about what was decided, who owes what, or what was missed; anything else keeps the usual search answer.</summary>
        public static CitedIntent Detect(string? question)
        {
            var q = question ?? "";
            if (MissedRx.IsMatch(q)) return CitedIntent.Missed;
            if (ActionsRx.IsMatch(q)) return CitedIntent.Actions;
            if (DecisionRx.IsMatch(q)) return CitedIntent.Decision;
            return CitedIntent.None;
        }

        /// <summary>
        /// Whether PulseIQ's plan should be replaced by the cited answer: the question is about decisions, action items or
        /// missed news, and the supervisor sent it only to connected apps or a general answer (which cannot read this
        /// company's meetings, chat, mail, wiki or files). The web ("what did the Fed decide") and company search or a
        /// data product keep their plan.
        /// </summary>
        public static bool TakesCitedAnswer(string? question, IReadOnlyCollection<string> targets) =>
            Detect(question) != CitedIntent.None && targets.Count > 0
            && targets.All(t => t is ValuePulse.Backend.API.Hubs.PulseSupervisor.Connectors or ValuePulse.Backend.API.Hubs.PulseSupervisor.General);

        /// <summary>The topic words of the question, without the words that only say what kind of answer is wanted.</summary>
        public static List<string> Topic(string? question) =>
            InternalSearchService.SearchTerms(IntentWords.Replace(question ?? "", " "));

        /// <summary>How far back to read when the question names no topic ("this week" = 7 days).</summary>
        public static TimeSpan? Window(string? question, CitedIntent intent, bool hasTopic)
        {
            var q = (question ?? "").ToLowerInvariant();
            if (q.Contains("today")) return TimeSpan.FromDays(1);
            if (q.Contains("yesterday")) return TimeSpan.FromDays(2);
            if (q.Contains("last week")) return TimeSpan.FromDays(14);
            if (q.Contains("this week")) return TimeSpan.FromDays(7);
            if (q.Contains("this month") || q.Contains("last month")) return TimeSpan.FromDays(31);
            return hasTopic && intent == CitedIntent.Decision ? null : TimeSpan.FromDays(30);
        }

        private static bool Hit(string? text, IReadOnlyList<string> terms)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (terms.Count == 0) return Cue.IsMatch(text);
            var found = terms.Count(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
            return found >= Math.Max(1, (int)Math.Ceiling(terms.Count / 2.0));
        }

        /// <summary>How much a text is about the topic: two points per topic word found as a whole word (or its start), one more when the words stand together.</summary>
        public static int Relevance(string? text, IReadOnlyList<string> terms)
        {
            if (string.IsNullOrWhiteSpace(text) || terms.Count == 0) return 0;
            var score = terms.Count(t => Regex.IsMatch(text, $@"\b{Regex.Escape(t)}", RegexOptions.IgnoreCase)) * 2;
            if (terms.Count > 1 && Regex.IsMatch(text, string.Join(@"\W+", terms.Select(Regex.Escape)), RegexOptions.IgnoreCase)) score++;
            return score;
        }

        /// <summary>
        /// Wiki pages and WorkIQ files are read only for a caller whose own token carries the WorkIQ scope; a missing
        /// caller is refused too (fail closed), so no page or file text reaches the model for someone who may not use WorkIQ.
        /// </summary>
        public static bool MayReadWorkIq(System.Security.Claims.ClaimsPrincipal? user) =>
            user != null && ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(user, "workiq", "workiqAccess");

        private static string Cut(string s, int max = MaxChars)
        {
            s = Regex.Replace(s ?? "", @"\s+", " ").Trim();
            return s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)] + "…";
        }

        public static string Clock(int s) => s >= 3600 ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";

        // ------------------------------------------------------------------ reading

        public async Task<PassageSet> ReadAsync(string question, CitedIntent intent, long companyId, long userId, bool workIq, CancellationToken ct)
        {
            var set = new PassageSet();
            var terms = Topic(question);
            var since = Window(question, intent, terms.Count > 0) is { } w ? DateTime.UtcNow - w : (DateTime?)null;
            var found = new List<Passage>();
            if (intent != CitedIntent.Missed) await RecordingsAsync(found, set, terms, since, companyId, userId, ct);
            await ChatAsync(found, set, question, intent, terms, since, companyId, userId, ct);
            if (intent != CitedIntent.Missed && workIq) await WikiAsync(found, set, terms, since, companyId, userId, ct);
            await ChatOnlyAsync(found, set, companyId, ct);
            Finish(set, found);
            return set;
        }

        /// <summary>Wiki pages and file text read by the caller (already checked), and the asker's own mail: added after the rest.</summary>
        public static void Add(PassageSet set, IEnumerable<Passage> more)
        {
            var all = set.Items.Concat(more).ToList();
            set.Items.Clear();
            Finish(set, all);
        }

        private static void Finish(PassageSet set, List<Passage> found)
        {
            set.Items.Clear();
            var n = 0;
            foreach (var p in Share(found, MaxPassages)) set.Items.Add(p with { N = ++n });
        }

        /// <summary>
        /// At most <paramref name="max"/> passages, shared out between the kinds of source in turn, so one busy kind
        /// (many chat messages or wiki pages) cannot crowd out a file or a mail read after it. The order stays as found.
        /// </summary>
        public static List<Passage> Share(List<Passage> found, int max)
        {
            if (found.Count <= max) return found.ToList();
            var queues = found.Select((p, i) => (p, i)).GroupBy(x => x.p.Kind).Select(g => new Queue<(Passage p, int i)>(g)).ToList();
            var kept = new List<(Passage p, int i)>();
            while (kept.Count < max)
                foreach (var queue in queues.Where(x => x.Count > 0))
                    if (kept.Count < max) kept.Add(queue.Dequeue());
            return kept.OrderBy(x => x.i).Select(x => x.p).ToList();
        }

        private async Task RecordingsAsync(List<Passage> into, PassageSet set, List<string> terms, DateTime? since, long companyId, long userId, CancellationToken ct)
        {
            var q = _db.CollabRecordings.AsNoTracking().Where(r => r.CompanyId == companyId && r.Transcript != null);
            if (since != null) q = q.Where(r => r.StartedAt >= since);
            var rows = await q.OrderByDescending(r => r.StartedAt).Take(150).ToListAsync(ct);
            var cuts = await CollabTrims.ForAsync(_db, rows.Select(x => x.Id), ct);
            foreach (var r in rows)
            {
                List<CollabSegment> segs;
                try { segs = JsonSerializer.Deserialize<List<CollabSegment>>(r.Transcript!, Json) ?? new(); }
                catch (JsonException) { continue; }
                segs = CollabTrims.Apply(segs, cuts.GetValueOrDefault(r.Id) ?? new()); // skipped ranges never reach an answer
                var hits = Enumerable.Range(0, segs.Count).Where(i => Hit(segs[i].Text, terms)).ToList();
                if (hits.Count == 0) continue;
                // the same rule as the recording's own page: the owner, company-wide sharing, or the meeting's people
                try { await _recordings.VisibleAsync(companyId, userId, r.Id, ct); }
                catch (CollabException) { set.Dropped = true; continue; }
                var used = new HashSet<int>();
                foreach (var i in hits.Take(6))
                {
                    if (used.Contains(i)) continue;
                    var from = Math.Max(0, i - 1);
                    var to = Math.Min(segs.Count - 1, i + 1);
                    for (var k = from; k <= to; k++) used.Add(k);
                    var text = Cut(string.Join(" ", segs.Skip(from).Take(to - from + 1).Select(s => s.Text)));
                    var second = (int)Math.Max(0, Math.Floor(segs[i].Start));
                    into.Add(new Passage(0, "recording", r.Title, $"at {Clock(second)}", null, text, $"/collab/recordings?r={r.Id}&t={second}", r.Id.ToString(), second, null, r.MeetingId?.ToString()));
                }
            }
        }

        private async Task ChatAsync(List<Passage> into, PassageSet set, string question, CitedIntent intent, List<string> terms, DateTime? since, long companyId, long userId, CancellationToken ct)
        {
            var visible = (await _chat.VisibleChannelIdsAsync(companyId, userId, ct)).ToList();
            var channels = await _db.CollabChannels.AsNoTracking().Where(c => c.CompanyId == companyId).Select(c => new { c.Id, c.Kind, c.Name, c.MeetingId, c.Private }).ToListAsync(ct);
            string Label(Guid id) { var c = channels.FirstOrDefault(x => x.Id == id); return c == null ? "Chat" : c.Kind == "dm" ? "Direct message" : c.Kind == "meeting" ? (c.Name ?? "Meeting chat") : "#" + c.Name; }

            if (intent == CitedIntent.Missed)
            {
                // messages after the asker last read each channel they are in (the marker is only read, never moved)
                var mine = await _db.CollabChannelMembers.AsNoTracking().Where(m => m.UserId == userId).ToListAsync(ct);
                var named = channels.Where(c => visible.Contains(c.Id) && c.Kind == "channel" && !string.IsNullOrWhiteSpace(c.Name) && Norm(question).Contains(Norm(c.Name!))).Select(c => c.Id).ToList();
                foreach (var m in mine.Where(m => visible.Contains(m.ChannelId) && (named.Count == 0 || named.Contains(m.ChannelId))))
                {
                    var rows = await _db.CollabMessages.AsNoTracking().Where(x => x.ChannelId == m.ChannelId && !x.Deleted && x.CreatedAt > m.LastReadAt && x.UserId != userId)
                        .OrderBy(x => x.Id).Take(40).ToListAsync(ct);
                    await AddMessagesAsync(into, rows, Label(m.ChannelId), channels.FirstOrDefault(c => c.Id == m.ChannelId)?.MeetingId, ct);
                }
                return;
            }

            var q = _db.CollabMessages.AsNoTracking().Where(m => !m.Deleted && m.UserId != 0);
            if (since != null) q = q.Where(m => m.CreatedAt >= since);
            var companyChannels = channels.Select(c => c.Id).ToList();
            var candidates = await q.Where(m => companyChannels.Contains(m.ChannelId)).OrderByDescending(m => m.Id).Take(400).ToListAsync(ct);
            var hits = candidates.Where(m => Hit(CollabChatService.PlainText(m.Body ?? ""), terms)).ToList();
            if (hits.Any(m => !visible.Contains(m.ChannelId))) set.Dropped = true;
            var readable = hits.Where(m => visible.Contains(m.ChannelId)).Take(12).OrderBy(m => m.Id).ToList();
            foreach (var g in readable.GroupBy(m => m.ChannelId))
                await AddMessagesAsync(into, g.ToList(), Label(g.Key), channels.FirstOrDefault(c => c.Id == g.Key)?.MeetingId, ct);
        }

        private static string Norm(string? s) => Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();

        private async Task AddMessagesAsync(List<Passage> into, List<CollabMessageDb> rows, string label, Guid? meetingId, CancellationToken ct)
        {
            if (rows.Count == 0) return;
            var ids = rows.Select(r => r.UserId).Distinct().ToList();
            var who = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
            foreach (var r in rows)
            {
                var text = Cut(CollabChatService.PlainText(r.Body ?? ""));
                if (text.Length == 0) continue;
                into.Add(new Passage(0, "message", label, $"message of {r.CreatedAt:MMM d}", who.GetValueOrDefault(r.UserId) ?? "Someone", text,
                    $"/collab/chat?c={r.ChannelId}&m={r.Id}" + (r.ParentId != null ? $"&t={r.ParentId}" : ""), r.ChannelId.ToString(), null, r.Id, meetingId?.ToString()));
            }
        }

        /// <summary>A meeting chat whose meeting has no transcript at all: the answer says it rests on the chat only.</summary>
        private async Task ChatOnlyAsync(List<Passage> found, PassageSet set, long companyId, CancellationToken ct)
        {
            var chatMeetings = found.Where(p => p.Kind == "message" && p.MeetingKey != null && Guid.TryParse(p.MeetingKey, out _)).Select(p => Guid.Parse(p.MeetingKey!)).Distinct().ToList();
            foreach (var id in chatMeetings)
            {
                if (found.Any(p => p.Kind == "recording" && p.MeetingKey == id.ToString())) continue;
                var has = await _db.CollabRecordings.AsNoTracking().AnyAsync(r => r.CompanyId == companyId && r.MeetingId == id && r.Transcript != null, ct);
                if (has) continue;
                var title = await _db.CollabMeetings.AsNoTracking().Where(m => m.Id == id && m.CompanyId == companyId).Select(m => m.Title).FirstOrDefaultAsync(ct);
                if (title != null) set.ChatOnly[id.ToString()] = title;
            }
        }

        private async Task WikiAsync(List<Passage> into, PassageSet set, List<string> terms, DateTime? since, long companyId, long userId, CancellationToken ct)
        {
            if (_wiki == null || terms.Count == 0) return;
            var q = _db.WikiPages.AsNoTracking().Where(p => p.TrashedAt == null && p.Space!.CompanyId == companyId);
            if (since != null) q = q.Where(p => p.UpdatedDate >= since);
            // the pages most about the topic first (all its words, then the words side by side), the newest among equals:
            // "date" is inside "update", so the newest pages that only mention one word must not push out the page about it
            var ranked = (await q.OrderByDescending(p => p.UpdatedDate).Take(200).Select(p => new { p.Id, p.Title, p.ContentText, p.UpdatedDate }).ToListAsync(ct))
                .Where(p => Hit(p.ContentText, terms))
                .Select(p => new { p.Id, p.Title, p.ContentText, p.UpdatedDate, Score = Relevance(p.Title + "\n" + p.ContentText, terms) })
                .OrderByDescending(p => p.Score).ThenByDescending(p => p.UpdatedDate).ToList();
            if (ranked.Count == 0) return;
            var ok = await _wiki.VisiblePagesAsync(companyId, userId, ranked.Take(40).Select(p => p.Id), ct);
            // when a page the asker may open has every word of the topic, pages with only some of them are left out
            var visible = ranked.Take(40).Where(p => ok.Contains(p.Id)).ToList();
            var floor = visible.Count == 0 ? ranked[0].Score : Math.Min(visible[0].Score, 2 * terms.Count);
            if (ranked.Take(40).Any(p => !ok.Contains(p.Id) && p.Score >= floor)) set.Dropped = true;
            foreach (var p in visible.Where(p => p.Score >= floor).Take(8))
                into.AddRange(WikiSections(p.Id, p.Title, p.ContentText, terms));
        }

        /// <summary>The sections of a page's text that mention the topic, each with its heading index (the page scrolls to it).</summary>
        public static List<Passage> WikiSections(long pageId, string title, string text, IReadOnlyList<string> terms)
        {
            var list = new List<Passage>();
            var heading = (string?)null; var index = -1; var body = new StringBuilder();
            void Flush()
            {
                var t = body.ToString().Trim();
                if (t.Length > 0 && Hit(t, terms) && list.Count < 3)
                    list.Add(new Passage(0, "wiki", title, heading == null ? "page" : $"section {heading}", null, Cut(t), $"/workiq/wiki/page/{pageId}" + (index >= 0 ? $"?h={index}" : ""), pageId.ToString(), null, null, null));
                body.Clear();
            }
            foreach (var line in (text ?? "").Split('\n'))
            {
                var m = Regex.Match(line, @"^\s*#{2,3}\s+(.*)$");
                if (m.Success) { Flush(); heading = m.Groups[1].Value.Trim(); index++; continue; }
                body.AppendLine(line);
            }
            Flush();
            return list;
        }

        /// <summary>
        /// Files and the asker's own mail from the enterprise search hits (each already filtered by its own rule; files are
        /// checked again here). Mail comes only from the asker's mailbox; its passage is the stored preview.
        /// </summary>
        public static async Task<List<Passage>> FromSearchAsync(IServiceProvider sp, EverythingResults results, IReadOnlyList<string> terms, long companyId, long userId, bool workIq, CancellationToken ct)
        {
            var list = new List<Passage>();
            var hits = results.Groups.SelectMany(g => g.Hits).ToList();
            // a mail server may give no preview: the subject and sender line (which matched the question) is then the cited text
            foreach (var h in hits.Where(h => h.Kind == "email" && (!string.IsNullOrWhiteSpace(h.Snippet) || !string.IsNullOrWhiteSpace(h.Name))).Take(3))
            {
                var text = !string.IsNullOrWhiteSpace(h.Snippet) ? h.Snippet! : $"{h.Name}. {h.Subtitle}".Trim();
                list.Add(new Passage(0, "mail", h.Name, "", null, Cut(text), h.Route ?? "/collab/mail", h.Id, null, null, null));
            }
            if (!workIq || terms.Count == 0) return list;
            var fileKinds = new[] { "document", "spreadsheet", "presentation", "pdf" };
            var files = hits.Where(h => fileKinds.Contains(h.Kind) && h.Doc?.AdditionalPayload != null && h.Doc.AdditionalPayload.TryGetValue("workiq_file_id", out var v) && Guid.TryParse(v?.ToString(), out _)).Take(4).ToList();
            if (files.Count == 0) return list;
            var svc = sp.GetRequiredService<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>();
            var db = sp.GetRequiredService<AppDbContext>();
            var ids = files.Select(h => Guid.Parse(h.Doc.AdditionalPayload!["workiq_file_id"]!.ToString()!)).ToList();
            var ok = await svc.VisibleAsync(companyId, userId, ids, ct);
            foreach (var id in ids.Where(ok.Contains))
            {
                try
                {
                    var f = await db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.TrashedAt == null, ct);
                    if (f == null || f.Kind == "folder" || f.StorageKey == null) continue;
                    string text;
                    await using (var content = await svc.OpenForIndexAsync(f, ct))
                    {
                        var ms = new MemoryStream();
                        await content.CopyToAsync(ms, ct);
                        ms.Position = 0;
                        text = ValuePulse.Backend.API.Services.WorkIq.WorkIqIndexer.Extract(f.Name, ms, true);
                    }
                    list.AddRange(FileSections(id.ToString(), f.Name, text, terms));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.Error.WriteLine($"PulseIQ: reading a file for the cited answer failed: {ex.Message}");
                }
            }
            return list;
        }

        /// <summary>Passages of a file's extracted text: a slide ("Slide n" lines) or a PDF page (one line each) is the place.</summary>
        public static List<Passage> FileSections(string fileId, string name, string text, IReadOnlyList<string> terms)
        {
            var list = new List<Passage>();
            var isDeck = Regex.IsMatch(text ?? "", @"^Slide \d+\s*$", RegexOptions.Multiline);
            var isPdf = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            if (isDeck)
            {
                var parts = Regex.Split(text!, @"^Slide (\d+)\s*$", RegexOptions.Multiline);
                for (var i = 1; i + 1 < parts.Length && list.Count < 3; i += 2)
                    if (Hit(parts[i + 1], terms) && int.TryParse(parts[i], out var n))
                        list.Add(new Passage(0, "file", name, $"slide {n}", null, Cut(parts[i + 1]), $"/workiq/file/{fileId}?slide={n - 1}", fileId, null, null, null));
            }
            else if (isPdf)
            {
                var pages = (text ?? "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
                for (var i = 0; i < pages.Count && list.Count < 3; i++)
                    if (Hit(pages[i], terms))
                        list.Add(new Passage(0, "file", name, $"page {i + 1}", null, Cut(pages[i]), $"/workiq/file/{fileId}?page={i + 1}", fileId, null, null, null));
            }
            else
            {
                foreach (var para in Regex.Split(text ?? "", @"\n+").Where(p => Hit(p, terms)).Take(3))
                    list.Add(new Passage(0, "file", name, "document", null, Cut(para), $"/workiq/file/{fileId}", fileId, null, null, null));
            }
            return list;
        }
    }
}
