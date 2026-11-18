using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// WorkIQ storage through Connections-page storage connections (LOCAL db, company 2): S3 (adobe/s3mock) and ADLS
/// (Azurite), the connection tester, destination switching, and local drive + scheduled cloud copy. Set WORKIQ_OUT.
public class WorkIqLive
{
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b) { b.UseEnvironment("Development"); b.ConfigureServices(s => s.RemoveAll<IHostedService>()); }
    }
    static Dictionary<string, JsonElement> Creds(params (string K, string V)[] kv) =>
        kv.ToDictionary(x => x.K, x => JsonDocument.Parse(JsonSerializer.Serialize(x.V)).RootElement);

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("WORKIQ_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        void L(bool ok, string s) { log.Add((ok ? "ok   " : "FAIL ") + s); File.WriteAllLines(outPath, log); }
        async Task<int> Code(Func<Task> a) { try { await a(); return 200; } catch (WorkIqException e) { return e.Status; } }
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var svc = sp.GetRequiredService<WorkIqService>();
        var db = sp.GetRequiredService<AppDbContext>();
        var tester = sp.GetRequiredService<ConnectionTester>();
        var ct = CancellationToken.None;
        var before = await db.WorkIqStorageSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == 2);
        var docBytes = await File.ReadAllBytesAsync(Path.Combine(Environment.GetEnvironmentVariable("WORKIQ_SAMPLES")!, "fleet.docx"));
        var s3 = new ConnectionDB { CompanyId = 2, Name = "zz WorkIQ S3", Type = "s3", PlatformName = "s3", Status = "active", Note = "", OwnerId = 2, CreatedDate = DateTime.UtcNow,
            Resource = new ResourceDetailPost { Bucket = "workiq-test", Region = "us-east-1", Endpoint = "http://localhost:9090", Prefix = "vp" },
            Auth = new ConnectionFullAuth { Method = "accesskey", Label = "Access key", Credentials = new Credentials { ExtensionData = Creds(("accessKeyId", "test"), ("secretAccessKey", "test-secret")) } } };
        var adls = new ConnectionDB { CompanyId = 2, Name = "zz WorkIQ ADLS", Type = "adls", PlatformName = "adls", Status = "active", Note = "", OwnerId = 2, CreatedDate = DateTime.UtcNow,
            Resource = new ResourceDetailPost { Account = "devstoreaccount1", Container = "workiq-test", Prefix = "vp" },
            Auth = new ConnectionFullAuth { Method = "connectionstring", Label = "Connection string", Credentials = new Credentials { ExtensionData = Creds(("connectionString", Environment.GetEnvironmentVariable("WORKIQ_AZ")!)) } } };
        var bad = new ConnectionDB { CompanyId = 2, Name = "zz WorkIQ bad", Type = "s3", PlatformName = "s3", Status = "active", Note = "", OwnerId = 2, CreatedDate = DateTime.UtcNow,
            Resource = new ResourceDetailPost { Bucket = "nope", Region = "us-east-1", Endpoint = "http://localhost:9" },
            Auth = new ConnectionFullAuth { Method = "accesskey", Credentials = new Credentials { ExtensionData = Creds(("accessKeyId", "x"), ("secretAccessKey", "y")) } } };
        db.Connections.AddRange(s3, adls, bad); await db.SaveChangesAsync();
        var made = new List<Guid>();
        try
        {
            foreach (var c in new[] { s3, adls, bad })
            {
                var r = await tester.TestConnection(new ConnectionPost { Platform = c.PlatformName, Resource = c.Resource, Auth = new Auth { Method = c.Auth!.Method, Credentials = c.Auth.Credentials } }, ct);
                L(r.Success == (c != bad), $"Connections page test {c.Name}: {(r.Success ? "ok" : r.Error?[..Math.Min(70, r.Error.Length)])}");
            }
            var refused = await Code(() => svc.SaveSettingsAsync(2, 2, "connection", bad.Id, null, null, ct));
            L(refused == 400, $"a failing connection is refused as destination ({refused})");
            var settings = await svc.GetSettingsAsync(2, ct);
            L(settings.Connections.Count(x => x.Name.StartsWith("zz WorkIQ")) == 3, $"settings list storage connections: {string.Join(", ", settings.Connections.Select(x => $"{x.Name} ({x.Platform})"))}");

            async Task<(WorkIqFileDto F, bool Same)> RoundTrip(string label)
            {
                var file = await svc.CreateFileAsync(2, 2, null, $"zz {label}.docx", new MemoryStream(docBytes), ct); made.Add(file.Id);
                var (st, _, _) = await svc.ReadAsync(2, 2, file.Id, ct); using var ms = new MemoryStream(); await st.CopyToAsync(ms);
                return (file, ms.ToArray().SequenceEqual(docBytes));
            }
            await svc.SaveSettingsAsync(2, 2, "connection", s3.Id, null, null, ct);
            var (onS3, ok1) = await RoundTrip("on s3");
            var p1 = (await db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.Id == onS3.Id)).StorageProvider;
            var inBucket = (await new HttpClient().GetStringAsync("http://localhost:9090/workiq-test?list-type=2")).Contains(onS3.Id.ToString("N"));
            L(ok1 && p1 == $"conn:{s3.Id}" && inBucket, $"destination S3: stored as {p1}, object in bucket {inBucket}, read back {ok1}");

            await svc.SaveSettingsAsync(2, 2, "connection", adls.Id, null, null, ct);
            var (onAdls, ok2) = await RoundTrip("on adls");
            var p2 = (await db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.Id == onAdls.Id)).StorageProvider;
            var (old, _, _) = await svc.ReadAsync(2, 2, onS3.Id, ct); using var oldMs = new MemoryStream(); await old.CopyToAsync(oldMs);
            L(ok2 && p2 == $"conn:{adls.Id}" && oldMs.Length == docBytes.Length, $"destination ADLS: stored as {p2}; the earlier S3 file still opens");

            await svc.SaveSettingsAsync(2, 2, "local", null, adls.Id, 15, ct);
            var (onLocal, ok3) = await RoundTrip("on local");
            await svc.SaveContentAsync(2, 2, onLocal.Id, new MemoryStream(docBytes.Concat(new byte[] { 1 }).ToArray()), ct);
            var pending = (await svc.GetSettingsAsync(2, ct)).PendingSync;
            var notDue = await svc.SyncToCloudAsync(2, false, ct); // first run: no lastSyncAt → runs
            var again = await svc.SyncToCloudAsync(2, false, ct);  // within the interval → skipped
            var after = await svc.GetSettingsAsync(2, ct);
            var row = await db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.Id == onLocal.Id);
            L(ok3 && pending >= 1 && notDue.Versions >= 2 && again.Versions == 0 && after.PendingSync == 0 && row.SyncedVersion == row.Version && row.StorageProvider == "local",
                $"local + cloud copy to ADLS: {pending} pending, sync copied {notDue.Files} file / {notDue.Versions} versions, second run inside the interval copied {again.Versions}, pending now {after.PendingSync}, last sync {after.LastSyncAt:HH:mm:ss}");
        }
        catch (Exception ex) { L(false, "exception " + ex); }
        finally
        {
            foreach (var id in made) try { await svc.DeleteForeverAsync(2, 2, id, ct); } catch { }
            var row = await db.WorkIqStorageSettings.FirstOrDefaultAsync(x => x.CompanyId == 2);
            if (row != null) { if (before == null) db.WorkIqStorageSettings.Remove(row); else { row.Provider = before.Provider; row.Settings = before.Settings; } }
            await db.SaveChangesAsync();
            await db.Connections.Where(c => c.Name.StartsWith("zz WorkIQ")).ExecuteDeleteAsync();
            log.Add("cleanup: test files, connections and storage setting restored"); File.WriteAllLines(outPath, log);
        }
    }
}
