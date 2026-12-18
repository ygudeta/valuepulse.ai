using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Vault;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The credential vault: who may manage and read, refusal reasons, and that values stay put. In-memory database.</summary>
public class VaultTests
{
    private const long Co = 10, Admin = 1, Tom = 2, Bea = 3, Agent = 4, Stranger = 5;
    private const string Value = "factory-test-value-7f3a", Name = "billing-api-key";

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId { get; init; } = Co;
        public long RoleId => 1;
    }

    private sealed class Audit : AccessEventLog
    {
        private readonly AppDbContext _db;
        public bool Broken;
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) => _db = db;
        public override async Task RecordNowAsync(long companyId, string kind, string resourceId, long userId, string action, bool allowed,
            string? via, Guid? grantId, string? detail, CancellationToken ct)
        {
            if (Broken) throw new InvalidOperationException("audit store is down");
            _db.AccessEvents.Add(new AccessEventDb { CompanyId = companyId, ResourceKind = kind, ResourceId = resourceId, UserId = userId, Action = action, Allowed = allowed, Via = via, GrantId = grantId, Detail = detail, AtUtc = DateTime.UtcNow });
            await _db.SaveChangesAsync(ct);
        }
    }

    private sealed class Log : ILogger<VaultService>
    {
        public List<string> Lines { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        void ILogger.Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) =>
            Lines.Add(format(state, ex) + ex);
    }

    private sealed class World
    {
        public AppDbContext Db { get; }
        public Audit Audit { get; }
        public Log Log { get; } = new();
        public VaultService Vault { get; }

        public World()
        {
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            foreach (var (id, name, kind) in new[] { (Admin, "Ada", "person"), (Tom, "Tom", "person"), (Bea, "Bea", "person"), (Agent, "Nova · Writer (AI agent)", "service") })
                Db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = name, Email = $"u{id}@example.com", Kind = kind, Status = "active", RoleId = 1 });
            Db.Users.Add(new UserDB { Id = Stranger, CompanyId = 99, Name = "Other", Email = "o@example.com", Kind = "person", Status = "active", RoleId = 1 });
            Db.SaveChanges();
            Audit = new Audit(Db);
            Vault = new VaultService(Db, new EphemeralDataProtectionProvider(), Audit, Log);
        }

        /// <summary>The controller as one account; <paramref name="token"/> false is a browser cookie session.</summary>
        public VaultController As(long user, bool token = true, long company = Co)
        {
            var claims = user == Admin ? new[] { new Claim("scope", "roles:roleUpdate") } : Array.Empty<Claim>();
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
            if (token) http.Request.Headers.Authorization = "Bearer t";
            return new VaultController(Db, Vault, new Ctx { UserId = user, CompanyId = company }) { ControllerContext = new ControllerContext { HttpContext = http } };
        }

        public async Task<Guid> SecretAsync(long owner = Admin, string name = Name)
        {
            (await As(Admin).Create(new(name, Value, "Billing", owner), default)).Should().BeOfType<OkObjectResult>();
            return (await Db.VaultSecrets.SingleAsync(s => s.Name == name)).Id;
        }

        public async Task<Guid> GrantAsync(Guid secret, long user = Agent, DateTime? starts = null, DateTime? ends = null)
        {
            (await As(Admin).Grant(secret, new(user, "Nightly export", starts, ends ?? DateTime.UtcNow.AddHours(1)), default)).Should().BeOfType<OkObjectResult>();
            return (await Db.VaultGrants.OrderByDescending(g => g.CreatedAt).FirstAsync(g => g.SecretId == secret && g.UserId == user)).Id;
        }

        public Task<IActionResult> FetchAsync(long user = Agent, string name = Name, bool token = true) => As(user, token).Fetch(new(name), default);
    }

    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };
    private static string Json(IActionResult r) => JsonSerializer.Serialize((r as ObjectResult)?.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private static void Refused(IActionResult r, string reason)
    {
        Status(r).Should().Be(403);
        Json(r).Should().Contain($"\"reason\":\"{reason}\"").And.NotContain(Value);
    }

    [Fact]
    public async Task Value_is_encrypted_and_only_fetch_answers_with_it()
    {
        var w = new World();
        var id = await w.SecretAsync();
        await w.GrantAsync(id);

        (await w.Db.VaultSecrets.SingleAsync()).Ciphertext.Should().NotBeNullOrEmpty().And.NotContain(Value);
        Json(await w.As(Admin).List(default)).Should().NotContain(Value);
        Json(await w.As(Admin).Get(id, default)).Should().NotContain(Value);

        var fetch = w.As(Agent);
        var result = await fetch.Fetch(new(Name), default);
        Status(result).Should().Be(200);
        Json(result).Should().Contain(Value).And.Contain("\"version\":1");
        fetch.Response.Headers.CacheControl.ToString().Should().Be("no-store");

        Json(await w.As(Admin).Log(id, default)).Should().Contain("vault.fetch").And.Contain("Nightly export").And.NotContain(Value);
        JsonSerializer.Serialize(await w.Db.AccessEvents.ToListAsync()).Should().NotContain(Value);
        w.Log.Lines.Should().NotContain(l => l.Contains(Value));
    }

    [Fact]
    public async Task A_ciphertext_moved_to_another_secret_does_not_decrypt()
    {
        var w = new World();
        var first = await w.SecretAsync();
        var second = await w.SecretAsync(name: "other-key");
        await w.GrantAsync(second);
        var rows = await w.Db.VaultSecrets.ToListAsync();
        rows.Single(s => s.Id == second).Ciphertext = rows.Single(s => s.Id == first).Ciphertext;
        await w.Db.SaveChangesAsync();

        var result = await w.FetchAsync(name: "other-key");

        Status(result).Should().Be(500);
        Json(result).Should().NotContain(Value);
        w.Log.Lines.Should().NotContain(l => l.Contains(Value));
    }

    [Fact]
    public async Task No_record_no_read()
    {
        var w = new World();
        var id = await w.SecretAsync();
        await w.GrantAsync(id);
        w.Audit.Broken = true;

        var result = await w.FetchAsync();

        Status(result).Should().Be(503);
        Json(result).Should().NotContain(Value);
        (await w.Db.VaultGrants.SingleAsync()).LastReadAt.Should().BeNull();
        w.Log.Lines.Should().NotContain(l => l.Contains(Value));
    }

    [Fact]
    public async Task Rotation_is_picked_up_and_shown()
    {
        var w = new World();
        var id = await w.SecretAsync();
        await w.GrantAsync(id);
        await w.FetchAsync();

        await w.As(Admin).Rotate(id, new("factory-test-second"), default);
        Json(await w.As(Admin).Get(id, default)).Should().Contain("\"read\":\"older\"");

        Json(await w.FetchAsync()).Should().Contain("factory-test-second").And.Contain("\"version\":2");
        Json(await w.As(Admin).Get(id, default)).Should().Contain("\"read\":\"current\"");
    }

    [Fact]
    public async Task Refusals_say_why_and_a_stranger_learns_nothing()
    {
        var w = new World();
        var id = await w.SecretAsync();

        Refused(await w.FetchAsync(Bea), "not_granted");
        Refused(await w.FetchAsync(Bea, "no-such-secret"), "not_granted");

        var grant = await w.GrantAsync(id, starts: DateTime.UtcNow.AddHours(1), ends: DateTime.UtcNow.AddHours(2));
        Refused(await w.FetchAsync(), "not_started");

        var row = await w.Db.VaultGrants.SingleAsync();
        (row.StartsAt, row.EndsAt) = (DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(-1));
        await w.Db.SaveChangesAsync();
        Refused(await w.FetchAsync(), "expired");

        row.EndsAt = DateTime.UtcNow.AddHours(1);
        await w.Db.SaveChangesAsync();
        Refused(await w.FetchAsync(token: false), "token_required");
        await w.As(Admin).RevokeGrant(id, grant, default);
        Refused(await w.FetchAsync(), "grant_revoked");

        await w.GrantAsync(id);
        await w.As(Admin).Revoke(id, default);
        Refused(await w.FetchAsync(), "secret_revoked");
        (await w.Db.VaultSecrets.SingleAsync()).Ciphertext.Should().BeNull();
        (await w.Db.AccessEvents.CountAsync(e => e.Action == "vault.fetch" && !e.Allowed)).Should().Be(7);
    }

    [Fact]
    public async Task A_deactivated_account_cannot_fetch()
    {
        var w = new World();
        await w.GrantAsync(await w.SecretAsync());
        (await w.Db.Users.SingleAsync(u => u.Id == Agent)).Status = "inactive";
        await w.Db.SaveChangesAsync();

        Refused(await w.FetchAsync(), "not_granted");
    }

    [Fact]
    public async Task Only_administrators_and_the_owner_manage()
    {
        var w = new World();
        var toms = await w.SecretAsync(owner: Tom);
        var other = await w.SecretAsync(name: "other-key");

        Status(await w.As(Bea).Create(new("x", Value, null, Bea), default)).Should().Be(403);
        foreach (var call in new[]
                 {
                     await w.As(Bea).Get(toms, default), await w.As(Bea).Log(toms, default), await w.As(Bea).Rotate(toms, new("n"), default),
                     await w.As(Bea).Grant(toms, new(Bea, "p", null, DateTime.UtcNow.AddHours(1)), default),
                     await w.As(Tom).Get(other, default), await w.As(Tom).Revoke(other, default), await w.As(Tom).Log(other, default),
                 })
            Status(call).Should().Be(403);
        Json(await w.As(Bea).List(default)).Should().Contain("\"secrets\":[]").And.Contain("\"canCreate\":false");
        Json(await w.As(Tom).List(default)).Should().Contain(Name).And.NotContain("other-key");

        Status(await w.As(Tom).Grant(toms, new(Agent, "p", null, DateTime.UtcNow.AddHours(1)), default)).Should().Be(200);
        Status(await w.As(Tom).Rotate(toms, new("factory-test-next"), default)).Should().Be(200);
        Status(await w.As(Tom).Update(toms, new(null, Bea), default)).Should().Be(403);
    }

    [Fact]
    public async Task Bad_input_is_refused()
    {
        var w = new World();
        var id = await w.SecretAsync();

        Status(await w.As(Admin).Create(new(Name, Value, null, Admin), default)).Should().Be(409);
        Status(await w.As(Admin).Create(new("agent-owned", Value, null, Agent), default)).Should().Be(400);
        Status(await w.As(Admin).Create(new("Bad Name", Value, null, Admin), default)).Should().Be(400);
        Status(await w.As(Admin).Create(new("big", new string('a', 16 * 1024 + 1), null, Admin), default)).Should().Be(400);
        Status(await w.As(Admin).Grant(id, new(Agent, " ", null, DateTime.UtcNow.AddHours(1)), default)).Should().Be(400);
        Status(await w.As(Admin).Grant(id, new(Agent, "p", null, null), default)).Should().Be(400);
        Status(await w.As(Admin).Grant(id, new(Agent, "p", null, DateTime.UtcNow.AddYears(2)), default)).Should().Be(400);
        Status(await w.As(Admin).Grant(id, new(Stranger, "p", null, DateTime.UtcNow.AddHours(1)), default)).Should().Be(400);
    }

    [Fact]
    public async Task An_agent_asks_the_owner_approves_and_the_fetch_works()
    {
        var w = new World();
        var id = await w.SecretAsync(owner: Tom);

        Status(await w.As(Agent).Ask(new(Name, "Publish notes", 2), default)).Should().Be(202);
        Status(await w.As(Agent).Ask(new("no-such-secret", "Publish notes", 2), default)).Should().Be(202);
        var request = await w.Db.VaultRequests.SingleAsync();
        await w.As(Tom).Decide(id, request.Id, "approve", default);

        Status(await w.FetchAsync()).Should().Be(200);
        JsonSerializer.Serialize(await w.Vault.MineAsync(Co, Agent, false, default)).Should().Contain("Publish notes").And.NotContain(Value);
    }

    [Fact]
    public async Task Approval_grants_what_the_owner_was_shown()
    {
        var w = new World();
        var id = await w.SecretAsync(owner: Tom);
        await w.As(Agent).Ask(new(Name, "Publish notes", 1), default);
        var shown = await w.Db.VaultRequests.AsNoTracking().SingleAsync();

        // the requester asks again for a year while the owner is looking at the first one
        var again = await w.As(Agent).Ask(new(Name, "Something else", 8760), default);
        var unknown = await w.As(Agent).Ask(new("no-such-secret", "Something else", 8760), default);
        Status(again).Should().Be(202);
        Json(again).Should().Be(Json(unknown));
        await w.As(Tom).Decide(id, shown.Id, "approve", default);

        var grant = await w.Db.VaultGrants.SingleAsync();
        grant.Purpose.Should().Be("Publish notes");
        (grant.EndsAt - grant.StartsAt).Should().Be(TimeSpan.FromHours(1));
        (await w.Db.VaultRequests.CountAsync()).Should().Be(1);
        Json(await w.As(Tom).Log(id, default)).Should().Contain("already_waiting").And.Contain("8760h");

        // once decided, the next request is a new one with its own id
        await w.As(Agent).Ask(new(Name, "Something else", 8760), default);
        (await w.Db.VaultRequests.SingleAsync(r => r.Status == "pending")).Id.Should().NotBe(shown.Id);
    }

    [Fact]
    public async Task A_new_secret_is_not_kept_when_its_record_fails()
    {
        var w = new World();
        w.Audit.Broken = true;

        var result = await w.As(Admin).Create(new(Name, Value, "Billing", Admin), default);

        Status(result).Should().Be(503);
        Json(result).Should().Contain("not_recorded").And.NotContain(Value);
        (await w.Db.VaultSecrets.CountAsync()).Should().Be(0);
        w.Audit.Broken = false;
        Status(await w.As(Admin).Create(new(Name, Value, "Billing", Admin), default)).Should().Be(200); // a retry is not a duplicate
        (await w.Db.AccessEvents.CountAsync(e => e.Action == "vault.create")).Should().Be(1);
    }

    [Fact]
    public async Task A_grant_is_not_kept_when_its_record_fails()
    {
        var w = new World();
        var id = await w.SecretAsync();
        w.Audit.Broken = true;

        Status(await w.As(Admin).Grant(id, new(Agent, "Nightly export", null, DateTime.UtcNow.AddHours(1)), default)).Should().Be(503);

        (await w.Db.VaultGrants.CountAsync()).Should().Be(0);
        w.Audit.Broken = false;
        Refused(await w.FetchAsync(), "not_granted");
    }

    [Fact]
    public async Task An_approval_is_not_kept_when_its_record_fails()
    {
        var w = new World();
        var id = await w.SecretAsync(owner: Tom);
        await w.As(Agent).Ask(new(Name, "Publish notes", 2), default);
        var request = await w.Db.VaultRequests.SingleAsync();
        w.Audit.Broken = true;

        Status(await w.As(Tom).Decide(id, request.Id, "approve", default)).Should().Be(503);

        (await w.Db.VaultGrants.CountAsync()).Should().Be(0);
        (await w.Db.VaultRequests.AsNoTracking().SingleAsync()).Status.Should().Be("pending");
        w.Audit.Broken = false;
        Refused(await w.FetchAsync(), "not_granted");
        Status(await w.As(Tom).Decide(id, request.Id, "approve", default)).Should().Be(204); // still waiting, so it can be decided again
        Status(await w.FetchAsync()).Should().Be(200);
    }

    [Fact]
    public async Task No_other_change_is_kept_without_its_record()
    {
        var w = new World();
        var id = await w.SecretAsync();
        var grant = await w.GrantAsync(id);
        var before = await w.Db.AccessEvents.CountAsync();
        w.Audit.Broken = true;

        Status(await w.As(Admin).Rotate(id, new("factory-test-second"), default)).Should().Be(503);
        Status(await w.As(Admin).Update(id, new("Changed", Tom), default)).Should().Be(503);
        Status(await w.As(Admin).RevokeGrant(id, grant, default)).Should().Be(503);
        Status(await w.As(Admin).Revoke(id, default)).Should().Be(503);
        Status(await w.As(Agent).Ask(new(Name, "Publish notes", 2), default)).Should().Be(503);

        var secret = await w.Db.VaultSecrets.AsNoTracking().SingleAsync();
        (secret.Version, secret.OwnerUserId, secret.Description, secret.RevokedAt).Should().Be((1, Admin, "Billing", (DateTime?)null));
        (await w.Db.VaultGrants.AsNoTracking().SingleAsync()).RevokedAt.Should().BeNull();
        (await w.Db.VaultRequests.CountAsync()).Should().Be(0);
        (await w.Db.AccessEvents.CountAsync()).Should().Be(before);
        w.Audit.Broken = false;
        Json(await w.FetchAsync()).Should().Contain(Value).And.Contain("\"version\":1");
    }

    [Fact]
    public async Task A_new_owner_takes_over_and_the_former_owner_keeps_nothing()
    {
        var w = new World();
        var id = await w.SecretAsync(owner: Tom);
        await w.GrantAsync(id, user: Tom);
        await w.As(Agent).Ask(new(Name, "Publish notes", 2), default);
        var request = await w.Db.VaultRequests.SingleAsync();

        Status(await w.As(Admin).Update(id, new(null, Bea), default)).Should().Be(204);

        foreach (var call in new[]
                 {
                     await w.As(Tom).Get(id, default), await w.As(Tom).Log(id, default), await w.As(Tom).Rotate(id, new("factory-test-tom"), default),
                     await w.As(Tom).Grant(id, new(Tom, "p", null, DateTime.UtcNow.AddHours(1)), default),
                     await w.As(Tom).Decide(id, request.Id, "approve", default), await w.As(Tom).Revoke(id, default),
                 })
            Status(call).Should().Be(403);
        Refused(await w.FetchAsync(Tom), "grant_revoked");
        Json(await w.As(Tom).List(default)).Should().Contain("\"secrets\":[]");
        (await w.Db.VaultSecrets.AsNoTracking().SingleAsync()).RevokedAt.Should().BeNull();

        Status(await w.As(Bea).Decide(id, request.Id, "approve", default)).Should().Be(204);
        Status(await w.As(Bea).Rotate(id, new("factory-test-bea"), default)).Should().Be(200);
        Json(await w.As(Bea).Log(id, default)).Should().Contain("owner is now account 3 (was account 2); 1 grant(s) of the former owner revoked");
    }

    [Fact]
    public async Task Only_an_active_grant_of_an_active_account_lists_the_secret()
    {
        var w = new World();
        var id = await w.SecretAsync();
        var grant = await w.GrantAsync(id, starts: DateTime.UtcNow.AddHours(1), ends: DateTime.UtcNow.AddHours(2));

        Json(await w.As(Agent).List(default)).Should().Contain("\"secrets\":[]"); // not started yet

        var row = await w.Db.VaultGrants.SingleAsync(g => g.Id == grant);
        row.StartsAt = DateTime.UtcNow.AddMinutes(-1);
        await w.Db.SaveChangesAsync();
        Json(await w.As(Agent).List(default)).Should().Contain(Name);

        (await w.Db.Users.SingleAsync(u => u.Id == Agent)).Status = "inactive";
        await w.Db.SaveChangesAsync();
        Json(await w.As(Agent).List(default)).Should().Contain("\"secrets\":[]");
    }
}
