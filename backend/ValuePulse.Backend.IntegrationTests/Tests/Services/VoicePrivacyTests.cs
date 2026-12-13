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

/// <summary>A stored clip is always known to erasure, cloned-voice use is audited, and bracketed words are not lost.</summary>
public class VoicePrivacyTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(f(r));
    }

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => 1;
        public long CompanyId => 10;
        public long RoleId => 1;
    }

    private sealed class Audit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public List<string> Actions { get; } = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private static async Task<(AppDbContext db, VoiceController api, Audit audit)> Make(Func<HttpRequestMessage, HttpResponseMessage> send, bool hasClip)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new UserDB { Id = 5, RoleId = 1, CompanyId = 10, Name = "Atlas", Email = "a5@factory-test.local", Status = "active", Kind = "service" });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = 5, CompanyId = 10, ClientId = "c5" });
        if (hasClip)
            db.AgentVoiceProfiles.Add(new AgentVoiceProfileDB { UserId = 5, CompanyId = 10, Engine = "chatterbox", Voice = "reference", Accent = "other", Speed = 1, HasReference = true, UpdatedBy = 1, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var client = new VoiceClient(new HttpClient(new Handler(send)) { BaseAddress = new Uri("http://voice.test/") });
        var audit = new Audit(db);
        var api = new VoiceController(db, new VoiceService(db, client, new ConfigurationBuilder().Build()), client, new Ctx(), audit)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test")) } },
        };
        return (db, api, audit);
    }

    private static VoiceController.ReferencePayload Clip()
    {
        var wav = new byte[64];
        "RIFF"u8.CopyTo(wav);
        "WAVE"u8.CopyTo(wav.AsSpan(8));
        return new VoiceController.ReferencePayload(Convert.ToBase64String(wav), true);
    }

    [Fact]
    public async Task An_upload_that_may_have_stored_the_clip_keeps_it_flagged_for_erasure()
    {
        var (db, api, _) = await Make(_ => throw new HttpRequestException("down"), hasClip: false);
        ((ObjectResult)await api.SetReference(5, Clip())).StatusCode.Should().Be(503);
        (await db.AgentVoiceProfiles.AsNoTracking().SingleAsync()).HasReference.Should().BeTrue();
    }

    [Fact]
    public async Task A_refused_upload_clears_the_flag_once_the_sidecar_confirms_nothing_is_stored()
    {
        var (db, api, _) = await Make(r => new HttpResponseMessage(r.Method == HttpMethod.Put ? HttpStatusCode.BadRequest : HttpStatusCode.NotFound), hasClip: false);
        await api.SetReference(5, Clip());
        (await db.AgentVoiceProfiles.AsNoTracking().SingleAsync()).HasReference.Should().BeFalse();
    }

    [Fact]
    public async Task Speaking_with_a_cloned_voice_is_audited()
    {
        var (_, api, audit) = await Make(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[64]) }, hasClip: true);
        await api.Speak(new SpeakPayload("Hello", null, null, null, null, 5, false), default);
        audit.Actions.Should().Contain("sp.voice.cloned.speak");
    }

    [Theory]
    [InlineData("The budget is [not approved] yet", "The budget is [not approved] yet")]
    [InlineData("Hello [whisper] there", "Hello there")]
    public void Several_words_in_brackets_are_spoken_and_unknown_single_tags_are_removed(string text, string expected) =>
        EmotionTags.Normalise(text, "kokoro").Text.Should().Be(expected);
}
