using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GroundTests;

/// <summary>Existing products of company 2 (kit, status, department). PROD_OUT.</summary>
public class ProductProbe
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("PROD_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var rows = await db.Products.AsNoTracking().Where(p => p.CompanyId == 2).OrderBy(p => p.Id).Take(40).ToListAsync();
        File.WriteAllLines(outPath, rows.Select(p => $"{p.Id} kit={p.Kit} status={p.Status} dept={p.Department} repo={p.RepositoryId} conn={p.ConnectionId} name={p.Name}"));
    }
}
