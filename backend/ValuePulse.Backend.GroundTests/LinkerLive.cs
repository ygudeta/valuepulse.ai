using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;
using Xunit.Abstractions;

namespace GroundTests;

/// Local only (LINKER_LIVE=1): account linking rules against the real database, in the isolation test company (3).
public class LinkerLive
{
    private readonly ITestOutputHelper _out;
    public LinkerLive(ITestOutputHelper o) => _out = o;
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s => s.RemoveAll<IHostedService>());
        }
    }

    const long B = 3;
    static readonly string TrustedTid = "11111111-2222-3333-4444-555555555555", EvilTid = "99999999-8888-7777-6666-555555555555";

    [Fact]
    public async Task Rules()
    {
        if (Environment.GetEnvironmentVariable("LINKER_LIVE") != "1") return;
        using var f = new Factory();
        var settings = f.Services.GetRequiredService<GovernanceSettingsService>();
        IExternalAccountLinker Linker(IServiceScope s) => s.ServiceProvider.GetRequiredService<IExternalAccountLinker>();
        var fails = new List<string>();
        void Check(string name, bool ok) { _out.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails.Add(name); }
        async Task<(UserDB? User, string? Error)> Try(string provider, string key, string email, IdpFacts facts)
        {
            using var s = f.Services.CreateScope();
            try { return ((await Linker(s).LinkOrGetUserAsync(provider, key, email, "T", null, default, facts)).User, null); }
            catch (UnauthorizedAccessException e) { return (null, e.Message); }
        }
        var emails = new[] { "victim@isolation.test", "newbie1@isolation.test", "newbie2@isolation.test", "newbie3@other.example" };
        async Task Cleanup()
        {
            using var s = f.Services.CreateScope();
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            var ids = await db.Users.Where(u => emails.Contains(u.Email)).Select(u => u.Id).ToListAsync();
            db.UserExternalLogins.RemoveRange(db.UserExternalLogins.Where(l => ids.Contains(l.UserId) || l.UserId == 19));
            db.Users.RemoveRange(db.Users.Where(u => ids.Contains(u.Id)));
            await db.SaveChangesAsync();
            await settings.SaveSignInAsync(B, new(), new(), false, "test");
        }
        await Cleanup();
        string ownerEmail;
        using (var s = f.Services.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            ownerEmail = (await db.Users.FirstAsync(u => u.Id == 13)).Email;   // a company-2 person
            db.Users.Add(new UserDB { CompanyId = B, Name = "Victim", Email = "victim@isolation.test", Status = "active", RoleId = 11, CreatedDate = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        try
        {
            var r = await Try("microsoft", "oid-evil-1", ownerEmail, new(TenantId: EvilTid));
            Check("Microsoft: foreign tenant can't claim another company's account by email (takeover)", r.User == null);
            r = await Try("microsoft", "oid-evil-2", "victim@isolation.test", new(TenantId: EvilTid));
            Check("Microsoft: unregistered tenant can't claim a pre-created account", r.User == null && r.Error!.Contains("isn't connected"));
            await settings.SaveSignInAsync(B, new() { TrustedTid }, new(), false, "test");
            r = await Try("microsoft", "oid-good", "victim@isolation.test", new(TenantId: TrustedTid));
            Check("Microsoft: registered tenant claims the company's pre-created account", r.User?.Email == "victim@isolation.test");
            using (var s = f.Services.CreateScope())
            {
                var key = await s.ServiceProvider.GetRequiredService<AppDbContext>().UserExternalLogins.Where(l => l.UserId == r.User!.Id).Select(l => l.ProviderKey).FirstAsync();
                Check("Microsoft: link keyed by tenant + object id", key == $"{TrustedTid}:oid-good");
            }
            r = await Try("microsoft", "oid-good", "changed@elsewhere.example", new(TenantId: TrustedTid));
            Check("Microsoft: returning person found by tenant + object id (email irrelevant)", r.User?.Email == "victim@isolation.test");
            r = await Try("microsoft", "oid-good", "victim@isolation.test", new(TenantId: EvilTid));
            Check("Microsoft: same object id from another tenant is someone else (refused)", r.User == null);
            r = await Try("microsoft", "oid-new", "newbie1@isolation.test", new(TenantId: TrustedTid));
            Check("Auto-join off: unknown person from the registered tenant refused", r.User == null);
            await settings.SaveSignInAsync(B, new() { TrustedTid }, new() { "isolation.test" }, true, "test");
            r = await Try("microsoft", "oid-new", "newbie1@isolation.test", new(TenantId: TrustedTid));
            using (var s = f.Services.CreateScope())
            {
                var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
                var role = r.User == null ? null : await db.Roles.FirstAsync(x => x.Id == r.User.RoleId);
                Check("Auto-join on: joins the tenant's company", r.User?.CompanyId == B);
                Check("Auto-join: as New member with no permissions (not Admin)", role?.Name == ExternalAccountLinker.NewMemberRole && (role.Scopes == null || role.Scopes.Count == 0));
            }
            r = await Try("microsoft", "oid-x", "newbie3@other.example", new(TenantId: EvilTid));
            Check("Auto-join: unregistered tenant can't join", r.User == null);
            r = await Try("google", "g-1", "newbie2@isolation.test", new(GoogleDomain: "isolation.test", EmailVerified: false));
            Check("Google: unverified email can't join", r.User == null);
            r = await Try("google", "g-2", "newbie3@other.example", new(GoogleDomain: "isolation.test", EmailVerified: true));
            Check("Google: email outside the Workspace domain can't join through it", r.User == null);
            r = await Try("google", "g-3", "newbie2@isolation.test", new(GoogleDomain: "isolation.test", EmailVerified: true));
            Check("Google: verified Workspace person of a registered domain joins", r.User?.CompanyId == B);
            r = await Try("google", "g-4", "attacker@isolation.test", new(EmailVerified: false));
            Check("Google: unverified email can't claim an existing account", r.User == null);
            r = await Try("google", "g-5", "attacker@isolation.test", new(EmailVerified: true));
            Check("Google: verified email claims its account (unchanged)", r.User?.Id == 19);
            Check("Registered tenant resolves to one company", (await settings.OwnerOfAsync(TrustedTid, null))?.CompanyId == B);
        }
        finally { await Cleanup(); }
        Assert.True(fails.Count == 0, string.Join("; ", fails));
    }
}
