using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// Local UI testing only: issues an access token for a LOCAL user (TOKEN_USER, default 2) with the backend's own issuer
/// and writes it to TOKEN_OUT (mode 600). Delete the file after use.
public class TokenLive
{
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s => s.RemoveAll<IHostedService>());
        }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("TOKEN_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var userId = long.Parse(Environment.GetEnvironmentVariable("TOKEN_USER") ?? "2");
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
        var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId);
        var (token, _) = scope.ServiceProvider.GetRequiredService<IAccessTokenIssuer>().CreateAccessToken(user, role);
        await File.WriteAllTextAsync(outPath, token);
        File.SetUnixFileMode(outPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
