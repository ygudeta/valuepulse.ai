using Microsoft.AspNetCore.SignalR;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed class CollabSendInput
{
    public List<string> To { get; set; } = new();
    public List<string>? Cc { get; set; }
    public List<string>? Bcc { get; set; }
    /// <summary>Files to attach (base64), 25 MB in all</summary>
    public List<CollabAttachmentInput>? Attachments { get; set; }
    public string Subject { get; set; } = "";
    /// <summary>HTML body (from the composer)</summary>
    public string Html { get; set; } = "";
    /// <summary>Replying to (or forwarding) this message: folder + uid</summary>
    public string? ReplyFolder { get; set; }
    public uint? ReplyUid { get; set; }
    /// <summary>reply, replyAll, forward</summary>
    public string? Mode { get; set; }
    /// <summary>Set by the server only (an agent answering a mail).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? InReplyTo { get; set; }
    /// <summary>Set by the server only: a notification or report nobody typed.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Automated { get; set; }
}

public sealed class CollabAttachmentInput { public string Name { get; set; } = ""; public string? ContentType { get; set; } public string Data { get; set; } = ""; }
public sealed class CollabDraftInput
{
    /// <summary>"Describe your message"</summary>
    public string Prompt { get; set; } = "";
    public List<string>? To { get; set; }
    public string? Subject { get; set; }
    /// <summary>Replying: the message being answered</summary>
    public string? ReplyFolder { get; set; }
    public uint? ReplyUid { get; set; }
    /// <summary>What's already written, to rewrite or continue</summary>
    public string? Current { get; set; }
}

/// <summary>
/// CollabIQ Mail: each ValuePulse user gets a mailbox on the company's collaboration domain. ValuePulse reads and sends
/// with the mail server's master login (IMAP/SMTP as "address*master"), so no per-user mail password is stored.
/// Locally the mailbox is created by adding it to docker-mailserver's accounts file; in production, mailcow's API.
/// </summary>
public sealed class CollabMailService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _cfg;
    private readonly ILogger<CollabMailService> _log;

    private readonly IServiceProvider _services;
    public CollabMailService(AppDbContext db, IConfiguration cfg, ILogger<CollabMailService> log, IServiceProvider services) { _db = db; _cfg = cfg; _log = log; _services = services; }

    private string? C(string key) => _cfg[$"Collab:{key}"];
    private string Domain => C("MailDomain") ?? "";
    private bool TrustLocal => string.Equals(C("TrustLocalCertificates"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tells local recipients' open Mail pages that something arrived, so it shows now instead of on the next poll.</summary>
    private async Task NotifyDeliveredAsync(long companyId, MimeMessage msg, CancellationToken ct)
    {
        try
        {
            var addrs = msg.To.Mailboxes.Concat(msg.Cc.Mailboxes).Concat(msg.Bcc.Mailboxes)
                .Select(a => a.Address.ToLowerInvariant()).Distinct().ToList();
            var users = await _db.CollabMailboxes.Where(m => m.CompanyId == companyId && addrs.Contains(m.Address.ToLower()))
                .Select(m => m.UserId.ToString()).ToListAsync(ct);
            if (users.Count == 0) return;
            var hub = _services.GetService<Microsoft.AspNetCore.SignalR.IHubContext<CollabHub>>();
            if (hub != null) await hub.Clients.Users(users).SendAsync("collabMail", new { subject = msg.Subject }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogDebug(ex, "Mail arrival push skipped");
        }
    }

    // ---- mailbox ----

    public async Task<string?> AddressAsync(long companyId, long userId, CancellationToken ct) =>
        await _db.CollabMailboxes.Where(m => m.CompanyId == companyId && m.UserId == userId).Select(m => m.Address).FirstOrDefaultAsync(ct);

    private async Task<string> RequireAddressAsync(long companyId, long userId, CancellationToken ct) =>
        await AddressAsync(companyId, userId, ct) ?? throw new CollabException(409, "You don't have a CollabIQ mailbox yet.");

    /// <summary>The mailbox for the user, created on first use (name.surname@domain).</summary>
    public async Task<object> MailboxAsync(long companyId, long userId, bool create, string? wanted, CancellationToken ct)
    {
        var address = await AddressAsync(companyId, userId, ct);
        var user = await _db.Users.Where(u => u.Id == userId).Select(u => new { u.Name, u.Email }).FirstAsync(ct);
        if (address == null && create)
        {
            if (string.IsNullOrWhiteSpace(Domain)) throw new CollabException(409, "CollabIQ mail isn't set up on this server.");
            var local = Slug(string.IsNullOrWhiteSpace(wanted) ? (user.Name ?? user.Email.Split('@')[0]) : wanted);
            if (local.Length == 0) local = Slug(user.Email.Split('@')[0]);
            var candidate = $"{local}@{Domain}";
            for (var i = 2; await TakenAsync(candidate, ct); i++) candidate = $"{local}{i}@{Domain}";
            await ProvisionAsync(candidate, ct);
            _db.CollabMailboxes.Add(new CollabMailboxDb { CompanyId = companyId, UserId = userId, Address = candidate });
            await _db.SaveChangesAsync(ct);
            address = candidate;
        }
        return new { address, name = user.Name, domain = Domain, canCreate = !string.IsNullOrWhiteSpace(Domain) };
    }

    private async Task<bool> TakenAsync(string address, CancellationToken ct)
    {
        if (await _db.CollabMailboxes.AnyAsync(m => m.Address == address, ct)) return true;
        // a mailbox in the accounts file that ValuePulse didn't create ({PLAIN} = ours, e.g. left by an interrupted attempt)
        var file = C("MailAccountsFile");
        return file != null && File.Exists(file) && (await File.ReadAllLinesAsync(file, ct))
            .Any(l => l.Split('|')[0].Equals(address, StringComparison.OrdinalIgnoreCase) && !l.Contains("|{PLAIN}"));
    }

    /// <summary>Create the mailbox on the mail server. Locally: a line in docker-mailserver's accounts file (it reloads by
    /// itself); the password is random and never used, ValuePulse signs in with the master login.</summary>
    private async Task ProvisionAsync(string address, CancellationToken ct)
    {
        var file = C("MailAccountsFile");
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            throw new CollabException(501, "Creating mailboxes needs the mail server's admin API, which isn't set up here.");
        var exists = (await File.ReadAllLinesAsync(file, ct)).Any(l => l.Split('|')[0].Equals(address, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
            await File.AppendAllTextAsync(file, $"{address}|{{PLAIN}}{password}\n", ct);
        }
        // docker-mailserver notices the change within a few seconds; wait until the mailbox answers
        for (var i = 0; i < 30; i++)
        {
            // until the server has reloaded, it refuses or drops the sign-in
            try { using var imap = await ImapAsync(address, ct); return; }
            catch (Exception ex) when (ex is AuthenticationException or MailKit.Net.Imap.ImapProtocolException or System.IO.IOException) { await Task.Delay(1000, ct); }
        }
        throw new CollabException(504, "The mailbox was created but the mail server hasn't picked it up yet. Try again in a minute.");
    }

    private static string Slug(string s)
    {
        s = s.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        s = Regex.Replace(s, @"\p{Mn}", "");
        s = Regex.Replace(s, @"[^a-z0-9]+", ".").Trim('.');
        return s.Length > 40 ? s[..40].Trim('.') : s;
    }

    // ---- connections ----

    private async Task<ImapClient> ImapAsync(string address, CancellationToken ct)
    {
        var c = new ImapClient { Timeout = 20000 };
        if (TrustLocal) { c.ServerCertificateValidationCallback = (_, _, _, _) => true; c.CheckCertificateRevocation = false; }
        await c.ConnectAsync(C("ImapHost"), int.TryParse(C("ImapPort"), out var p) ? p : 143, SecureSocketOptions.StartTls, ct);
        await c.AuthenticateAsync($"{address}*{C("MasterUser")}", C("MasterPassword"), ct);
        return c;
    }

    private async Task<SmtpClient> SmtpAsync(string address, CancellationToken ct)
    {
        var c = new SmtpClient { Timeout = 20000 };
        if (TrustLocal) { c.ServerCertificateValidationCallback = (_, _, _, _) => true; c.CheckCertificateRevocation = false; }
        await c.ConnectAsync(C("SmtpHost"), int.TryParse(C("SmtpPort"), out var p) ? p : 587, SecureSocketOptions.StartTls, ct);
        await c.AuthenticateAsync($"{address}*{C("MasterUser")}", C("MasterPassword"), ct);
        return c;
    }

    private static readonly (FolderAttributes Flag, string Role)[] Roles =
    {
        (FolderAttributes.Inbox, "inbox"), (FolderAttributes.Sent, "sent"), (FolderAttributes.Drafts, "drafts"),
        (FolderAttributes.Archive, "archive"), (FolderAttributes.Junk, "junk"), (FolderAttributes.Trash, "trash"),
    };

    private static string RoleOf(IMailFolder f)
    {
        if (f.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase)) return "inbox";
        foreach (var (flag, role) in Roles) if ((f.Attributes & flag) != 0) return role;
        return f.Name.ToLowerInvariant() switch { "sent" or "sent items" or "sent messages" => "sent", "trash" or "deleted items" => "trash", "drafts" => "drafts", "junk" or "spam" => "junk", "archive" => "archive", "snoozed" => "snoozed", _ => "" };
    }

    private static async Task<IMailFolder> FolderAsync(ImapClient c, string? name, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(name) || name.Equals("INBOX", StringComparison.OrdinalIgnoreCase)) return c.Inbox;
        return await c.GetFolderAsync(name, ct);
    }

    private static async Task<IMailFolder?> RoleFolderAsync(ImapClient c, string role, CancellationToken ct)
    {
        var all = await c.GetFoldersAsync(c.PersonalNamespaces[0], cancellationToken: ct);
        return all.FirstOrDefault(f => RoleOf(f) == role);
    }

    // ---- reading ----

    public async Task<object> FoldersAsync(long companyId, long userId, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        using var c = await ImapAsync(address, ct);
        var all = await c.GetFoldersAsync(c.PersonalNamespaces[0], StatusItems.Unread | StatusItems.Count, cancellationToken: ct);
        var order = new[] { "inbox", "snoozed", "drafts", "sent", "archive", "junk", "trash", "" };
        var list = all.Where(f => (f.Attributes & FolderAttributes.NonExistent) == 0 && (f.Attributes & FolderAttributes.NoSelect) == 0)
            .Select(f => new { name = f.FullName, label = f.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ? "Inbox" : f.Name, role = RoleOf(f), unread = f.Unread, total = f.Count })
            .OrderBy(f => Array.IndexOf(order, f.role)).ThenBy(f => f.label).ToList();
        await c.DisconnectAsync(true, ct);
        return new { address, folders = list };
    }

    public async Task<object> MessagesAsync(long companyId, long userId, string? folder, string? q, int page, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        using var c = await ImapAsync(address, ct);
        // "STARRED": the starred (flagged) messages of the inbox
        var starred = folder == "STARRED";
        var f = await FolderAsync(c, starred ? "INBOX" : folder, ct);
        await f.OpenAsync(FolderAccess.ReadOnly, ct);
        var query = string.IsNullOrWhiteSpace(q) ? SearchQuery.All
            : SearchQuery.SubjectContains(q).Or(SearchQuery.FromContains(q)).Or(SearchQuery.ToContains(q)).Or(SearchQuery.BodyContains(q));
        if (starred) query = SearchQuery.Flagged.And(query);
        var uids = (await f.SearchAsync(query, ct)).OrderByDescending(u => u.Id).ToList();
        const int size = 50;
        var slice = uids.Skip(Math.Max(0, page) * size).Take(size).ToList();
        var items = slice.Count == 0 ? new List<IMessageSummary>()
            : (await f.FetchAsync(slice, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags
                | MessageSummaryItems.InternalDate | MessageSummaryItems.PreviewText | MessageSummaryItems.BodyStructure | MessageSummaryItems.References, ct)).ToList();
        items = items.OrderByDescending(m => m.UniqueId.Id).ToList();
        var threads = ThreadKeys(items.Select(RefOf).ToList());
        var rows = items.Select((m, i) => new
        {
            uid = m.UniqueId.Id,
            from = Addr(m.Envelope.From.Mailboxes.FirstOrDefault()),
            to = m.Envelope.To.Mailboxes.Select(Addr).ToList(),
            subject = m.Envelope.Subject ?? "",
            date = (m.Envelope.Date ?? m.InternalDate ?? DateTimeOffset.UtcNow).UtcDateTime,
            preview = System.Net.WebUtility.HtmlDecode(m.PreviewText ?? "").Trim(),
            seen = m.Flags?.HasFlag(MessageFlags.Seen) == true,
            flagged = m.Flags?.HasFlag(MessageFlags.Flagged) == true,
            attachments = m.Attachments?.Count() ?? 0,
            messageId = m.Envelope.MessageId,
            // conversation key (rows with the same key are one conversation): reply headers first, subject only as
            // a fallback for header-less mail between the same people
            thread = threads[i],
            invite = m.BodyParts?.Any(p => p.ContentType.IsMimeType("text", "calendar")) == true,
        }).ToList();
        await c.DisconnectAsync(true, ct);
        return new { folder = f.FullName, total = uids.Count, page, pageSize = size, items = rows };
    }

    private static object? Addr(MailboxAddress? a) => a == null ? null : new { name = a.Name, email = a.Address };

    public async Task<object> MessageAsync(long companyId, long userId, string? folder, uint uid, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        using var c = await ImapAsync(address, ct);
        var f = await FolderAsync(c, folder, ct);
        await f.OpenAsync(FolderAccess.ReadWrite, ct);
        var id = new UniqueId(uid);
        var msg = await f.GetMessageAsync(id, ct);
        await f.StoreAsync(id, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Seen) { Silent = true }, ct);
        var cal = msg.BodyParts.OfType<TextPart>().FirstOrDefault(p => p.ContentType.IsMimeType("text", "calendar"));
        object? invite = null;
        if (cal != null)
        {
            var ics = cal.Text ?? "";
            var uidLine = IcsValue(ics, "UID");
            var meeting = uidLine == null ? null : await _db.CollabMeetings.Where(m => m.Uid == uidLine && m.CompanyId == companyId)
                .Select(m => new { m.Id, m.Status, m.Title, m.Agenda, m.Attendees, m.OrganizerUserId }).FirstOrDefaultAsync(ct);
            // the real people of the meeting ("Turn into a meeting" on an invitation): the invite itself comes from the
            // system sender, so take the organizer and attendees from the meeting (or the ATTENDEE lines of the .ics)
            var people = new List<object>();
            if (meeting != null)
            {
                var org = await _db.Users.Where(u => u.Id == meeting.OrganizerUserId).Select(u => new { u.Name, u.Email }).FirstOrDefaultAsync(ct);
                var orgBox = await _db.CollabMailboxes.Where(x => x.UserId == meeting.OrganizerUserId && x.CompanyId == companyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
                if ((orgBox ?? org?.Email) is { } oe) people.Add(new { name = org?.Name, email = oe });
                people.AddRange(meeting.Attendees.Select(a => (object)new { name = a.Name, email = a.Email }));
            }
            else
                foreach (Match a in Regex.Matches(Regex.Replace(ics, @"\r?\n[ \t]", ""), @"^ATTENDEE(;[^:\r\n]*)?:mailto:([^\r\n]+)\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                {
                    var cn = Regex.Match(a.Groups[1].Value, @";CN=(""[^""]*""|[^;]*)", RegexOptions.IgnoreCase);
                    people.Add(new { name = cn.Success ? cn.Groups[1].Value.Trim('"') : null, email = a.Groups[2].Value.Trim() });
                }
            invite = new
            {
                method = cal.ContentType.Parameters["method"] ?? IcsValue(ics, "METHOD"),
                uid = uidLine, summary = IcsValue(ics, "SUMMARY"), start = IcsDate(IcsValue(ics, "DTSTART")), end = IcsDate(IcsValue(ics, "DTEND")),
                location = IcsValue(ics, "LOCATION"), meetingId = meeting?.Id, meetingStatus = meeting?.Status,
                title = meeting?.Title, agenda = meeting?.Agenda, people,
            };
        }
        var attachments = msg.Attachments.Select((a, i) => new
        {
            index = i,
            name = a.ContentDisposition?.FileName ?? (a as MimePart)?.FileName ?? $"attachment-{i + 1}",
            type = a.ContentType.MimeType,
        }).Where(a => !a.type.Equals("text/calendar", StringComparison.OrdinalIgnoreCase)).ToList();
        var result = new
        {
            uid, folder = f.FullName,
            from = Addr(msg.From.Mailboxes.FirstOrDefault()),
            to = msg.To.Mailboxes.Select(Addr).ToList(),
            cc = msg.Cc.Mailboxes.Select(Addr).ToList(),
            replyTo = msg.ReplyTo.Mailboxes.Select(Addr).ToList(),
            subject = msg.Subject ?? "", date = msg.Date.UtcDateTime,
            html = msg.HtmlBody, text = msg.HtmlBody == null ? msg.TextBody : null,
            attachments, invite, messageId = msg.MessageId,
        };
        await c.DisconnectAsync(true, ct);
        return result;
    }

    public async Task<(Stream Content, string Name, string Type)> AttachmentAsync(long companyId, long userId, string? folder, uint uid, int index, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        using var c = await ImapAsync(address, ct);
        var f = await FolderAsync(c, folder, ct);
        await f.OpenAsync(FolderAccess.ReadOnly, ct);
        var msg = await f.GetMessageAsync(new UniqueId(uid), ct);
        var a = msg.Attachments.ElementAtOrDefault(index) ?? throw new CollabException(404, "Attachment not found.");
        var ms = new MemoryStream();
        if (a is MimePart part) await part.Content.DecodeToAsync(ms, ct);
        else if (a is MessagePart mp) await mp.Message.WriteToAsync(ms, ct);
        ms.Position = 0;
        await c.DisconnectAsync(true, ct);
        return (ms, a.ContentDisposition?.FileName ?? (a as MimePart)?.FileName ?? "attachment", a.ContentType.MimeType);
    }

    // ---- changing ----

    /// <summary>seen / unseen / flag / unflag / trash / archive / move:FolderName / delete (from trash)</summary>
    public async Task<object> ActAsync(long companyId, long userId, string? folder, List<uint> uids, string action, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        using var c = await ImapAsync(address, ct);
        var f = await FolderAsync(c, folder, ct);
        await f.OpenAsync(FolderAccess.ReadWrite, ct);
        var ids = uids.Select(u => new UniqueId(u)).ToList();
        if (action.StartsWith("snooze:"))
        {
            if (!DateTime.TryParse(action[7..], null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var until) || until <= DateTime.UtcNow)
                throw new CollabException(400, "Pick a time in the future.");
            var info = await f.FetchAsync(ids, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope, ct);
            var snoozed = await RoleFolderAsync(c, "snoozed", ct) ?? await EnsureFolderAsync(c, "Snoozed", ct);
            await f.MoveToAsync(ids, snoozed, ct);
            foreach (var x in info.Where(x => !string.IsNullOrEmpty(x.Envelope.MessageId)))
                _db.CollabSnoozes.Add(new CollabSnoozeDb { CompanyId = companyId, UserId = userId, Address = address, MessageId = x.Envelope.MessageId, Subject = x.Envelope.Subject?.Length > 300 ? x.Envelope.Subject[..300] : x.Envelope.Subject, Until = DateTime.SpecifyKind(until, DateTimeKind.Unspecified) });
            await _db.SaveChangesAsync(ct);
            await c.DisconnectAsync(true, ct);
            return new { ok = true, until = DateTime.SpecifyKind(until, DateTimeKind.Utc) };
        }
        if (action == "inbox" && RoleOf(f) == "snoozed")
        {
            // back early: the snooze is over
            var info = await f.FetchAsync(ids, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope, ct);
            var mids = info.Select(x => x.Envelope.MessageId).Where(x => x != null).ToList();
            foreach (var z in await _db.CollabSnoozes.Where(z => z.Address == address && z.DoneAt == null && mids.Contains(z.MessageId)).ToListAsync(ct)) z.DoneAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
        switch (action)
        {
            case "seen": await f.StoreAsync(ids, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Seen) { Silent = true }, ct); break;
            case "unseen": await f.StoreAsync(ids, new StoreFlagsRequest(StoreAction.Remove, MessageFlags.Seen) { Silent = true }, ct); break;
            case "flag": await f.StoreAsync(ids, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Flagged) { Silent = true }, ct); break;
            case "unflag": await f.StoreAsync(ids, new StoreFlagsRequest(StoreAction.Remove, MessageFlags.Flagged) { Silent = true }, ct); break;
            case "delete":
                await f.StoreAsync(ids, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct);
                await f.ExpungeAsync(ids, ct);
                break;
            default:
                IMailFolder? to = action switch
                {
                    "trash" => await RoleFolderAsync(c, "trash", ct),
                    "archive" => await RoleFolderAsync(c, "archive", ct) ?? await EnsureFolderAsync(c, "Archive", ct),
                    "inbox" => c.Inbox,
                    _ when action.StartsWith("move:") => await c.GetFolderAsync(action[5..], ct),
                    _ => throw new CollabException(400, "Unknown action."),
                };
                if (to == null) throw new CollabException(409, "That folder doesn't exist.");
                await f.MoveToAsync(ids, to, ct);
                break;
        }
        await c.DisconnectAsync(true, ct);
        return new { ok = true };
    }

    /// <summary>Snoozed emails due now go back to the inbox, unread (run every minute by CollabSnoozeWorker).</summary>
    public async Task<int> WakeSnoozedAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var due = await _db.CollabSnoozes.Where(z => z.DoneAt == null && z.Until <= now).OrderBy(z => z.Until).Take(200).ToListAsync(ct);
        var woke = 0;
        foreach (var group in due.GroupBy(z => z.Address))
        {
            try
            {
                using var c = await ImapAsync(group.Key, ct);
                var snoozed = await RoleFolderAsync(c, "snoozed", ct);
                if (snoozed != null)
                {
                    await snoozed.OpenAsync(FolderAccess.ReadWrite, ct);
                    foreach (var z in group)
                    {
                        var hits = await snoozed.SearchAsync(SearchQuery.HeaderContains("Message-ID", z.MessageId), ct);
                        if (hits.Count > 0)
                        {
                            var map = await snoozed.MoveToAsync(hits, c.Inbox, ct);
                            if (map?.Destination.Count > 0)
                            {
                                await c.Inbox.OpenAsync(FolderAccess.ReadWrite, ct);
                                await c.Inbox.StoreAsync(map.Destination, new StoreFlagsRequest(StoreAction.Remove, MessageFlags.Seen) { Silent = true }, ct);
                                await snoozed.OpenAsync(FolderAccess.ReadWrite, ct);
                            }
                            woke++;
                        }
                        z.DoneAt = DateTime.UtcNow;
                    }
                }
                else foreach (var z in group) z.DoneAt = DateTime.UtcNow;
                await c.DisconnectAsync(true, ct);
            }
            catch (Exception ex) { _log.LogWarning("CollabIQ snooze wake-up for {Address} failed: {Message}", group.Key, ex.Message); }
        }
        await _db.SaveChangesAsync(ct);
        return woke;
    }

    /// <summary>When each snoozed email comes back (for the Snoozed folder).</summary>
    public async Task<List<object>> SnoozesAsync(long companyId, long userId, CancellationToken ct) =>
        (await _db.CollabSnoozes.Where(z => z.CompanyId == companyId && z.UserId == userId && z.DoneAt == null).ToListAsync(ct))
        .Select(z => (object)new { messageId = z.MessageId, until = DateTime.SpecifyKind(z.Until, DateTimeKind.Utc) }).ToList();

    /// <summary>A conversation: this message and the others linked to it by reply headers (or, for header-less mail,
    /// with the same subject and people) in the inbox, sent mail and this folder, oldest first. A message that sits in
    /// two folders (mail to yourself: inbox + sent) is shown once.</summary>
    public async Task<object> ConversationAsync(long companyId, long userId, string? folder, uint uid, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        var key = "";
        var found = new List<(string Folder, uint Uid, DateTimeOffset Date, ThreadRef Ref)>();
        string? myThread;
        var reading = "";
        using (var c = await ImapAsync(address, ct))
        {
            var f = await FolderAsync(c, folder, ct);
            await f.OpenAsync(FolderAccess.ReadOnly, ct);
            reading = f.FullName;
            const MessageSummaryItems what = MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.References;
            var me = (await f.FetchAsync(new[] { new UniqueId(uid) }, what, ct)).FirstOrDefault() ?? throw new CollabException(404, "Message not found.");
            key = ThreadKey(me.Envelope.Subject);
            var mine = RefOf(me);
            // candidates: same subject words, or anything that is / refers to this message or the ids it refers to
            var ids = new[] { mine.MessageId }.Concat(mine.Refs).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim('<', '>')).Distinct().Take(10).ToList();
            SearchQuery? byId = null;
            foreach (var id in ids)
            {
                var q = SearchQuery.HeaderContains("Message-ID", id).Or(SearchQuery.HeaderContains("References", id)).Or(SearchQuery.HeaderContains("In-Reply-To", id));
                byId = byId == null ? q : byId.Or(q);
            }
            var folders = new List<IMailFolder> { f };
            if (!f.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase)) folders.Add(c.Inbox);
            if (await RoleFolderAsync(c, "sent", ct) is { } sent && sent.FullName != f.FullName) folders.Add(sent);
            foreach (var x in folders)
            {
                await x.OpenAsync(FolderAccess.ReadOnly, ct);
                var hits = new HashSet<UniqueId>();
                if (key.Length > 0) hits.UnionWith(await x.SearchAsync(SearchQuery.SubjectContains(key), ct));
                if (byId != null)
                    try { hits.UnionWith(await x.SearchAsync(byId, ct)); }
                    catch (Exception ex) { _log.LogDebug("CollabIQ header search failed: {Message}", ex.Message); }
                if (x == f) hits.Add(new UniqueId(uid));
                if (hits.Count == 0) continue;
                foreach (var s in await x.FetchAsync(hits.OrderBy(h => h.Id).TakeLast(40).ToList(), what, ct))
                    found.Add((x.FullName, s.UniqueId.Id, s.Envelope.Date ?? DateTimeOffset.MinValue, RefOf(s)));
            }
            await c.DisconnectAsync(true, ct);
            var start = found.FindIndex(x => x.Folder == f.FullName && x.Uid == uid);
            var keys = ThreadKeys(found.Select(x => x.Ref).ToList());
            myThread = start < 0 ? null : keys[start];
            found = found.Where((x, i) => keys[i] == myThread || (x.Folder == f.FullName && x.Uid == uid)).ToList();
        }
        // the same Message-ID in the inbox and in sent mail is one email: keep the copy in the folder being read
        var picked = found.DistinctBy(x => (x.Folder, x.Uid))
            .GroupBy(x => string.IsNullOrWhiteSpace(x.Ref.MessageId) ? $"{x.Folder}/{x.Uid}" : x.Ref.MessageId.Trim('<', '>').ToLowerInvariant())
            .Select(g => g.OrderBy(x => x.Folder == reading && x.Uid == uid ? 0 : x.Folder.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ? 1 : 2).First());
        var items = new List<object>();
        foreach (var x in picked.OrderBy(x => x.Date).TakeLast(25))
            items.Add(await MessageAsync(companyId, userId, x.Folder, x.Uid, ct));
        return new { subject = key, items };
    }

    internal static string ThreadKey(string? subject)
    {
        var s = (subject ?? "").Trim();
        while (Regex.IsMatch(s, @"^(re|fw|fwd|aw|sv)\s*(\[\d+\])?\s*:\s*", RegexOptions.IgnoreCase))
            s = Regex.Replace(s, @"^(re|fw|fwd|aw|sv)\s*(\[\d+\])?\s*:\s*", "", RegexOptions.IgnoreCase);
        // everything about one meeting is one conversation: "Invitation: X @ Mon…", "Updated invitation: X @ …",
        // "Cancelled: X @ …", "Accepted: X" → "x"
        var invite = Regex.Match(s, @"^(updated invitation|invitation|cancelled|canceled|accepted|declined|tentative|tentatively accepted|maybe)\s*:\s*(.+?)(\s+@\s+.*)?$", RegexOptions.IgnoreCase);
        if (invite.Success) s = invite.Groups[2].Value;
        return Regex.Replace(s, @"\s+", " ").Trim().ToLowerInvariant();
    }

    /// <summary>One message as seen by the conversation grouping: its id, the ids it replies to, subject and people.</summary>
    internal sealed record ThreadRef(string? MessageId, IReadOnlyList<string> Refs, string? Subject, IEnumerable<string> People);

    internal static ThreadRef RefOf(IMessageSummary m)
    {
        var refs = (m.References ?? new MessageIdList()).ToList();
        if (!string.IsNullOrEmpty(m.Envelope?.InReplyTo) && !refs.Contains(m.Envelope.InReplyTo)) refs.Add(m.Envelope.InReplyTo);
        var env = m.Envelope;
        var people = env == null ? Enumerable.Empty<string>()
            : env.From.Mailboxes.Concat(env.To.Mailboxes).Concat(env.Cc.Mailboxes).Select(a => a.Address ?? "");
        return new ThreadRef(env?.MessageId, refs, env?.Subject, people);
    }

    /// <summary>
    /// Conversation keys, Gmail-style: messages are one conversation when they are linked by Message-ID /
    /// In-Reply-To / References. Only messages that carry no reply headers at all (invitations and their updates,
    /// mail from clients that drop the headers) fall back to the subject — and then only with the same people, so
    /// two unrelated "Quick question" emails from different senders stay apart.
    /// </summary>
    internal static string[] ThreadKeys(IReadOnlyList<ThreadRef> rows)
    {
        var parent = new Dictionary<string, string>();
        string Find(string x)
        {
            if (!parent.TryGetValue(x, out var p)) { parent[x] = x; return x; }
            if (p == x) return x;
            var r = Find(p);
            parent[x] = r;
            return r;
        }
        void Union(string a, string b)
        {
            var (ra, rb) = (Find(a), Find(b));
            if (ra != rb) parent[rb] = ra;
        }
        static string Id(string id) => "id:" + id.Trim().Trim('<', '>').ToLowerInvariant();
        var nodes = new string[rows.Count];
        var bySubject = new Dictionary<string, string>();
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            nodes[i] = string.IsNullOrWhiteSpace(r.MessageId) ? $"row:{i}" : Id(r.MessageId);
            Find(nodes[i]);
            foreach (var x in r.Refs.Where(x => !string.IsNullOrWhiteSpace(x))) Union(Id(x), nodes[i]);
            if (r.Refs.Count == 0)
            {
                var subject = ThreadKey(r.Subject);
                if (subject.Length == 0) continue;
                var people = string.Join(",", r.People.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).Distinct().Order());
                var k = subject + "|" + people;
                if (bySubject.TryGetValue(k, out var first)) Union(first, nodes[i]);
                else bySubject[k] = nodes[i];
            }
        }
        // a short stable key: the hash of the conversation's root node
        return nodes.Select(n => Convert.ToHexString(SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Find(n))))[..16].ToLowerInvariant()).ToArray();
    }

    private static async Task<IMailFolder> EnsureFolderAsync(ImapClient c, string name, CancellationToken ct)
    {
        var root = c.GetFolder(c.PersonalNamespaces[0]);
        return await root.CreateAsync(name, true, ct);
    }

    public async Task<object> SendAsync(long companyId, long userId, CollabSendInput input, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        var name = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        var to = Parse(input.To);
        var cc = Parse(input.Cc ?? new());
        var bcc = Parse(input.Bcc ?? new());
        if (to.Count + cc.Count + bcc.Count == 0) throw new CollabException(400, "Add at least one recipient.");
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(name ?? "", address));
        msg.To.AddRange(to);
        msg.Cc.AddRange(cc);
        msg.Bcc.AddRange(bcc);
        msg.Subject = input.Subject?.Trim() ?? "";
        if (!string.IsNullOrEmpty(input.InReplyTo)) { msg.InReplyTo = input.InReplyTo; msg.References.Add(input.InReplyTo); }

        using var imap = await ImapAsync(address, ct);
        MimeMessage? original = null;
        if (input.ReplyUid is uint ru && !string.IsNullOrEmpty(input.ReplyFolder))
        {
            var f = await FolderAsync(imap, input.ReplyFolder, ct);
            await f.OpenAsync(FolderAccess.ReadWrite, ct);
            original = await f.GetMessageAsync(new UniqueId(ru), ct);
            if (input.Mode != "forward")
            {
                if (!string.IsNullOrEmpty(original.MessageId))
                {
                    msg.InReplyTo = original.MessageId;
                    foreach (var r in original.References) msg.References.Add(r);
                    msg.References.Add(original.MessageId);
                }
                await f.StoreAsync(new UniqueId(ru), new StoreFlagsRequest(StoreAction.Add, MessageFlags.Answered) { Silent = true }, ct);
            }
        }

        var body = new BodyBuilder { HtmlBody = input.Html, TextBody = HtmlToText(input.Html) };
        long total = 0;
        foreach (var a in input.Attachments ?? new())
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(a.Data); } catch { throw new CollabException(400, $"{a.Name} couldn't be read."); }
            total += bytes.Length;
            if (total > 25L * 1024 * 1024) throw new CollabException(413, "Attachments are limited to 25 MB in all.");
            body.Attachments.Add(string.IsNullOrWhiteSpace(a.Name) ? "attachment" : a.Name, bytes, ContentType.TryParse(a.ContentType ?? "application/octet-stream", out var t) ? t : new ContentType("application", "octet-stream"));
        }
        if (original != null)
        {
            var quoted = original.HtmlBody ?? System.Net.WebUtility.HtmlEncode(original.TextBody ?? "").Replace("\n", "<br>");
            var head = $"On {original.Date:ddd d MMM yyyy HH:mm}, {System.Net.WebUtility.HtmlEncode(original.From.ToString())} wrote:";
            body.HtmlBody += input.Mode == "forward"
                ? $"<br><br>---------- Forwarded message ----------<br>{System.Net.WebUtility.HtmlEncode(original.From.ToString())}<br>{System.Net.WebUtility.HtmlEncode(original.Subject ?? "")}<br><br>{quoted}"
                : $"<br><br><div>{head}</div><blockquote style=\"margin:0 0 0 .8ex;border-left:2px solid #ccc;padding-left:1ex\">{quoted}</blockquote>";
            if (input.Mode == "forward")
                foreach (var a in original.Attachments) body.Attachments.Add(a);
        }
        msg.Body = body.ToMessageBody();

        var external = msg.To.Mailboxes.Concat(msg.Cc.Mailboxes).Concat(msg.Bcc.Mailboxes).Where(a => !a.Address.EndsWith("@" + Domain, StringComparison.OrdinalIgnoreCase)).ToList();
        var deliverExternal = string.Equals(C("DeliverExternal"), "true", StringComparison.OrdinalIgnoreCase);
        using (var smtp = await SmtpAsync(address, ct))
        {
            if (!deliverExternal && external.Count > 0)
            {
                var local = msg.To.Mailboxes.Concat(msg.Cc.Mailboxes).Concat(msg.Bcc.Mailboxes).Except(external).ToList();
                if (local.Count > 0) await smtp.SendAsync(msg, new MailboxAddress(name ?? "", address), local, ct);
            }
            else await smtp.SendAsync(msg, ct);
            await smtp.DisconnectAsync(true, ct);
        }
        await NotifyDeliveredAsync(companyId, msg, ct);
        var sent = await RoleFolderAsync(imap, "sent", ct);
        if (sent != null) await sent.AppendAsync(msg, MessageFlags.Seen, ct);
        await imap.DisconnectAsync(true, ct);
        // after the Sent copy is kept; mail the system writes (notices, reports) wakes nobody
        if (!input.Automated && _services.GetService<Agents.AgentEventService>() is { } agentEvents)
            await agentEvents.OnMailAsync(companyId, userId,
                msg.To.Mailboxes.Concat(msg.Cc.Mailboxes).Concat(msg.Bcc.Mailboxes).Select(a => a.Address), msg.MessageId, msg.Subject, HtmlToText(input.Html));
        return new
        {
            ok = true,
            note = !deliverExternal && external.Count > 0
                ? $"Not delivered to {string.Join(", ", external.Select(e => e.Address))}: this server only sends within {Domain}."
                : null,
        };
    }

    /// <summary>"Describe your message": Claude writes the email (HTML), in the person's voice, signed with their name.</summary>
    public async Task<object> DraftAsync(long companyId, long userId, CollabDraftInput input, CancellationToken ct)
    {
        var prompt = (input.Prompt ?? "").Trim();
        if (prompt.Length == 0) throw new CollabException(400, "Describe the message you want.");
        var name = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Write an email for the sender below. Clear, friendly and brief; plain business English; no subject line, no placeholders like [Name].");
        sb.AppendLine("Return only the body as simple HTML (<p>, <ul><li>, <b>), ending with a short sign-off and the sender's first name.");
        sb.AppendLine($"Sender: {name}");
        if (input.To is { Count: > 0 }) sb.AppendLine($"To: {string.Join(", ", input.To)}");
        if (!string.IsNullOrWhiteSpace(input.Subject)) sb.AppendLine($"Subject: {input.Subject}");
        if (input.ReplyUid is uint ru && !string.IsNullOrEmpty(input.ReplyFolder))
        {
            var address = await RequireAddressAsync(companyId, userId, ct);
            using var c = await ImapAsync(address, ct);
            var f = await FolderAsync(c, input.ReplyFolder, ct);
            await f.OpenAsync(FolderAccess.ReadOnly, ct);
            var original = await f.GetMessageAsync(new UniqueId(ru), ct);
            var text = original.TextBody ?? HtmlToText(original.HtmlBody ?? "");
            sb.AppendLine($"\nThis replies to an email from {original.From}:\nSubject: {original.Subject}\n{(text.Length > 6000 ? text[..6000] : text)}");
        }
        if (!string.IsNullOrWhiteSpace(input.Current)) sb.AppendLine($"\nWhat the sender has written so far (keep its intent):\n{HtmlToText(input.Current)}");
        sb.AppendLine($"\nWhat the sender wants to say: {prompt}");
        var ai = _services.GetRequiredService<ValuePulse.Backend.Connectors.AI.OpenAIService>();
        var html = await ai.GetChatCompletionAsync(sb.ToString(), new ValuePulse.Backend.Connectors.AI.AiModelRequestContext
        {
            CompanyId = companyId, UserId = userId, ComponentId = "collab-mail", ComponentName = "CollabIQ Mail Writer", TierKey = "tier3", MaxTokens = 1200,
        }, ct);
        html = html.Trim();
        if (html.StartsWith("```")) html = Regex.Replace(html, @"^```\w*\s*|\s*```$", "");
        if (!html.Contains('<')) html = string.Join("", html.Split("\n\n").Select(p => $"<p>{System.Net.WebUtility.HtmlEncode(p).Replace("\n", "<br>")}</p>"));
        return new { html };
    }

    /// <summary>
    /// "Catch me up": the unread inbox (or the last two days when everything is read) read by PulseIQ — a headline,
    /// a short summary and, per email, the gist and the one thing to do (reply, schedule, read, FYI).
    /// </summary>
    public async Task<object> CatchUpAsync(long companyId, long userId, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        var name = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "";
        var rows = new List<(uint Uid, string From, string Subject, string Preview, DateTimeOffset Date, bool Seen, string Thread)>();
        using (var c = await ImapAsync(address, ct))
        {
            await c.Inbox.OpenAsync(FolderAccess.ReadOnly, ct);
            var ids = (await c.Inbox.SearchAsync(SearchQuery.NotSeen, ct)).ToList();
            var unread = ids.Count;
            if (ids.Count == 0) ids = (await c.Inbox.SearchAsync(SearchQuery.DeliveredAfter(DateTime.Now.AddDays(-2)), ct)).ToList();
            var got = (await c.Inbox.FetchAsync(ids.TakeLast(15).ToList(), MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.PreviewText | MessageSummaryItems.Flags | MessageSummaryItems.References, ct)).ToList();
            var threads = ThreadKeys(got.Select(RefOf).ToList());
            for (var i = 0; i < got.Count; i++)
            {
                var m = got[i];
                // the brief reads the email itself, not the ~200-character preview (which cuts the ask off); bounded per
                // email so 15 long threads can't blow the prompt
                var text = System.Net.WebUtility.HtmlDecode(m.PreviewText ?? "");
                try
                {
                    var full = await c.Inbox.GetMessageAsync(m.UniqueId, ct);
                    var body = full.TextBody ?? (full.HtmlBody == null ? null : Regex.Replace(Regex.Replace(full.HtmlBody, @"<(style|script)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase), "<[^>]+>", " "));
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        body = System.Net.WebUtility.HtmlDecode(body);
                        // drop the quoted earlier messages ("On … wrote:" and "> " lines): the newest message is what's new
                        var cut = Regex.Match(body, @"\n\s*On .{0,200}wrote:\s*\n", RegexOptions.Singleline);
                        if (cut.Success) body = body[..cut.Index];
                        body = string.Join("\n", body.Split('\n').Where(l => !l.TrimStart().StartsWith('>')));
                        text = Regex.Replace(body, @"[ \t\r]+", " ").Replace("\n \n", "\n").Trim();
                        text = Regex.Replace(text, @"\n{3,}", "\n\n");
                    }
                }
                catch (Exception ex) { _log.LogDebug("Catch-up body read failed: {Message}", ex.Message); }
                rows.Add((m.UniqueId.Id, m.Envelope.From?.ToString() ?? "", m.Envelope.Subject ?? "", text, m.Envelope.Date ?? DateTimeOffset.Now, m.Flags?.HasFlag(MessageFlags.Seen) == true, threads[i]));
            }
            await c.DisconnectAsync(true, ct);
        }
        if (rows.Count == 0) return new { headline = "Inbox zero. Nothing new in the last two days.", summary = "", items = Array.Empty<object>(), count = 0 };
        // one entry per conversation: the newest message (an updated invite replaces the original, a reply its thread)
        rows = rows.GroupBy(r => r.Thread).Select(g => g.OrderByDescending(r => r.Date).First() with { Preview = g.Count() > 1 ? $"[{g.Count()} messages in this conversation; earlier ones are superseded] " + g.OrderByDescending(r => r.Date).First().Preview : g.First().Preview }).ToList();
        var sb = new System.Text.StringBuilder(CollabAi.Voice);
        sb.AppendLine($"\n{name}'s inbox — {(rows.All(r => r.Seen) ? "nothing unread; these are the last two days" : "unread emails")}. Brief them.");
        sb.AppendLine("Shape: {\"headline\": \"one line, what matters most\", \"summary\": \"2-3 sentences\", \"items\": [{\"uid\": number, \"gist\": \"what it says, one sentence\", \"action\": \"reply|schedule|read|fyi\", \"why\": \"why that action, a few words\", \"urgency\": \"high|normal|low\"}]}");
        sb.AppendLine("Order items by urgency. \"schedule\" when the email asks to meet or walk through something; invitations are \"fyi\" unless they need an answer.");
        foreach (var r in rows.OrderByDescending(r => r.Date))
            sb.AppendLine($"\n[uid {r.Uid}] From: {r.From} · {r.Date:ddd MMM d HH:mm}\nSubject: {r.Subject}\n{CollabAi.Clip(r.Preview, 1500)}");
        var json = await CollabAi.JsonAsync(_services, companyId, userId, sb.ToString(), 1500, ct);
        return new { brief = json, count = rows.Count, unread = rows.Count(r => !r.Seen) };
    }

    /// <summary>For PulseIQ's "Needs your attention": unread inbox email from people (not invitations or automatic
    /// mail), the newest message per conversation.</summary>
    public async Task<List<(uint Uid, string From, string Subject, string Preview, DateTime Date)>> UnreadFromPeopleAsync(long companyId, long userId, CancellationToken ct)
    {
        var address = await _db.CollabMailboxes.Where(x => x.UserId == userId && x.CompanyId == companyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
        if (address == null) return new();
        using var c = await ImapAsync(address, ct);
        await c.Inbox.OpenAsync(FolderAccess.ReadOnly, ct);
        var ids = (await c.Inbox.SearchAsync(SearchQuery.NotSeen, ct)).TakeLast(30).ToList();
        var rows = new List<(uint, string, string, string, DateTime, string Thread)>();
        if (ids.Count > 0)
        {
            var got = (await c.Inbox.FetchAsync(ids, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.PreviewText | MessageSummaryItems.Headers | MessageSummaryItems.References, ct)).ToList();
            var threads = ThreadKeys(got.Select(RefOf).ToList());
            for (var i = 0; i < got.Count; i++)
            {
                var m = got[i];
                var from = m.Envelope.From.Mailboxes.FirstOrDefault();
                if (from == null || Regex.IsMatch(from.Address, @"^(collab|no-?reply|notifications?|mailer-daemon|postmaster)@", RegexOptions.IgnoreCase)) continue;
                if (m.Headers?["Content-Type"]?.Contains("calendar", StringComparison.OrdinalIgnoreCase) == true || Regex.IsMatch(m.Envelope.Subject ?? "", @"^(updated invitation|invitation|cancelled|accepted|declined)\s*:", RegexOptions.IgnoreCase)) continue;
                rows.Add((m.UniqueId.Id, string.IsNullOrEmpty(from.Name) ? from.Address : from.Name, m.Envelope.Subject ?? "", System.Net.WebUtility.HtmlDecode(m.PreviewText ?? ""), (m.Envelope.Date ?? DateTimeOffset.UtcNow).UtcDateTime, threads[i]));
            }
        }
        await c.DisconnectAsync(true, ct);
        return rows.GroupBy(r => r.Thread).Select(g => g.OrderByDescending(r => r.Item5).First()).OrderByDescending(r => r.Item5)
            .Select(r => (r.Item1, r.Item2, r.Item3, r.Item4, r.Item5)).ToList();
    }

    /// <summary>Three reply ideas for an email ("Sounds good", "Propose Tuesday"…): a label and what to write.</summary>
    public async Task<object> ReplyIdeasAsync(long companyId, long userId, string? folder, uint uid, CancellationToken ct)
    {
        var address = await RequireAddressAsync(companyId, userId, ct);
        MimeMessage msg;
        using (var c = await ImapAsync(address, ct))
        {
            var f = await FolderAsync(c, folder, ct);
            await f.OpenAsync(FolderAccess.ReadOnly, ct);
            msg = await f.GetMessageAsync(new UniqueId(uid), ct);
            await c.DisconnectAsync(true, ct);
        }
        var text = msg.TextBody ?? HtmlToText(msg.HtmlBody ?? "");
        var prompt = $"{CollabAi.Voice}\nSuggest three different short replies to this email, the way a busy person answers. " +
                     "Shape: {\"replies\": [{\"label\": \"2-4 words for a button\", \"prompt\": \"what the reply should say, one sentence, as an instruction\"}]}\n" +
                     $"From: {msg.From}\nSubject: {msg.Subject}\n{CollabAi.Clip(text, 4000)}";
        return await CollabAi.JsonAsync(_services, companyId, userId, prompt, 500, ct);
    }

    /// <summary>Recent emails with these people (for meeting prep): subject, sender, preview.</summary>
    public async Task<List<string>> RecentWithAsync(long companyId, long userId, IEnumerable<string> people, int days, CancellationToken ct)
    {
        var address = await _db.CollabMailboxes.Where(x => x.UserId == userId && x.CompanyId == companyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
        var list = people.Where(x => !string.IsNullOrWhiteSpace(x) && !x.Equals(address, StringComparison.OrdinalIgnoreCase)).Distinct().Take(8).ToList();
        if (address == null || list.Count == 0) return new();
        var output = new List<string>();
        using var c = await ImapAsync(address, ct);
        foreach (var folder in new[] { c.Inbox, await RoleFolderAsync(c, "sent", ct) })
        {
            if (folder == null) continue;
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);
            SearchQuery who = SearchQuery.FromContains(list[0]).Or(SearchQuery.ToContains(list[0]));
            foreach (var p in list.Skip(1)) who = who.Or(SearchQuery.FromContains(p)).Or(SearchQuery.ToContains(p));
            var ids = (await folder.SearchAsync(SearchQuery.DeliveredAfter(DateTime.Now.AddDays(-days)).And(who), ct)).TakeLast(6).ToList();
            if (ids.Count == 0) continue;
            foreach (var m in await folder.FetchAsync(ids, MessageSummaryItems.Envelope | MessageSummaryItems.PreviewText, ct))
                output.Add($"Email {m.Envelope.Date:MMM d} from {m.Envelope.From} — {m.Envelope.Subject}: {CollabAi.Clip(System.Net.WebUtility.HtmlDecode(m.PreviewText ?? ""), 300)}");
        }
        await c.DisconnectAsync(true, ct);
        return output;
    }

    /// <summary>An attachment kept in WorkIQ (CollabIQ / Mail attachments), to share, edit or use as a source.</summary>
    public async Task<object> SaveAttachmentAsync(long companyId, long userId, string? folder, uint uid, int index, CancellationToken ct)
    {
        var (content, name, type) = await AttachmentAsync(companyId, userId, folder, uid, index, ct);
        var files = _services.GetRequiredService<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>();
        var target = await CollabFolders.GetAsync(_db, files, companyId, userId, CollabFolders.Mail, ct);
        await using (content)
        {
            var saved = await files.CreateFileAsync(companyId, userId, target, name, content, ct, null, type);
            return new { id = saved.Id, name = saved.Name };
        }
    }

    private static List<MailboxAddress> Parse(IEnumerable<string> raw)
    {
        var list = new List<MailboxAddress>();
        foreach (var r in raw.SelectMany(x => x.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)))
        {
            var (name, email) = CollabService.ParseAddress(r);
            if (email == null) throw new CollabException(400, $"\"{r.Trim()}\" isn't an email address.");
            list.Add(new MailboxAddress(name ?? "", email));
        }
        return list;
    }

    private static string HtmlToText(string html)
    {
        var t = Regex.Replace(html ?? "", @"<(br|/p|/div|/li|/h\d)\s*/?>", "\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, "<[^>]+>", "");
        return System.Net.WebUtility.HtmlDecode(t).Trim();
    }

    private static string? IcsValue(string ics, string name)
    {
        var unfolded = Regex.Replace(ics, @"\r?\n[ \t]", "");
        var m = Regex.Match(unfolded, $@"^{name}(;[^:\r\n]*)?:(.*)$", RegexOptions.Multiline);
        return m.Success ? m.Groups[2].Value.Trim().Replace("\\n", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\") : null;
    }

    internal static DateTime? IcsDate(string? v)
    {
        if (string.IsNullOrEmpty(v)) return null;
        var fmt = v.EndsWith("Z") ? "yyyyMMdd'T'HHmmss'Z'" : v.Length == 8 ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss";
        return DateTime.TryParseExact(v, fmt, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d)
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
    }
}

/// <summary>Brings snoozed emails back to the inbox when their time comes (checks every minute).</summary>
public sealed class CollabSnoozeWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CollabSnoozeWorker> _log;
    public CollabSnoozeWorker(IServiceScopeFactory scopes, ILogger<CollabSnoozeWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stop);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var cfg = scope.ServiceProvider.GetRequiredService<IConfiguration>();
                if (!string.IsNullOrEmpty(cfg["Collab:ImapHost"]))
                {
                    var n = await scope.ServiceProvider.GetRequiredService<CollabMailService>().WakeSnoozedAsync(stop);
                    if (n > 0) _log.LogInformation("CollabIQ: {Count} snoozed email(s) back in the inbox", n);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "CollabIQ snooze check failed"); }
            await Task.Delay(TimeSpan.FromMinutes(1), stop);
        }
    }
}
