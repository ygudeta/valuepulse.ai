using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Voice;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Erasure of voice data: a reference clip (a person's voice recording) is removed for real, an erasure the sidecar cannot
/// confirm is never reported as done, deleting an agent removes its profile and clip, and the weight manifest is pinned.
/// </summary>
public class VoiceErasureTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> f) : HttpMessageHandler
    {
        public List<string> Calls { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls.Add($"{r.Method} {r.RequestUri!.AbsolutePath}");
            return f(r);
        }
    }

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; } = 1;
        public long CompanyId { get; init; } = 10;
        public long RoleId { get; init; } = 1;
    }

    private sealed class RecordingAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public List<string> Actions { get; } = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true}") };

    private static (AppDbContext db, Handler h, VoiceService voice, VoiceClient client, AccessEventLog audit) Make(Func<HttpRequestMessage, Task<HttpResponseMessage>> send)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var h = new Handler(send);
        var client = new VoiceClient(new HttpClient(h) { BaseAddress = new Uri("http://voice.test/") });
        var audit = new RecordingAudit(db);
        return (db, h, new VoiceService(db, client, new ConfigurationBuilder().Build()), client, audit);
    }

    private static async Task AddAgentWithClip(AppDbContext db, long id = 5)
    {
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = 10, Name = "Agent role", Status = "active", Note = "", Scopes = new Dictionary<string, List<string>>() });
        db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = 10, Name = "Atlas", Email = $"a{id}@factory-test.local", Status = "active", Kind = "service" });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = id, CompanyId = 10, ClientId = "c" + id });
        db.AgentVoiceProfiles.Add(new AgentVoiceProfileDB { UserId = id, CompanyId = 10, Engine = "chatterbox", Voice = "reference", Accent = "other", Speed = 1, HasReference = true, UpdatedBy = 1, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    private static ControllerContext Admin() => new() { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate"), new Claim("scope", "users:usersList") }, "test")) } };

    private static VoiceController Voice(AppDbContext db, VoiceService v, VoiceClient c, AccessEventLog a) => new(db, v, c, new Ctx(), a) { ControllerContext = Admin() };

    private static int Status(IActionResult r) => r is ObjectResult o ? o.StatusCode ?? 200 : (r as StatusCodeResult)?.StatusCode ?? 200;

    [Fact]
    public async Task Removing_a_clip_asks_the_sidecar_and_clears_the_flag_only_after_it_confirms()
    {
        var (db, h, voice, client, audit) = Make(_ => Task.FromResult(Ok()));
        await AddAgentWithClip(db);
        Status(await Voice(db, voice, client, audit).RemoveReference(5)).Should().Be(200);
        h.Calls.Should().Contain("DELETE /references/c10-a5");
        (await db.AgentVoiceProfiles.AsNoTracking().SingleAsync()).HasReference.Should().BeFalse();
        ((RecordingAudit)audit).Actions.Should().Contain("sp.voice.reference.remove");
    }

    [Fact]
    public async Task A_clip_the_sidecar_cannot_remove_stays_flagged_and_no_removal_is_audited()
    {
        foreach (Func<HttpRequestMessage, Task<HttpResponseMessage>> send in new Func<HttpRequestMessage, Task<HttpResponseMessage>>[]
                 {
                     _ => throw new HttpRequestException("down"),
                     _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
                 })
        {
            var (db, _, voice, client, audit) = Make(send);
            await AddAgentWithClip(db);
            var r = await Voice(db, voice, client, audit).RemoveReference(5);
            Status(r).Should().Be(503);
            (await db.AgentVoiceProfiles.AsNoTracking().SingleAsync()).HasReference.Should().BeTrue("the clip is still stored");
            ((RecordingAudit)audit).Actions.Should().NotContain("sp.voice.reference.remove");
        }
    }

    [Fact]
    public async Task A_clip_that_is_already_gone_counts_as_removed()
    {
        var (_, _, _, client, _) = Make(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        await client.Invoking(c => c.DeleteReferenceAsync("c10-a5")).Should().NotThrowAsync();
    }

    private static IntegrationsController Integrations(AppDbContext db, VoiceService voice, AccessEventLog audit) =>
        new(db, new ServicePrincipalService(db, new MemoryCache(new MemoryCacheOptions()), null!, audit), new Ctx(), audit, null, voice) { ControllerContext = Admin() };

    [Fact]
    public async Task Deleting_an_agent_removes_its_profile_and_its_clip()
    {
        var (db, h, voice, _, audit) = Make(_ => Task.FromResult(Ok()));
        await AddAgentWithClip(db);
        (await Integrations(db, voice, audit).Delete(5)).Should().BeOfType<NoContentResult>();
        h.Calls.Should().Contain("DELETE /references/c10-a5");
        (await db.AgentVoiceProfiles.AnyAsync()).Should().BeFalse();
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == 5)).Status.Should().Be("deleted");
    }

    [Fact]
    public async Task Deleting_an_agent_stops_when_the_clip_cannot_be_confirmed_gone()
    {
        var (db, _, voice, _, audit) = Make(_ => throw new HttpRequestException("down"));
        await AddAgentWithClip(db);
        Status(await Integrations(db, voice, audit).Delete(5)).Should().Be(503);
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == 5)).Status.Should().Be("active");
        (await db.AgentVoiceProfiles.AnyAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task Deleting_an_agent_without_a_clip_does_not_call_the_sidecar()
    {
        var (db, h, voice, _, audit) = Make(_ => throw new HttpRequestException("down"));
        await AddAgentWithClip(db);
        var p = await db.AgentVoiceProfiles.SingleAsync();
        p.HasReference = false;
        await db.SaveChangesAsync();
        (await Integrations(db, voice, audit).Delete(5)).Should().BeOfType<NoContentResult>();
        h.Calls.Should().BeEmpty();
        (await db.AgentVoiceProfiles.AnyAsync()).Should().BeFalse();
    }

    // ---- the weight manifest is pinned (setup.sh download/check need it)

    private static string Voices()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "backend", "voice_api"))) d = d.Parent;
        return Path.Combine(d?.FullName ?? throw new InvalidOperationException("repository root not found"), "backend", "voice_api");
    }

    [Fact]
    public void Checksum_manifest_pins_three_revisions_and_every_weight_the_setup_script_verifies()
    {
        var lines = File.ReadAllLines(Path.Combine(Voices(), "checksums.txt"));
        var revisions = lines.Where(l => Regex.IsMatch(l, "^# revision \\S+ [0-9a-f]{40}$")).ToList();
        revisions.Should().HaveCount(3);
        revisions.Should().Contain(l => l.Contains("hexgrad/Kokoro-82M")).And.Contain(l => l.Contains("ResembleAI/chatterbox-turbo")).And.Contain(l => l.Contains("Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign"));
        var sums = lines.Where(l => !l.StartsWith('#') && l.Trim().Length > 0).ToList();
        sums.Should().OnlyContain(l => Regex.IsMatch(l, "^[0-9a-f]{64}  \\S+$"));
        var files = sums.Select(l => l[66..]).ToList();
        files.Should().OnlyHaveUniqueItems();
        files.Should().Contain(new[]
        {
            "Kokoro-82M/kokoro-v1_0.pth", "Kokoro-82M/voices/af_heart.pt", "Kokoro-82M/voices/bf_emma.pt",
            "chatterbox-turbo/t3_turbo_v1.safetensors", "chatterbox-turbo/s3gen.safetensors", "chatterbox-turbo/s3gen_meanflow.safetensors",
            "chatterbox-turbo/ve.safetensors", "chatterbox-turbo/conds.pt",
            "Qwen3-TTS-12Hz-1.7B-VoiceDesign/model.safetensors", "Qwen3-TTS-12Hz-1.7B-VoiceDesign/speech_tokenizer/model.safetensors",
        });
        // every voice the catalogue offers for Kokoro must be pinned
        foreach (var v in VoiceCatalog.Voices.Where(v => v.Engine == "kokoro")) files.Should().Contain($"Kokoro-82M/voices/{v.Id}.pt");
    }

    [Fact]
    public void The_sidecar_has_its_own_tests_for_audio_offline_synthesis_and_erasure()
    {
        var t = File.ReadAllText(Path.Combine(Voices(), "tests", "test_sidecar.py"));
        t.Should().Contain("test_speak_returns_wav_audio").And.Contain("test_kokoro_speaks_with_all_network_connections_blocked").And.Contain("test_reference_clip_is_stored_and_erased");
    }
}
