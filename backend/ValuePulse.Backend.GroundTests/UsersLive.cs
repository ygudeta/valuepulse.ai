using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class UsersLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("UL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var users = await db.Users.Where(u => u.CompanyId == 2).Select(u => new { u.Id, u.Name }).ToListAsync();
        File.WriteAllLines(outPath, users.Select(u => $"{u.Id} {u.Name}"));
    }
}
