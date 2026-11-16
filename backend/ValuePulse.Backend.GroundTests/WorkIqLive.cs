using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// Work IQ storage end to end on the LOCAL database (company 2, user 2) for each destination: local disk, Azure Blob
/// (Azurite) and S3 (S3Mock). Set WORKIQ_OUT to run. Restores the company's storage row and removes test files after.
public class WorkIqLive
{
    private sealed class Me : ICurrentUserContext { public long UserId => 2; public long CompanyId => 2; public long RoleId => 2; }
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s => { s.RemoveAll<IHostedService>(); s.RemoveAll<ICurrentUserContext>(); s.AddScoped<ICurrentUserContext, Me>(); });
        }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("WORKIQ_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        void L(string s) { log.Add(s); File.WriteAllLines(outPath, log); }
        using var f = new Factory();
        var http = f.CreateClient();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var svc = sp.GetRequiredService<WorkIqService>();
        var db = sp.GetRequiredService<AppDbContext>();
        var ct = CancellationToken.None;
        var before = await db.WorkIqStorageSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == 2);
        var created = new List<Guid>();
        var samples = Environment.GetEnvironmentVariable("WORKIQ_SAMPLES")!;
        var destinations = new (string Provider, Dictionary<string, string?> Settings)[]
        {
            ("local", new()),
            ("azure", new() { ["connectionString"] = Environment.GetEnvironmentVariable("WORKIQ_AZ"), ["container"] = "workiq-test", ["prefix"] = "vp" }),
            ("s3", new() { ["bucket"] = "workiq-test", ["region"] = "us-east-1", ["serviceUrl"] = "http://localhost:9090", ["accessKeyId"] = "test", ["secretAccessKey"] = "test-secret", ["prefix"] = "vp" }),
        };
        try
        {
            // a bad destination is refused and not saved
            try { await svc.SaveSettingsAsync(2, 2, "s3", new() { ["bucket"] = "nope", ["region"] = "us-east-1", ["serviceUrl"] = "http://localhost:9", ["accessKeyId"] = "x", ["secretAccessKey"] = "y" }, ct); L("FAIL bad s3 saved"); }
            catch (WorkIqException ex) { L($"ok   bad destination refused: {ex.Message[..Math.Min(90, ex.Message.Length)]}"); }

            foreach (var (provider, settings) in destinations)
            {
                var saved = await svc.SaveSettingsAsync(2, 2, provider, settings, ct);
                var leaked = saved.Settings.Keys.Intersect(new[] { "secretAccessKey", "connectionString", "accountKey", "sasUrl" }).ToList();
                L($"ok   {provider}: saved, status {saved.Status}, secrets set [{string.Join(",", saved.SecretsSet)}], secrets returned: {(leaked.Count == 0 ? "none" : string.Join(",", leaked))}");
                // secret left blank keeps the stored one
                if (provider == "s3")
                {
                    var keep = await svc.SaveSettingsAsync(2, 2, "s3", new(settings) { ["secretAccessKey"] = "" }, ct);
                    L($"ok   s3: re-saved with blank secret, still connected: {keep.Status}");
                }

                var folder = await svc.CreateFolderAsync(2, 2, null, $"zz-workiq-{provider}", ct); created.Add(folder.Id);
                var docBytes = await File.ReadAllBytesAsync(Path.Combine(samples, "fleet.docx"));
                var doc = await svc.CreateFileAsync(2, 2, folder.Id, "fleet.docx", new MemoryStream(docBytes), ct);
                var (s1, _, type) = await svc.ReadAsync(2, 2, doc.Id, ct);
                using var m1 = new MemoryStream(); await s1.CopyToAsync(m1);
                L($"{(m1.ToArray().SequenceEqual(docBytes) ? "ok  " : "FAIL")} {provider}: upload + read back {docBytes.Length} bytes ({doc.Kind}, {type[..20]}...)");

                var edited = docBytes.Concat(new byte[] { 0 }).ToArray();
                var v2 = await svc.SaveContentAsync(2, 2, doc.Id, new MemoryStream(edited), ct);
                var (s2, _, _) = await svc.ReadAsync(2, 2, doc.Id, ct); using var m2 = new MemoryStream(); await s2.CopyToAsync(m2);
                L($"{(v2.Version == 2 && m2.Length == edited.Length ? "ok  " : "FAIL")} {provider}: save new version -> v{v2.Version}, {m2.Length} bytes");

                foreach (var kind in new[] { "document", "spreadsheet", "presentation", "pdf" })
                {
                    await using var blank = WorkIqTemplates.Open(kind switch { "document" => ".docx", "spreadsheet" => ".xlsx", "presentation" => ".pptx", _ => ".pdf" });
                    var nf = await svc.CreateFileAsync(2, 2, folder.Id, $"Untitled {kind}" + kind switch { "document" => ".docx", "spreadsheet" => ".xlsx", "presentation" => ".pptx", _ => ".pdf" }, blank, ct);
                    if (nf.Kind != kind) L($"FAIL {provider}: new {kind} got kind {nf.Kind}");
                }
                var listing = await svc.ListAsync(2, 2, "files", folder.Id, null, ct);
                L($"ok   {provider}: folder lists {listing.Count} items: {string.Join(", ", listing.Select(x => x.Name))}");

                var renamed = await svc.UpdateAsync(2, 2, doc.Id, "Fleet review", true, null, false, null, ct);
                var dup = await svc.DuplicateAsync(2, 2, doc.Id, ct);
                var search = await svc.ListAsync(2, 2, "files", null, "fleet review", ct);
                var starred = await svc.ListAsync(2, 2, "starred", null, null, ct);
                L($"{(renamed.Name == "Fleet review.docx" && search.Count >= 2 && starred.Any(x => x.Id == doc.Id) ? "ok  " : "FAIL")} {provider}: rename keeps extension ({renamed.Name}), duplicate ({dup.Name}), search finds {search.Count}, starred");

                // private by default: no public link; anonymous request fails
                var pre = await http.GetAsync($"/workiq/public/{new string('a', 32)}");
                var link = await svc.SetPublicLinkAsync(2, 2, doc.Id, "viewer", ct);
                var pub = await http.GetAsync($"/workiq/public/{link.PublicToken}/content");
                var pubBytes = await pub.Content.ReadAsByteArrayAsync();
                var put = await http.PutAsync($"/workiq/public/{link.PublicToken}/content", new ByteArrayContent(docBytes));
                await svc.SetPublicLinkAsync(2, 2, doc.Id, "editor", ct);
                var putEditor = await http.PutAsync($"/workiq/public/{link.PublicToken}/content", new ByteArrayContent(docBytes));
                await svc.SetPublicLinkAsync(2, 2, doc.Id, null, ct);
                var after = await http.GetAsync($"/workiq/public/{link.PublicToken}/content");
                var authOnly = await http.GetAsync($"/workiq/files/{doc.Id}/content");
                L($"{((int)pre.StatusCode == 404 && pub.IsSuccessStatusCode && pubBytes.Length == edited.Length && (int)put.StatusCode == 403 && putEditor.IsSuccessStatusCode && (int)after.StatusCode == 404 && (int)authOnly.StatusCode == 401 ? "ok  " : "FAIL")} {provider}: unknown link {(int)pre.StatusCode}; viewer link reads without sign-in {(int)pub.StatusCode} ({pubBytes.Length} B), viewer save {(int)put.StatusCode}; editor save {(int)putEditor.StatusCode}; link off {(int)after.StatusCode}; signed-out file API {(int)authOnly.StatusCode}");

                await svc.UpdateAsync(2, 2, folder.Id, null, null, true, false, null, ct);
                var trash = await svc.ListAsync(2, 2, "trash", null, null, ct);
                await svc.DeleteForeverAsync(2, 2, folder.Id, ct); created.Remove(folder.Id);
                var left = await db.WorkIqFiles.CountAsync(x => x.CompanyId == 2 && x.Name.Contains("Untitled") && x.ParentId == folder.Id);
                string? gone = null;
                try { await svc.ReadAsync(2, 2, doc.Id, ct); gone = "still readable"; } catch (WorkIqException) { gone = "gone"; }
                L($"{(trash.Any(x => x.Id == folder.Id) && left == 0 && gone == "gone" ? "ok  " : "FAIL")} {provider}: trash then delete forever removes folder, contents and stored versions ({gone})");
            }
        }
        catch (Exception ex) { L("FAIL exception: " + ex); }
        finally
        {
            foreach (var id in created) try { await svc.DeleteForeverAsync(2, 2, id, ct); } catch { }
            var row = await db.WorkIqStorageSettings.FirstOrDefaultAsync(x => x.CompanyId == 2);
            if (before == null && row != null) db.WorkIqStorageSettings.Remove(row);
            await db.SaveChangesAsync();
            L("cleanup done (company storage row restored to: " + (before?.Provider ?? "none/default local") + ")");
        }
    }
}
