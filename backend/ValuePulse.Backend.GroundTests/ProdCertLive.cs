using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ProdCertLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("PC_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var rows = await db.Products.Where(p => p.CompanyId == 2).Select(p => new { p.Id, p.Name, p.Kit, p.Status, p.CertificationJson }).ToListAsync();
        File.WriteAllLines(outPath, rows.Select(r => $"{r.Id} | {r.Kit} | {r.Name} | status={r.Status} | cert={r.CertificationJson}"));
    }
}
