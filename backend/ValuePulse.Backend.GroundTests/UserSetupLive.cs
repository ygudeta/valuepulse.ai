using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace GroundTests;

/// Local only: lists the users and roles of the company of USER_OF (default 2); with ADD_EMAIL, adds that user
/// (Name ADD_NAME, role ADD_ROLE id) if it doesn't exist. Writes a report to USER_OUT.
public class UserSetupLive
{
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b) { b.UseEnvironment("Development"); b.ConfigureServices(s => s.RemoveAll<IHostedService>()); }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("USER_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var of = await db.Users.AsNoTracking().FirstAsync(u => u.Id == long.Parse(Environment.GetEnvironmentVariable("USER_OF") ?? "2"));
        var log = new List<string>();
        var email = Environment.GetEnvironmentVariable("ADD_EMAIL");
        if (Environment.GetEnvironmentVariable("ADD_MEMBER_ROLE") == "1" && !await db.Roles.AnyAsync(r => r.CompanyId == of.CompanyId && r.Name == "Member"))
        {
            // everything in the catalog except company administration (settings, roles, users, AI models)
            var scopes = ValuePulse.Backend.Models.API.Governance.GovernancePermissionDictionary.AsScopePermissionLookup()
                .ToDictionary(k => k.Key, k => k.Value.Keys.Where(p =>
                    !(k.Key == "company" && p != "companyDetailsRead")
                    && !p.StartsWith("role") && !(p.StartsWith("user") && !p.EndsWith("Read")) && p != "aimodelUpdate").ToList());
            var role = new RoleDB { CompanyId = of.CompanyId, Name = "Member", Status = "active", Note = "Regular member (no company administration)", Scopes = scopes, CreatedDate = DateTime.UtcNow };
            db.Roles.Add(role); await db.SaveChangesAsync();
            log.Add($"role added: {role.Id} Member");
        }
        if (!string.IsNullOrWhiteSpace(email))
        {
            var existing = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
            if (existing != null) log.Add($"exists: {existing.Id} {existing.Email} company {existing.CompanyId}");
            else
            {
                var u = new UserDB { CompanyId = of.CompanyId, Name = Environment.GetEnvironmentVariable("ADD_NAME") ?? email, Email = email, Status = "active",
                    RoleId = (await db.Roles.FirstAsync(r => r.CompanyId == of.CompanyId && r.Name == (Environment.GetEnvironmentVariable("ADD_ROLE_NAME") ?? "Member"))).Id, CreatedDate = DateTime.UtcNow };
                db.Users.Add(u); await db.SaveChangesAsync();
                log.Add($"added: {u.Id} {u.Email} role {u.RoleId}");
            }
        }
        log.Add($"company {of.CompanyId}");
        foreach (var r in await db.Roles.AsNoTracking().Where(r => r.CompanyId == of.CompanyId || r.CompanyId == 0).ToListAsync())
            log.Add($"role {r.Id} {r.Name} ({r.Status}) company:{string.Join(",", r.Scopes.GetValueOrDefault("company") ?? new())} workiq:{string.Join(",", r.Scopes.GetValueOrDefault("workiq") ?? new())}");
        if (Environment.GetEnvironmentVariable("SET_ROLE_WORKIQ") is { } srw) // "roleId:perm,perm" ("roleId:" = none)
        {
            var parts = srw.Split(':', 2); var role = await db.Roles.FirstAsync(r => r.Id == long.Parse(parts[0]));
            var scopes = new Dictionary<string, List<string>>(role.Scopes) { ["workiq"] = parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() };
            role.Scopes = scopes; await db.SaveChangesAsync();
            log.Add($"role {role.Id} workiq set to {parts[1]}");
        }
        foreach (var d in (await db.Companies.AsNoTracking().FirstAsync(c => c.Id == of.CompanyId)).Departments ?? new())
            log.Add($"company dept {d.Id} {d.Name} ({d.Short})");
        if (Environment.GetEnvironmentVariable("SET_DEPT_USER") is { } sdu && Environment.GetEnvironmentVariable("SET_DEPT") is { } sd)
        {
            var target = await db.Users.FirstAsync(u => u.Id == long.Parse(sdu)); target.DepartmentId = sd == "" ? null : sd; await db.SaveChangesAsync();
            log.Add($"user {target.Id} department set to {target.DepartmentId}");
        }
        foreach (var d in await db.Departments.AsNoTracking().Where(d => d.CompanyId == of.CompanyId).ToListAsync())
            log.Add($"department {d.Id} {d.Name}");
        foreach (var u in await db.Users.AsNoTracking().Where(u => u.CompanyId == of.CompanyId).OrderBy(u => u.Id).ToListAsync())
            log.Add($"user {u.Id} {u.Email} {u.Name} role {u.RoleId} {u.Status} dept {u.DepartmentId}");
        await File.WriteAllLinesAsync(outPath, log);
    }
}
