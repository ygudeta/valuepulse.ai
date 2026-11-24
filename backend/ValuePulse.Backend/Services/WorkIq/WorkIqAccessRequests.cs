using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// Access requests ("Request access" / "Request edit access") kept until the owner answers them, like Drive's: the owner
/// sees them in WorkIQ and in the file's sharing dialog, approves (shares with the asked or a chosen role) or denies, and
/// the requester gets an email either way. One pending request per person and file (a new one replaces the old).
/// </summary>
public sealed class WorkIqAccessRequests
{
    private readonly AppDbContext _db;
    private readonly WorkIqService _svc;
    private readonly WorkIqNotify _notify;

    public WorkIqAccessRequests(AppDbContext db, WorkIqService svc, WorkIqNotify notify) { _db = db; _svc = svc; _notify = notify; }

    public sealed class RequestDto
    {
        public Guid Id { get; set; }
        public Guid FileId { get; set; }
        public string FileName { get; set; } = "";
        public string FileKind { get; set; } = "";
        public long RequesterId { get; set; }
        public string Name { get; set; } = "";
        public string Email { get; set; } = "";
        public string Role { get; set; } = "";
        /// <summary>What they have now (through a share or a folder), "" for none.</summary>
        public string Current { get; set; } = "";
        public string? Message { get; set; }
        public DateTime CreatedDate { get; set; }
    }

    public async Task RecordAsync(long companyId, long requesterId, Guid fileId, string role, string? message, CancellationToken ct)
    {
        var r = await _db.WorkIqAccessRequests.FirstOrDefaultAsync(x => x.FileId == fileId && x.RequesterId == requesterId && x.Status == "pending", ct);
        if (r == null) _db.WorkIqAccessRequests.Add(r = new WorkIqAccessRequestDb { Id = Guid.NewGuid(), CompanyId = companyId, FileId = fileId, RequesterId = requesterId });
        r.Role = role; r.Message = string.IsNullOrWhiteSpace(message) ? null : message; r.CreatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Pending requests on files the person owns (one file, or all of them).</summary>
    public async Task<List<RequestDto>> PendingForOwnerAsync(long companyId, long ownerId, Guid? fileId, CancellationToken ct)
    {
        var rows = await (from r in _db.WorkIqAccessRequests.AsNoTracking()
                          join f in _db.WorkIqFiles.AsNoTracking() on r.FileId equals f.Id
                          join u in _db.Users.AsNoTracking() on r.RequesterId equals u.Id
                          where r.CompanyId == companyId && r.Status == "pending" && f.OwnerUserId == ownerId && f.TrashedAt == null
                                && (fileId == null || r.FileId == fileId)
                          orderby r.CreatedDate descending
                          select new RequestDto
                          {
                              Id = r.Id, FileId = f.Id, FileName = f.Name, FileKind = f.Kind, RequesterId = u.Id, Name = u.Name, Email = u.Email,
                              Role = r.Role, Message = r.Message, CreatedDate = r.CreatedDate,
                          }).Take(200).ToListAsync(ct);
        foreach (var r in rows)
        {
            var entry = (await _svc.AccessListAsync(companyId, ownerId, r.FileId, ct)).FirstOrDefault(e => e.TeamKey == null && e.UserId == r.RequesterId);
            r.Current = entry?.Role ?? "";
        }
        // already has what they asked for (e.g. shared another way): nothing left to decide
        return rows.Where(r => WorkIqService.Rank(r.Current) < WorkIqService.Rank(r.Role)).ToList();
    }

    /// <summary>Approve or deny. Approving never lowers what the person already has on the file.</summary>
    public async Task<object> DecideAsync(long companyId, long ownerId, Guid requestId, bool approve, string? role, string? message, CancellationToken ct)
    {
        var r = await _db.WorkIqAccessRequests.FirstOrDefaultAsync(x => x.Id == requestId && x.CompanyId == companyId, ct)
                ?? throw new WorkIqException(404, "Request not found.");
        await _svc.RequireAsync(companyId, ownerId, r.FileId, WorkIqService.Owner, ct);
        if (r.Status != "pending") throw new WorkIqException(409, r.Status == "approved" ? "This request was already approved." : "This request was already declined.");
        string? emailed;
        if (approve)
        {
            var give = role is "viewer" or "commenter" or "editor" ? role : r.Role;
            var direct = await _db.WorkIqShares.AsNoTracking().FirstOrDefaultAsync(x => x.FileId == r.FileId && x.TeamKey == null && x.UserId == r.RequesterId, ct);
            if (WorkIqService.Rank(direct?.Role) < WorkIqService.Rank(give))
                await _svc.SetShareAsync(companyId, ownerId, r.FileId, r.RequesterId, give, ct);
            r.Role = give;
            emailed = await _notify.SharedAsync(companyId, ownerId, r.RequesterId, r.FileId, give, message, ct);
        }
        else emailed = await _notify.DeclinedAsync(companyId, ownerId, r.RequesterId, r.FileId, message, ct);
        r.Status = approve ? "approved" : "denied";
        r.DecidedBy = ownerId; r.DecidedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new { status = r.Status, role = r.Role, emailed = emailed == null, reason = emailed };
    }

    /// <summary>The owner shared with the person another way: their pending request on the file is answered.</summary>
    public async Task CloseAsync(long companyId, Guid fileId, long requesterId, long ownerId, CancellationToken ct) =>
        await _db.WorkIqAccessRequests.Where(x => x.CompanyId == companyId && x.FileId == fileId && x.RequesterId == requesterId && x.Status == "pending")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "approved").SetProperty(x => x.DecidedBy, ownerId).SetProperty(x => x.DecidedAt, DateTime.UtcNow), ct);
}
