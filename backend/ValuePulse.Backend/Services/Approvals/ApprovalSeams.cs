using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Approvals;

/// <summary>What the approval rules need to know about an account.</summary>
public sealed record ApprovalPerson(long Id, string Name, string Kind, bool Active, bool CanRequest, bool CanDecide, IReadOnlyList<long> RoleIds)
{
    /// <summary>A real, active person: never an integration or a support visit.</summary>
    public bool IsPerson => Kind == "person" && Active;
}

public interface IApprovalPeople
{
    /// <summary>The company's accounts (or only those listed) with their effective approval permissions.</summary>
    Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null);
}

public interface IApprovalNotifier
{
    /// <returns>null when sent, otherwise why not.</returns>
    Task<string?> ChatAsync(long companyId, long fromUserId, long toUserId, string text, CancellationToken ct);
    Task<string?> MailAsync(long companyId, long fromUserId, long toUserId, string subject, string intro, string link, CancellationToken ct);
}

public sealed record EvidenceState(bool CanOpen, string? Url, string? Name);

public interface IApprovalEvidence
{
    /// <summary>Whether the item exists in this company (checked when the request is made).</summary>
    Task<bool> ExistsAsync(long companyId, string type, string reference, CancellationToken ct);
    /// <summary>With the viewer's own access; name and url are null when they can't open it.</summary>
    Task<EvidenceState> CheckAsync(long companyId, ClaimsPrincipal viewer, long viewerId, string type, string reference, CancellationToken ct);
}

public sealed class ApprovalPeople : IApprovalPeople
{
    private readonly AppDbContext _db;
    private readonly EffectiveAccessService _access;
    public ApprovalPeople(AppDbContext db, EffectiveAccessService access) { _db = db; _access = access; }

    public async Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null)
    {
        var ids = only?.Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && (ids == null || ids.Contains(u.Id)))
            .Select(u => new { u.Id, u.Name, u.Kind, u.Status, u.RoleId }).ToListAsync();
        var access = await _access.ForCompanyAsync(companyId, users.Select(u => u.Id));
        return users.ToDictionary(u => u.Id, u => Map(u.Id, u.Name, u.Kind, u.Status, u.RoleId, access.GetValueOrDefault(u.Id)));
    }

    /// <summary>An account and its effective access, as the approval rules see it.</summary>
    public static ApprovalPerson Map(long id, string? name, string? kind, string? status, long roleId, EffectiveAccess? ea) =>
        new(id, name ?? "", kind ?? "person", status == "active",
            ea?.Has("approvals", "request") == true, ea?.Has("approvals", "decide") == true,
            ea?.Roles.Select(r => r.Role.Id).ToList() ?? new List<long> { roleId });
}

/// <summary>A CollabIQ direct message and a CollabIQ mail, both carrying a link only.</summary>
public sealed class ApprovalNotifier : IApprovalNotifier
{
    private readonly CollabChatService _chat;
    private readonly CollabMailService _mail;
    private readonly ILogger<ApprovalNotifier> _log;
    public ApprovalNotifier(CollabChatService chat, CollabMailService mail, ILogger<ApprovalNotifier> log) { _chat = chat; _mail = mail; _log = log; }

    public async Task<string?> ChatAsync(long companyId, long fromUserId, long toUserId, string text, CancellationToken ct)
    {
        try
        {
            var dm = await _chat.DirectAsync(companyId, fromUserId, new() { toUserId }, ct);
            var channel = JsonSerializer.SerializeToElement(dm).GetProperty("id").GetGuid();
            await _chat.PostAsync(companyId, fromUserId, channel, new CollabPostInput { Body = text }, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Approvals: chat notice to {User} not sent: {Message}", toUserId, ex.Message);
            return "CollabIQ chat couldn't deliver it.";
        }
    }

    public async Task<string?> MailAsync(long companyId, long fromUserId, long toUserId, string subject, string intro, string link, CancellationToken ct)
    {
        try
        {
            var to = await _mail.AddressAsync(companyId, toUserId, ct);
            if (to == null) { await _mail.MailboxAsync(companyId, toUserId, true, null, ct); to = await _mail.AddressAsync(companyId, toUserId, ct); }
            if (await _mail.AddressAsync(companyId, fromUserId, ct) == null) await _mail.MailboxAsync(companyId, fromUserId, true, null, ct);
            if (to == null) return "CollabIQ mail isn't set up.";
            var html = $"<p>{WebUtility.HtmlEncode(intro)}</p><p><a href=\"{WebUtility.HtmlEncode(link)}\">Open the request</a></p>";
            await _mail.SendAsync(companyId, fromUserId, new CollabSendInput { To = new() { to }, Subject = subject, Html = html }, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Approvals: mail to {User} not sent: {Message}", toUserId, ex.Message);
            return "The mail service couldn't deliver it.";
        }
    }
}

public sealed class ApprovalEvidence : IApprovalEvidence
{
    private readonly AppDbContext _db;
    private readonly WorkIqService _files;
    private readonly WikiService _wiki;
    private readonly IResourceAccessEvaluator _access;
    public ApprovalEvidence(AppDbContext db, WorkIqService files, WikiService wiki, IResourceAccessEvaluator access)
    { _db = db; _files = files; _wiki = wiki; _access = access; }

    public async Task<bool> ExistsAsync(long companyId, string type, string reference, CancellationToken ct) => type switch
    {
        "file" => Guid.TryParse(reference, out var f) && await _db.WorkIqFiles.AnyAsync(x => x.Id == f && x.CompanyId == companyId, ct),
        "product" => long.TryParse(reference, out var p) && await _db.Products.AnyAsync(x => x.Id == p && x.CompanyId == companyId, ct),
        "page" => long.TryParse(reference, out var w) && await _db.WikiPages.AnyAsync(x => x.Id == w && x.Space!.CompanyId == companyId, ct),
        "link" => Uri.TryCreate(reference, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps,
        _ => false,
    };

    public async Task<EvidenceState> CheckAsync(long companyId, ClaimsPrincipal viewer, long viewerId, string type, string reference, CancellationToken ct)
    {
        var no = new EvidenceState(false, null, null);
        if (!await ExistsAsync(companyId, type, reference, ct)) return no;
        try
        {
            switch (type)
            {
                case "file":
                    var id = Guid.Parse(reference);
                    await _files.RequireAsync(companyId, viewerId, id, 1, ct);
                    var name = await _db.WorkIqFiles.Where(x => x.Id == id).Select(x => x.Name).FirstAsync(ct);
                    return new(true, $"/workiq/file/{id}", name);
                case "product":
                    var pid = long.Parse(reference);
                    if (!await _access.HasProductPermissionAsync(pid, "productDetailsRead", viewer, ct)) return no;
                    return new(true, $"/products/{pid}", await _db.Products.Where(x => x.Id == pid).Select(x => x.Name).FirstAsync(ct));
                case "page":
                    var page = await _wiki.GetPageAsync(companyId, viewerId, false, long.Parse(reference), ct);
                    return new(true, $"/workiq/wiki/page/{reference}", page.Title);
                default:
                    return new(true, reference, null);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return no; }   // no access reveals nothing
    }
}
