using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GroundTests;

/// <summary>Rewrites names and descriptions of the BIRD products (connections RB_CONNS) with the current prompts. RB_OUT.</summary>
public class RegenBirdProductsLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("RB_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var conns = Environment.GetEnvironmentVariable("RB_CONNS")!.Split(',').Select(long.Parse).ToList();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var ai = sp.GetRequiredService<ValuePulse.Backend.Connectors.AI.OpenAIService>();
        var repos = sp.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
        var log = new List<string>();
        var assets = await db.Products.Where(p => p.CompanyId == 2 && p.Kit == "asset" && p.ConnectionId != null && conns.Contains(p.ConnectionId.Value)).OrderBy(p => p.Id).ToListAsync();
        var byRepo = new Dictionary<long, ValuePulse.Backend.Models.API.Repository.RepositoryBase>();
        foreach (var p in assets)
        {
            var repo = await repos.GetRepositoryDetailsAsync("Table/" + p.RepositoryId);
            byRepo[p.Id] = repo;
            var r = await ai.GenerateProductDescriptionAsync(repo);
            if (p.Name.EndsWith(" Product")) p.Name = p.Name[..^" Product".Length];
            if (!string.IsNullOrWhiteSpace(r.Description)) p.Note = r.Description;
            if (!string.IsNullOrWhiteSpace(r.ChatContext)) p.ChatContext = r.ChatContext;
            log.Add($"asset #{p.Id} {p.Name} | {p.Note}");
        }
        await db.SaveChangesAsync();
        var assetIds = assets.Select(a => a.Id).ToHashSet();
        var threeSixties = await db.Products.Where(p => p.CompanyId == 2 && p.Kit == "360").ToListAsync();
        foreach (var p in threeSixties.Where(t => t.Assets != null && t.Assets.Count > 0 && t.Assets.All(assetIds.Contains)))
        {
            var r = await ai.GenerateProduct360DescriptionAsync(p.Assets!.Select(a => byRepo[a]));
            if (!string.IsNullOrWhiteSpace(r.Description)) p.Note = r.Description;
            if (!string.IsNullOrWhiteSpace(r.ChatContext)) p.ChatContext = r.ChatContext;
            log.Add($"360 #{p.Id} {p.Name} | {p.Note} || {p.ChatContext}");
        }
        await db.SaveChangesAsync();
        File.WriteAllLines(outPath, log);
    }
}
