using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

/// <summary>
/// Where CollabIQ keeps files in a person's WorkIQ: one main "CollabIQ" folder, organized by app.
///   CollabIQ / Recordings           videos
///   CollabIQ / Recordings / Media   audio for transcripts, camera bubble, thumbnails
///   CollabIQ / Meeting notes        Claude's notes (Word)
///   CollabIQ / Chat files           files and images posted in chat
///   CollabIQ / Mail attachments     attachments saved from mail
/// Older layouts ("CollabIQ Recordings", "CollabIQ Chat files" at the top) move in on first use.
/// </summary>
public static class CollabFolders
{
    public const string Main = "CollabIQ";
    public static readonly string[] Recordings = { Main, "Recordings" };
    public static readonly string[] Media = { Main, "Recordings", "Media" };
    public static readonly string[] Notes = { Main, "Meeting notes" };
    public static readonly string[] Chat = { Main, "Chat files" };
    public static readonly string[] Mail = { Main, "Mail attachments" };

    public static async Task<Guid> GetAsync(AppDbContext db, WorkIqService files, long companyId, long userId, string[] path, CancellationToken ct)
    {
        await TidyAsync(db, files, companyId, userId, ct);
        return await files.FolderPathAsync(companyId, userId, path, ct);
    }

    /// <summary>Moves the first CollabIQ layout into the main folder (once; nothing to do afterwards).</summary>
    private static async Task TidyAsync(AppDbContext db, WorkIqService files, long companyId, long userId, CancellationToken ct)
    {
        var legacy = await db.WorkIqFiles.Where(f => f.CompanyId == companyId && f.OwnerUserId == userId && f.ParentId == null && f.Kind == "folder" && f.TrashedAt == null
                && (f.Name == "CollabIQ Recordings" || f.Name == "CollabIQ Chat files")).ToListAsync(ct);
        if (legacy.Count == 0) return;
        var main = await files.FolderPathAsync(companyId, userId, new[] { Main }, ct);
        foreach (var f in legacy)
        {
            var name = f.Name == "CollabIQ Recordings" ? "Recordings" : "Chat files";
            // an existing folder of that name (created by the new layout) takes the old one's contents
            var target = await db.WorkIqFiles.FirstOrDefaultAsync(x => x.ParentId == main && x.Kind == "folder" && x.Name == name && x.TrashedAt == null && x.OwnerUserId == userId, ct);
            if (target == null) { f.ParentId = main; f.Name = name; f.UpdatedDate = DateTime.UtcNow; target = f; }
            else
            {
                foreach (var child in await db.WorkIqFiles.Where(x => x.ParentId == f.Id).ToListAsync(ct)) child.ParentId = target.Id;
                f.TrashedAt = DateTime.UtcNow;
            }
            if (name == "Recordings")
            {
                // "Audio for transcripts" → "Media"; notes move to "Meeting notes"
                foreach (var sub in await db.WorkIqFiles.Where(x => x.ParentId == target.Id && x.Kind == "folder" && x.Name == "Audio for transcripts").ToListAsync(ct)) sub.Name = "Media";
                await db.SaveChangesAsync(ct);
                var notes = await db.WorkIqFiles.Where(x => x.ParentId == target.Id && x.Kind != "folder" && x.Name.StartsWith("Notes · ")).ToListAsync(ct);
                if (notes.Count > 0)
                {
                    var notesFolder = await files.FolderPathAsync(companyId, userId, Notes, ct);
                    foreach (var n in notes) n.ParentId = notesFolder;
                }
            }
        }
        await db.SaveChangesAsync(ct);
    }
}
