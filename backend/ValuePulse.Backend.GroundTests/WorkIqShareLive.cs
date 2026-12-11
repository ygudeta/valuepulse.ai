using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// Work IQ sharing with people on the LOCAL database: owner = user 2; a temporary second user (deleted after).
public class WorkIqShareLive
{
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b) { b.UseEnvironment("Development"); b.ConfigureServices(s => s.RemoveAll<IHostedService>()); }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("WORKIQ_SHARE_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        void L(bool ok, string s) { log.Add((ok ? "ok   " : "FAIL ") + s); File.WriteAllLines(outPath, log); }
        async Task<int> Code(Func<Task> a) { try { await a(); return 200; } catch (WorkIqException e) { return e.Status; } }
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<WorkIqService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ct = CancellationToken.None;
        const long C = 2, A = 2;
        var owner = await db.Users.AsNoTracking().FirstAsync(u => u.Id == A);
        var b = new UserDB { CompanyId = C, Name = "zz WorkIQ Tester", Email = $"zz-workiq-{Guid.NewGuid():N}@example.test", Status = "active", RoleId = owner.RoleId, CreatedDate = DateTime.UtcNow };
        db.Users.Add(b); await db.SaveChangesAsync(); var B = b.Id;
        Guid? folderId = null;
        try
        {
            var people = await svc.PeopleAsync(C, A, "zz WorkIQ", ct);
            L(people.Any(p => p.Id == B) && people.All(p => p.Id != A), $"people search finds the colleague, not yourself ({people.Count})");

            var folder = await svc.CreateFolderAsync(C, A, null, "zz Shared Q3", ct); folderId = folder.Id;
            var doc = await svc.CreateFileAsync(C, A, folder.Id, "plan.docx", WorkIqTemplates.Open(".docx"), ct);
            L(await Code(() => svc.GetAsync(C, B, doc.Id, ct)) == 404, "private by default: colleague gets 404 (existence hidden)");

            await svc.SetShareAsync(C, A, folder.Id, B, "viewer", ct);
            var shared = await svc.ListAsync(C, B, "shared", null, null, ct);
            var inside = await svc.ListAsync(C, B, "files", folder.Id, null, ct);
            var path = await svc.PathAsync(C, B, folder.Id, ct);
            L(shared.Any(x => x.Id == folder.Id && x.Owner == owner.Name && x.Role == "viewer") && inside.Any(x => x.Id == doc.Id && x.Role == "viewer") && path.Count == 1,
                $"folder shared as viewer: in Shared with me (owner '{shared.FirstOrDefault()?.Owner}'), contents listed with role viewer, breadcrumbs stop at the shared folder");
            var read = await Code(async () => { var (s, _, _) = await svc.ReadAsync(C, B, doc.Id, ct); await s.DisposeAsync(); });
            var save = await Code(() => svc.SaveContentAsync(C, B, doc.Id, WorkIqTemplates.Open(".docx"), ct));
            var rename = await Code(() => svc.UpdateAsync(C, B, doc.Id, "x", null, null, false, null, ct));
            var trash = await Code(() => svc.UpdateAsync(C, B, doc.Id, null, null, true, false, null, ct));
            var create = await Code(() => svc.CreateFolderAsync(C, B, folder.Id, "nope", ct));
            var link = await Code(() => svc.SetPublicLinkAsync(C, B, doc.Id, "viewer", ct));
            var reshare = await Code(() => svc.SetShareAsync(C, B, doc.Id, A, "viewer", ct));
            L(read == 200 && save == 403 && rename == 403 && trash == 403 && create == 403 && link == 403 && reshare == 403,
                $"viewer: read {read}, save {save}, rename {rename}, trash {trash}, add to folder {create}, public link {link}, share {reshare}");

            await svc.UpdateAsync(C, B, doc.Id, null, true, null, false, null, ct);
            var starredB = await svc.ListAsync(C, B, "starred", null, null, ct);
            var ownerStar = (await svc.GetAsync(C, A, doc.Id, ct)).Starred;
            L(starredB.Any(x => x.Id == doc.Id) && !ownerStar, "colleague's star is their own (owner's star unchanged)");

            await svc.SetShareAsync(C, A, folder.Id, B, "editor", ct);
            save = await Code(() => svc.SaveContentAsync(C, B, doc.Id, WorkIqTemplates.Open(".docx"), ct));
            rename = await Code(() => svc.UpdateAsync(C, B, doc.Id, "plan v2", null, null, false, null, ct));
            var made = await svc.CreateFileAsync(C, B, folder.Id, "notes.docx", WorkIqTemplates.Open(".docx"), ct);
            trash = await Code(() => svc.UpdateAsync(C, B, doc.Id, null, null, true, false, null, ct));
            var ownerSees = (await svc.ListAsync(C, A, "files", folder.Id, null, ct)).FirstOrDefault(x => x.Id == made.Id);
            L(save == 200 && rename == 200 && trash == 403 && ownerSees?.Owner == b.Name,
                $"editor: save {save}, rename {rename}, trash {trash}; a file the editor adds is theirs and the owner sees it ('{ownerSees?.Owner}')");

            var access = await svc.AccessListAsync(C, A, doc.Id, ct);
            L(access.Any(e => e.UserId == A && e.Role == "owner") && access.Any(e => e.UserId == B && e.Role == "editor" && e.Via == "zz Shared Q3"),
                $"who has access: {string.Join("; ", access.Select(e => $"{e.Name} {e.Role} via {e.Via}"))}");

            await svc.SetShareAsync(C, A, doc.Id, B, "owner", ct);
            link = await Code(() => svc.SetPublicLinkAsync(C, B, doc.Id, "viewer", ct));
            await svc.SetPublicLinkAsync(C, A, doc.Id, null, ct);
            L(link == 200, $"co-owner (direct owner role on the file) can manage its link: {link}");

            await svc.SetShareAsync(C, A, doc.Id, B, null, ct);
            await svc.SetShareAsync(C, A, folder.Id, B, null, ct);
            var gone = await Code(() => svc.GetAsync(C, B, doc.Id, ct));
            var starredAfter = await svc.ListAsync(C, B, "starred", null, null, ct);
            var sharedAfter = await svc.ListAsync(C, B, "shared", null, null, ct);
            var searchAfter = await svc.ListAsync(C, B, "files", null, "plan", ct);
            L(gone == 404 && starredAfter.All(x => x.Id != doc.Id) && sharedAfter.Count == 0 && searchAfter.All(x => x.Id != doc.Id),
                $"unshared: access gone ({gone}) even though it was starred; not in Starred, Shared with me or search");
            var ownNote = await Code(() => svc.GetAsync(C, B, made.Id, ct));
            L(ownNote == 200, "the editor still owns the file they created in the folder (as in Google Drive)");
        }
        catch (Exception ex) { L(false, "exception: " + ex); }
        finally
        {
            if (folderId != null) await svc.DeleteForeverAsync(C, A, folderId.Value, ct);
            await db.WorkIqShares.Where(x => x.UserId == B).ExecuteDeleteAsync();
            await db.WorkIqFiles.Where(x => x.OwnerUserId == B).ExecuteDeleteAsync();
            await db.Users.Where(u => u.Id == B).ExecuteDeleteAsync();
            log.Add($"cleanup: folder, shares and temporary user removed; users in company now {await db.Users.CountAsync(u => u.CompanyId == C)}");
            File.WriteAllLines(outPath, log);
        }
    }
}
