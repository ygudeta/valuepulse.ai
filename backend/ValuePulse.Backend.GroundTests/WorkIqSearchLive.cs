using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// WorkIQ files in PulseIQ enterprise search (LOCAL db + Qdrant): extraction per type, indexing, access-filtered search.
public class WorkIqSearchLive
{
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b) { b.UseEnvironment("Development"); b.ConfigureServices(s => s.RemoveAll<IHostedService>()); }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("WORKIQ_SEARCH_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var samples = Environment.GetEnvironmentVariable("WORKIQ_SAMPLES")!;
        var log = new List<string>();
        void L(bool ok, string s) { log.Add((ok ? "ok   " : "FAIL ") + s); File.WriteAllLines(outPath, log); }
        foreach (var name in new[] { "fleet.docx", "revenue.xlsx", "qbr.pptx", "report.pdf" })
        {
            await using var fs = File.OpenRead(Path.Combine(samples, name));
            var text = WorkIqIndexer.Extract(name, fs);
            L(text.Length > 40, $"extract {name}: {text.Length} chars: {text.Replace('\n', ' ')[..Math.Min(110, text.Length)]}");
        }
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var indexer = sp.GetRequiredService<WorkIqIndexer>();
        var search = sp.GetRequiredService<InternalSearchService>();
        var owner = await db.Users.AsNoTracking().FirstAsync(u => u.Id == 2);
        var b = new UserDB { CompanyId = 2, Name = "zz Search Tester", Email = $"zz-search-{Guid.NewGuid():N}@example.test", Status = "active", RoleId = owner.RoleId, OwnerId = 2, CreatedDate = DateTime.UtcNow };
        db.Users.Add(b); await db.SaveChangesAsync();
        try
        {
            var report = await db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.CompanyId == 2 && x.Name == "Report.docx");
            var chunks = await indexer.IndexAsync(report.Id, CancellationToken.None);
            L(chunks > 0, $"indexed Report.docx: {chunks} chunks");
            async Task<List<string>> Ask(string q, long? user) =>
                (await search.ExecuteInternalSearchAsync(new RouterDecision { SearchQuery = q, Intent = SearchIntent.ContextualSearch }, 2, user))
                .Select(d => $"{d.Type}:{d.Name}").ToList();
            var mine = await Ask("loan default rate by status report", 2);
            var typed = await Ask("loan default rate", 2);
            var theirs = await Ask("loan default rate by status report", b.Id);
            var anon = await Ask("loan default rate by status report", null);
            L(mine.Contains("Document:Report.docx") && mine.Count(x => x == "Document:Report.docx") == 1, $"owner finds it once: [{string.Join(", ", mine.Take(5))}]");
            L(!theirs.Contains("Document:Report.docx"), $"colleague without access does not: [{string.Join(", ", theirs.Take(5))}]");
            L(!anon.Contains("Document:Report.docx"), "no user: WorkIQ files never shown");
            await db.WorkIqShares.AddAsync(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = 2, FileId = report.Id, UserId = b.Id, Role = "viewer", CreatedBy = 2 });
            await db.SaveChangesAsync();
            var shared = await Ask("loan default rate by status report", b.Id);
            L(shared.Contains("Document:Report.docx"), "after sharing as viewer, the colleague finds it");
        }
        catch (Exception ex) { L(false, "exception " + ex); }
        finally
        {
            await db.WorkIqShares.Where(x => x.UserId == b.Id).ExecuteDeleteAsync();
            await db.Users.Where(u => u.Id == b.Id).ExecuteDeleteAsync();
            log.Add("cleanup: share and temporary user removed"); File.WriteAllLines(outPath, log);
        }
    }
}
