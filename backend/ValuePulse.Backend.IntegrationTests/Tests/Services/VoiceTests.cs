using System.Net;
using System.Security.Claims;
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
/// Natural voices: the emotion-tag normaliser, voice profiles (admin only, validated), POST /voice/speak with a stand-in
/// voice sidecar (200, 503 when down, Orpheus refused, slow-engine fallback to Kokoro) and checks that the sidecar code
/// makes no outbound calls and that no model weights are tracked.
/// </summary>
public class VoiceTests
{
    // ---- A9: tags

    [Theory]
    [InlineData("Sure <laugh> that works", "chatterbox", "Sure [laugh] that works")]
    [InlineData("Sure [laugh] that works", "chatterbox", "Sure [laugh] that works")]
    [InlineData("Sure (laugh) that works", "chatterbox", "Sure [laugh] that works")]
    [InlineData("Sure [laugh] that works", "orpheus", "Sure <laugh> that works")]
    [InlineData("Oh [sigh] fine", "orpheus", "Oh <sigh> fine")]
    public void Every_tag_style_becomes_the_engines_own_form(string input, string engine, string expected) =>
        EmotionTags.Normalise(input, engine).Text.Should().Be(expected);

    [Theory]
    [InlineData("kokoro")]
    [InlineData("qwen")]
    public void Tags_an_engine_cannot_voice_are_removed_not_spoken(string engine)
    {
        var r = EmotionTags.Normalise("Sure [laugh] that works <sigh> (laugh) ok", engine);
        r.Text.Should().Be("Sure that works ok");
        r.Dropped.Should().Contain("laugh").And.Contain("sigh");
    }

    [Fact]
    public void Unknown_tags_are_dropped_but_ordinary_asides_and_numbers_stay()
    {
        var r = EmotionTags.Normalise("Hello [whisper] there (see below) [1]", "chatterbox");
        r.Text.Should().Be("Hello there (see below) [1]");
        r.Dropped.Should().Contain("whisper");
    }

    [Fact]
    public void A_pause_after_punctuation_is_not_doubled_and_otherwise_becomes_a_pause_mark()
    {
        EmotionTags.Normalise("Well. [pause] Next", "kokoro").Text.Should().Be("Well. Next");
        EmotionTags.Normalise("Well [pause] next", "kokoro").Text.Should().Be("Well... next");
    }

    // ---- stand-in sidecar

    private static byte[] Wav() { var b = new byte[200]; "RIFF"u8.CopyTo(b); "WAVE"u8.CopyTo(b.AsSpan(8)); return b; }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> f) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (r.Content != null) Bodies.Add(await r.Content.ReadAsStringAsync(ct));
            return await f(r, ct);
        }
    }

    private static HttpResponseMessage Audio(string engine)
    {
        var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Wav()) };
        resp.Content.Headers.ContentType = new("audio/wav");
        resp.Headers.Add("X-Engine", engine);
        resp.Headers.Add("X-Generation-Ms", "900");
        resp.Headers.Add("X-First-Audio-Ms", "400");
        resp.Headers.Add("X-Audio-Seconds", "4.10");
        return resp;
    }

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; } = 1;
        public long CompanyId { get; init; } = 10;
        public long RoleId { get; init; } = 1;
    }

    private static (VoiceController c, AppDbContext db, Handler h) Make(bool admin, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? send = null, string? slowSeconds = null)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var h = new Handler(send ?? ((r, _) => Task.FromResult(Audio("kokoro"))));
        var client = new VoiceClient(new HttpClient(h) { BaseAddress = new Uri("http://voice.test/") });
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(slowSeconds == null ? new Dictionary<string, string?>() : new() { ["Voice:SlowEngineSeconds"] = slowSeconds }).Build();
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var c = new VoiceController(db, new VoiceService(db, client, cfg), client, new Ctx(), audit);
        var claims = admin ? new[] { new Claim("scope", "roles:roleUpdate"), new Claim("scope", "users:usersList") } : new[] { new Claim("scope", "users:usersList") };
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } };
        return (c, db, h);
    }

    private static async Task<long> AddAgent(AppDbContext db, long id = 5)
    {
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = 10, Name = "Agent role", Status = "active", Note = "", Scopes = new Dictionary<string, List<string>>() });
        db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = 10, Name = "Atlas", Email = $"a{id}@factory-test.local", Status = "active", Kind = "service" });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = id, CompanyId = 10, ClientId = "c" + id });
        await db.SaveChangesAsync();
        return id;
    }

    private static int Status(IActionResult r) => r is ObjectResult o ? o.StatusCode ?? 200 : r is FileContentResult ? 200 : (r as StatusCodeResult)?.StatusCode ?? 200;

    // ---- A15, A6: profile

    [Fact]
    public async Task A_british_voice_for_atlas_is_saved_and_read_back()
    {
        var (c, db, _) = Make(admin: true);
        var id = await AddAgent(db);
        var put = await c.SaveProfile(id, new ProfilePayload("kokoro", "bf_emma", null, "british", 1.1));
        Status(put).Should().Be(200);
        var row = await db.AgentVoiceProfiles.AsNoTracking().SingleAsync();
        (row.Engine, row.Voice, row.Accent, row.Speed, row.UpdatedBy).Should().Be(("kokoro", "bf_emma", "british", 1.1, 1L));
        Status(await c.GetProfile(id)).Should().Be(200);
    }

    [Theory]
    [InlineData("nope", "bf_emma", null, "british", 1.0)]
    [InlineData("kokoro", "bf_emma", null, "british", 2.5)]
    [InlineData("kokoro", "bf_emma", null, "british", 0.4)]
    [InlineData("kokoro", "bf_emma", null, "klingon", 1.0)]
    [InlineData("kokoro", "no_such_voice", null, "british", 1.0)]
    [InlineData("orpheus", "tara", null, "american", 1.0)]
    public async Task Invalid_values_are_400_and_nothing_is_saved(string engine, string? voice, string? desc, string accent, double speed)
    {
        var (c, db, _) = Make(admin: true);
        var id = await AddAgent(db);
        Status(await c.SaveProfile(id, new ProfilePayload(engine, voice, desc, accent, speed))).Should().Be(400);
        (await db.AgentVoiceProfiles.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_description_over_the_limit_is_400()
    {
        var (c, db, _) = Make(admin: true);
        var id = await AddAgent(db);
        Status(await c.SaveProfile(id, new ProfilePayload("qwen", null, new string('x', VoiceService.MaxDescription + 1), "british", 1.0))).Should().Be(400);
        Status(await c.SaveProfile(id, new ProfilePayload("qwen", null, new string('x', VoiceService.MaxDescription), "british", 1.0))).Should().Be(200);
    }

    [Fact]
    public async Task Without_role_administration_saving_is_403_and_the_profile_is_unchanged()
    {
        var (c, db, _) = Make(admin: false);
        var id = await AddAgent(db);
        Status(await c.SaveProfile(id, new ProfilePayload("kokoro", "bf_emma", null, "british", 1.0))).Should().Be(403);
        Status(await c.SetReference(id, new VoiceController.ReferencePayload("UklGRg==", true))).Should().Be(403);
        (await db.AgentVoiceProfiles.CountAsync()).Should().Be(0);
        Status(await c.GetProfile(id)).Should().Be(200); // read-only access
    }

    [Fact]
    public async Task Without_directory_access_the_voice_is_readable_but_not_writable_and_has_no_status_update()
    {
        var (c, db, h) = Make(admin: false);
        var id = await AddAgent(db);
        db.Users.Add(new UserDB { Id = 9, RoleId = 1, CompanyId = 99, Name = "Other", Email = "o@factory-test.local", Status = "active", Kind = "service" });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = 9, CompanyId = 99, ClientId = "c9" });
        await db.SaveChangesAsync();
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(Array.Empty<Claim>(), "test")) } };

        var read = (await c.GetProfile(id)).Should().BeOfType<OkObjectResult>().Subject;
        System.Text.Json.JsonSerializer.Serialize(read.Value).Should().Contain("\"canEdit\":false").And.Contain("\"canStatus\":false");
        var list = (await c.Agents()).Should().BeOfType<OkObjectResult>().Subject;
        System.Text.Json.JsonSerializer.Serialize(list.Value).Should().Be($"[{{\"id\":\"{id}\",\"name\":\"Atlas\"}}]"); // own company, id and name only
        Status(await c.SaveProfile(id, new ProfilePayload("kokoro", "bf_emma", null, "british", 1.0))).Should().Be(403);
        Status(await c.StatusUpdate(id, null, CancellationToken.None)).Should().Be(403);
        Status(await c.GetProfile(9)).Should().Be(404);
        (await db.AgentVoiceProfiles.CountAsync()).Should().Be(0);
        h.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Another_companys_agent_is_404()
    {
        var (c, db, _) = Make(admin: true);
        db.Users.Add(new UserDB { Id = 9, RoleId = 1, CompanyId = 99, Name = "Other", Email = "o@factory-test.local", Status = "active", Kind = "service" });
        await db.SaveChangesAsync();
        Status(await c.SaveProfile(9, new ProfilePayload("kokoro", "bf_emma", null, "british", 1.0))).Should().Be(404);
    }

    // ---- A4, A8, A10: speak

    [Fact]
    public async Task Speak_returns_wav_audio_with_engine_and_timing_headers()
    {
        var (c, _, h) = Make(admin: false);
        var r = await c.Speak(new SpeakPayload("Hello there [laugh]", "kokoro", "bf_emma", null, 1.0, null, null), CancellationToken.None);
        var file = r.Should().BeOfType<FileContentResult>().Subject;
        file.ContentType.Should().Be("audio/wav");
        file.FileContents.Length.Should().BeGreaterThan(44);
        c.Response.Headers["X-Voice-Engine"].ToString().Should().Be("kokoro");
        c.Response.Headers["X-AI-Voice"].ToString().Should().Be("true");
        h.Bodies.Single().Should().Contain("Hello there").And.NotContain("laugh"); // Kokoro cannot voice the tag
    }

    [Fact]
    public async Task Speak_with_an_agent_uses_its_saved_voice()
    {
        var (c, db, h) = Make(admin: true);
        var id = await AddAgent(db);
        await c.SaveProfile(id, new ProfilePayload("kokoro", "bm_george", null, "british", 1.2));
        await c.Speak(new SpeakPayload("Status", null, null, null, null, id, null), CancellationToken.None);
        h.Bodies.Single().Should().Contain("bm_george").And.Contain("1.2");
    }

    [Fact]
    public async Task Speak_is_503_with_a_reason_when_the_sidecar_is_down()
    {
        var (c, _, _) = Make(admin: false, send: (_, _) => throw new HttpRequestException("refused"));
        var r = await c.Speak(new SpeakPayload("Hello", "kokoro", null, null, null, null, null), CancellationToken.None);
        Status(r).Should().Be(503);
        ((r as ObjectResult)!.Value!.ToString()).Should().Contain("not running");
    }

    [Fact]
    public async Task Orpheus_is_refused_with_the_licence_reason_and_never_reaches_the_sidecar()
    {
        var (c, _, h) = Make(admin: false);
        var r = await c.Speak(new SpeakPayload("Hello", "orpheus", "tara", null, null, null, null), CancellationToken.None);
        Status(r).Should().Be(400);
        (r as ObjectResult)!.Value!.ToString().Should().Contain("licence not yet confirmed");
        h.Bodies.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Empty_text_and_bad_speed_are_400(string text)
    {
        var (c, _, _) = Make(admin: false);
        Status(await c.Speak(new SpeakPayload(text, "kokoro", null, null, null, null, null), CancellationToken.None)).Should().Be(400);
        Status(await c.Speak(new SpeakPayload("hi", "kokoro", null, null, 3.0, null, null), CancellationToken.None)).Should().Be(400);
    }

    [Fact]
    public async Task A_slow_engine_falls_back_to_kokoro_and_the_result_says_which_spoke()
    {
        var (c, _, h) = Make(admin: false, slowSeconds: "0.2", send: async (r, ct) =>
        {
            var body = await r.Content!.ReadAsStringAsync(ct);
            if (body.Contains("\"engine\":\"chatterbox\"")) await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return Audio("kokoro");
        });
        var r = await c.Speak(new SpeakPayload("Hello [laugh]", "chatterbox", "default", null, null, null, true), CancellationToken.None);
        r.Should().BeOfType<FileContentResult>();
        c.Response.Headers["X-Voice-Engine"].ToString().Should().Be("kokoro");
        Uri.UnescapeDataString(c.Response.Headers["X-Voice-Fallback"].ToString()).Should().Contain("took longer");
        h.Bodies.Last().Should().Contain("\"engine\":\"kokoro\"").And.NotContain("laugh");
    }

    [Fact]
    public async Task Without_fallback_the_chosen_engine_is_waited_for()
    {
        var (c, _, _) = Make(admin: false, slowSeconds: "0.1", send: async (_, ct) => { await Task.Delay(300, ct); return Audio("chatterbox"); });
        var r = await c.Speak(new SpeakPayload("Hi", "chatterbox", "default", null, null, null, false), CancellationToken.None);
        r.Should().BeOfType<FileContentResult>();
        c.Response.Headers["X-Voice-Engine"].ToString().Should().Be("chatterbox");
        c.Response.Headers.ContainsKey("X-Voice-Fallback").Should().BeFalse();
    }

    [Fact]
    public async Task Status_update_text_comes_from_the_agents_own_data()
    {
        var (c, db, _) = Make(admin: true);
        var id = await AddAgent(db);
        var text = await new VoiceService(db, new VoiceClient(new HttpClient()), new ConfigurationBuilder().Build()).StatusTextAsync(10, id);
        text.Should().Contain("Atlas").And.Contain("Agent role").And.Contain("0 active secrets");
        (await new VoiceService(db, new VoiceClient(new HttpClient()), new ConfigurationBuilder().Build()).StatusTextAsync(99, id)).Should().BeNull();
        text!.Split(' ').Length.Should().BeInRange(30, 55);
        // the title and "(AI agent)" are left out, so a long name does not stretch the update
        db.Users.Single(u => u.Id == id).Name = "Atlas · Factory Manager (AI agent)";
        db.SaveChanges();
        var titled = await new VoiceService(db, new VoiceClient(new HttpClient()), new ConfigurationBuilder().Build()).StatusTextAsync(10, id);
        titled.Should().StartWith("Hello, this is Atlas with").And.NotContain("Factory Manager").And.NotContain("(AI agent)");
    }

    [Fact]
    public async Task Reference_clip_needs_the_rights_tick_and_a_wav()
    {
        var (c, db, _) = Make(admin: true);
        var id = await AddAgent(db);
        Status(await c.SetReference(id, new VoiceController.ReferencePayload(Convert.ToBase64String(Wav()), false))).Should().Be(400);
        Status(await c.SetReference(id, new VoiceController.ReferencePayload(Convert.ToBase64String(new byte[300]), true))).Should().Be(400);
        Status(await c.SetReference(id, new VoiceController.ReferencePayload(Convert.ToBase64String(Wav()), true))).Should().Be(200);
        (await db.AgentVoiceProfiles.SingleAsync()).HasReference.Should().BeTrue();
    }

    // ---- A11, A12, A13, A14: the sidecar and the repository

    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "backend", "voice_api"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    [Fact]
    public void The_sidecar_goes_offline_and_has_no_hosted_demo_or_cloud_url()
    {
        var code = File.ReadAllText(Path.Combine(Repo(), "backend", "voice_api", "main.py"));
        code.Should().Contain("HF_HUB_OFFLINE").And.Contain("TRANSFORMERS_OFFLINE");
        System.Text.RegularExpressions.Regex.Matches(code, @"https?://[^\s""')]+")
            .Select(m => m.Value).Where(u => !u.StartsWith("http://127.0.0.1")).Should().BeEmpty();
        code.Should().NotContain("spaces");
    }

    [Fact]
    public void No_model_weight_files_are_in_the_repository_and_they_are_ignored()
    {
        var voice = Path.Combine(Repo(), "backend", "voice_api");
        var weights = Directory.EnumerateFiles(voice, "*", SearchOption.AllDirectories)
            .Where(f => new[] { ".safetensors", ".pth", ".pt", ".onnx", ".bin", ".ckpt", ".gguf" }.Contains(Path.GetExtension(f))).ToList();
        weights.Should().BeEmpty();
        var ignore = File.ReadAllText(Path.Combine(Repo(), ".gitignore"));
        ignore.Should().Contain("backend/voice_api/models/").And.Contain("backend/voice_api/.run/");
        File.ReadAllText(Path.Combine(voice, "setup.sh")).Should().Contain("sha256").And.Contain("checksums.txt");
    }

    [Fact]
    public void Docs_list_every_voice_with_its_licence_and_the_speed_report_names_the_machine_and_defaults()
    {
        var voices = File.ReadAllText(Path.Combine(Repo(), "docs", "voices.md"));
        foreach (var v in VoiceCatalog.Voices.Where(v => v.Engine != "orpheus")) voices.Should().Contain(v.Id);
        voices.Should().Contain("Apache-2.0").And.Contain("MIT").And.Contain("not enabled, licence unverified");
        var notices = File.ReadAllText(Path.Combine(Repo(), "NOTICE"));
        notices.Should().Contain("Kokoro-82M").And.Contain("Chatterbox Turbo").And.Contain("Qwen3-TTS").And.Contain("https://huggingface.co/hexgrad/Kokoro-82M");
        var speed = File.ReadAllText(Path.Combine(Repo(), "docs", "voice-speed-report.md"));
        speed.Should().Contain("Apple silicon").And.Contain("real-time factor").And.Contain("first audio").And.Contain("Default for short lines: Kokoro");
    }
}
