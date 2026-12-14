using System.Net;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// WorkIQ emails through CollabIQ mail (like Drive's): "X shared a document with you" when someone is given access (with
/// the role, an optional message and an Open button), and "X asks for edit access" to the owner (with a Share link that
/// opens the sharing dialog). Sent from the sender's own CollabIQ mailbox to the recipient's (both created on first use).
/// Best effort: sharing never fails because a notice couldn't be sent; the caller is told whether it went.
/// </summary>
public sealed class WorkIqNotify
{
    private readonly AppDbContext _db;
    private readonly CollabMailService _mail;
    private readonly IConfiguration _cfg;
    private readonly ILogger<WorkIqNotify> _log;

    public WorkIqNotify(AppDbContext db, CollabMailService mail, IConfiguration cfg, ILogger<WorkIqNotify> log)
    { _db = db; _mail = mail; _cfg = cfg; _log = log; }

    private string App => (_cfg["Collab:AppUrl"] ?? "").TrimEnd('/');
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Verb(string role) => role switch { "editor" => "edit", "commenter" => "comment on", "owner" => "own", _ => "view" };
    private static string Noun(string kind, string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return kind == "folder" ? "folder" : ext switch { ".xlsx" or ".csv" => "spreadsheet", ".pptx" => "presentation", ".pdf" => "PDF", _ => "document" };
    }
    private static string Icon(string kind, string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        var (bg, label) = kind == "folder" ? ("#5f6368", "▣") : ext switch { ".xlsx" or ".csv" => ("#188038", "X"), ".pptx" => ("#e37400", "P"), ".pdf" => ("#d93025", "PDF"), _ => ("#1a73e8", "W") };
        return $"<span style=\"display:inline-block;min-width:22px;height:22px;line-height:22px;border-radius:4px;background:{bg};color:#fff;font:700 11px Arial;text-align:center;padding:0 3px;vertical-align:middle\">{label}</span>";
    }

    private async Task<string?> MailboxOfAsync(long companyId, long userId, CancellationToken ct)
    {
        var a = await _mail.AddressAsync(companyId, userId, ct);
        if (a != null) return a;
        await _mail.MailboxAsync(companyId, userId, true, null, ct);   // created on first use
        return await _mail.AddressAsync(companyId, userId, ct);
    }

    private static string Card(string headline, string intro, string fileIcon, string fileName, string? message, string button, string href) =>
        "<div style=\"font-family:Arial,Helvetica,sans-serif;color:#202124;max-width:560px;margin:0 auto;border:1px solid #dadce0;border-radius:8px;padding:28px 32px\">"
        + $"<h2 style=\"font-weight:400;font-size:24px;margin:0 0 18px\">{headline}</h2>"
        + $"<p style=\"font-size:14px;line-height:20px;margin:0 0 18px\">{intro}</p>"
        + (string.IsNullOrWhiteSpace(message) ? "" : $"<blockquote style=\"margin:0 0 18px;padding:10px 14px;background:#f1f3f4;border-radius:6px;font-size:14px;white-space:pre-wrap\">{E(message)}</blockquote>")
        + $"<div style=\"border:1px solid #dadce0;border-radius:6px;padding:12px 14px;margin:0 0 20px;font-size:14px\">{fileIcon} <span style=\"vertical-align:middle;margin-left:6px\">{E(fileName)}</span></div>"
        + $"<a href=\"{E(href)}\" style=\"display:inline-block;background:#1a73e8;color:#fff;text-decoration:none;padding:9px 24px;border-radius:4px;font-size:14px;font-weight:500\">{button}</a>"
        + "<p style=\"color:#5f6368;font-size:12px;margin:22px 0 0\">Sent by WorkIQ in ValuePulse.</p></div>";

    /// <summary>"X shared a document with you". Returns null when sent, otherwise why not.</summary>
    public async Task<string?> SharedAsync(long companyId, long fromUserId, long toUserId, Guid fileId, string role, string? message, CancellationToken ct)
    {
        try
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId && x.CompanyId == companyId, ct);
            var from = await _db.Users.AsNoTracking().Where(u => u.Id == fromUserId).Select(u => new { u.Name }).FirstOrDefaultAsync(ct);
            if (f == null || from == null) return "The file or person wasn't found.";
            var fromAddress = await MailboxOfAsync(companyId, fromUserId, ct);
            var toAddress = await MailboxOfAsync(companyId, toUserId, ct);
            if (fromAddress == null || toAddress == null) return "CollabIQ mail isn't set up.";
            var noun = Noun(f.Kind, f.Name);
            var html = Card($"{E(from.Name)} shared a {noun}",
                $"{E(from.Name)} ({E(fromAddress)}) has invited you to <b>{Verb(role)}</b> the following {noun}:",
                Icon(f.Kind, f.Name), f.Name, message, "Open", $"{App}/workiq/file/{f.Id}");
            await _mail.SendAsync(companyId, fromUserId, new CollabSendInput { Automated = true,To = new() { toAddress }, Subject = $"{(f.Kind == "folder" ? "Folder" : char.ToUpper(noun[0]) + noun[1..])} shared with you: \"{f.Name}\"", Html = html }, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("WorkIQ: share notice for {File} not sent: {Message}", fileId, ex.Message);
            return "The notification couldn't be sent.";
        }
    }

    /// <summary>"X asks for edit access" to the file's owner, with a link that opens the sharing dialog.</summary>
    public async Task<string?> AccessRequestedAsync(long companyId, long fromUserId, Guid fileId, string role, string? message, CancellationToken ct)
    {
        try
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId && x.CompanyId == companyId, ct);
            if (f == null) return "File not found.";
            var from = await _db.Users.AsNoTracking().Where(u => u.Id == fromUserId).Select(u => new { u.Name, u.Email }).FirstAsync(ct);
            var fromAddress = await MailboxOfAsync(companyId, fromUserId, ct);
            var ownerAddress = await MailboxOfAsync(companyId, f.OwnerUserId, ct);
            if (fromAddress == null || ownerAddress == null) return "CollabIQ mail isn't set up.";
            var noun = Noun(f.Kind, f.Name);
            var html = Card($"{E(from.Name)} is requesting access",
                $"{E(from.Name)} ({E(from.Email)}) is asking to <b>{Verb(role)}</b> the following {noun}. Open its sharing settings to add them:",
                Icon(f.Kind, f.Name), f.Name, message, "Open sharing settings", $"{App}/workiq/file/{f.Id}?share={fromUserId}&role={role}");
            await _mail.SendAsync(companyId, fromUserId, new CollabSendInput { Automated = true,To = new() { ownerAddress }, Subject = $"Share request for \"{f.Name}\"", Html = html }, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("WorkIQ: access request for {File} not sent: {Message}", fileId, ex.Message);
            return "The request couldn't be sent.";
        }
    }

    /// <summary>"Your request was declined" to the requester (the file's name only, no link to it).</summary>
    public async Task<string?> DeclinedAsync(long companyId, long ownerId, long toUserId, Guid fileId, string? message, CancellationToken ct)
    {
        try
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId && x.CompanyId == companyId, ct);
            var from = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => new { u.Name }).FirstOrDefaultAsync(ct);
            if (f == null || from == null) return "The file or person wasn't found.";
            var fromAddress = await MailboxOfAsync(companyId, ownerId, ct);
            var toAddress = await MailboxOfAsync(companyId, toUserId, ct);
            if (fromAddress == null || toAddress == null) return "CollabIQ mail isn't set up.";
            var noun = Noun(f.Kind, f.Name);
            var html = Card("Request declined",
                $"{E(from.Name)} declined your request to access this {noun}. You can ask again if you still need it.",
                Icon(f.Kind, f.Name), f.Name, message, "Open WorkIQ", $"{App}/workiq");
            await _mail.SendAsync(companyId, ownerId, new CollabSendInput { Automated = true,To = new() { toAddress }, Subject = $"Request declined: \"{f.Name}\"", Html = html }, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("WorkIQ: decline notice for {File} not sent: {Message}", fileId, ex.Message);
            return "The notification couldn't be sent.";
        }
    }

    /// <summary>A comment email (Docs style): who, what they said, the text it's about, and Open (to the comment).
    /// <paramref name="why"/>: mentioned | assigned | commented | replied.</summary>
    public async Task<string?> CommentAsync(long companyId, long fromUserId, long toUserId, Guid fileId, Guid threadId, string why,
        string? quote, string? threadText, string text, CancellationToken ct)
    {
        try
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId && x.CompanyId == companyId, ct);
            var from = await _db.Users.AsNoTracking().Where(u => u.Id == fromUserId).Select(u => new { u.Name }).FirstOrDefaultAsync(ct);
            if (f == null || from == null) return "The file or person wasn't found.";
            var fromAddress = await MailboxOfAsync(companyId, fromUserId, ct);
            var toAddress = await MailboxOfAsync(companyId, toUserId, ct);
            if (fromAddress == null || toAddress == null) return "CollabIQ mail isn't set up.";
            var noun = Noun(f.Kind, f.Name);
            var (headline, subject) = why switch
            {
                "assigned" => ($"{E(from.Name)} assigned you an action item", $"Action item assigned to you in \"{f.Name}\""),
                "mentioned" => ($"{E(from.Name)} mentioned you in a comment", $"You were mentioned in \"{f.Name}\""),
                "replied" => ($"{E(from.Name)} replied to a comment", $"New reply in \"{f.Name}\""),
                _ => ($"{E(from.Name)} commented on your {noun}", $"New comment in \"{f.Name}\""),
            };
            var body = new System.Text.StringBuilder();
            body.Append("<div style=\"font-family:Arial,Helvetica,sans-serif;color:#202124;max-width:560px;margin:0 auto;border:1px solid #dadce0;border-radius:8px;padding:28px 32px\">");
            body.Append($"<h2 style=\"font-weight:400;font-size:22px;margin:0 0 18px\">{headline}</h2>");
            body.Append($"<div style=\"border:1px solid #dadce0;border-radius:6px;padding:12px 14px;margin:0 0 16px;font-size:14px\">{Icon(f.Kind, f.Name)} <span style=\"vertical-align:middle;margin-left:6px\">{E(f.Name)}</span></div>");
            if (!string.IsNullOrWhiteSpace(quote))
                body.Append($"<div style=\"border-left:3px solid #fbbc04;background:#fef7e0;padding:8px 12px;margin:0 0 14px;font-size:13px;color:#5f6368\">{E(quote.Length > 300 ? quote[..300] + "…" : quote)}</div>");
            if (!string.IsNullOrWhiteSpace(threadText) && why == "replied")
                body.Append($"<p style=\"font-size:13px;color:#5f6368;margin:0 0 10px;white-space:pre-wrap\">{E(threadText.Length > 400 ? threadText[..400] + "…" : threadText)}</p>");
            body.Append($"<div style=\"background:#f1f3f4;border-radius:8px;padding:12px 14px;margin:0 0 20px\"><b style=\"font-size:13px\">{E(from.Name)}</b><p style=\"font-size:14px;line-height:20px;margin:6px 0 0;white-space:pre-wrap\">{E(text)}</p></div>");
            body.Append($"<a href=\"{E(threadId == Guid.Empty ? $"{App}/workiq/file/{f.Id}" : $"{App}/workiq/file/{f.Id}?comment={threadId}")}\" style=\"display:inline-block;background:#1a73e8;color:#fff;text-decoration:none;padding:9px 24px;border-radius:4px;font-size:14px;font-weight:500\">{(why == "assigned" ? "Open action item" : "Open")}</a>");
            body.Append("<p style=\"color:#5f6368;font-size:12px;margin:22px 0 0\">You got this because of a comment in WorkIQ. Reply in the file.</p></div>");
            await _mail.SendAsync(companyId, fromUserId, new CollabSendInput { Automated = true,To = new() { toAddress }, Subject = subject, Html = body.ToString() }, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("WorkIQ: comment notice for {File} not sent: {Message}", fileId, ex.Message);
            return "The notification couldn't be sent.";
        }
    }

    /// <summary>File › Email collaborators: the sender's message to everyone who can open the file (Docs style).
    /// Returns how many got it.</summary>
    public async Task<int> CollaboratorsAsync(long companyId, long fromUserId, Guid fileId, IEnumerable<long> people, string subject, string message, CancellationToken ct)
    {
        var sent = 0;
        try
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId && x.CompanyId == companyId, ct);
            var from = await _db.Users.AsNoTracking().Where(u => u.Id == fromUserId).Select(u => new { u.Name }).FirstOrDefaultAsync(ct);
            if (f == null || from == null) return 0;
            var noun = Noun(f.Kind, f.Name);
            var html = Card(E(subject), $"{E(from.Name)} sent this to the people who work on the {noun}:", Icon(f.Kind, f.Name), f.Name, message, "Open", $"{App}/workiq/file/{f.Id}");
            foreach (var to in people.Distinct().Where(p => p != fromUserId))
            {
                var toAddress = await MailboxOfAsync(companyId, to, ct);
                if (toAddress == null) continue;
                await _mail.SendAsync(companyId, fromUserId, new CollabSendInput { Automated = true,To = new() { toAddress }, Subject = subject, Html = html }, ct);
                sent++;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning("WorkIQ: collaborator email for {File}: {Message}", fileId, ex.Message); }
        return sent;
    }
}
