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

/// <summary>When a slow engine is replaced by Kokoro, POST /voice/speak keeps the accent of the voice it replaces.</summary>
public class VoiceFallbackAccentTests
{
    private sealed class SlowUnlessKokoro : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = await r.Content!.ReadAsStringAsync(ct);
            Bodies.Add(body);
            if (!body.Contains("\"engine\":\"kokoro\"")) await Task.Delay(TimeSpan.FromSeconds(5), ct);
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[64]) };
            resp.Headers.Add("X-Engine", "kokoro");
            return resp;
        }
    }

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => 1;
        public long CompanyId => 10;
        public long RoleId => 1;
    }

    private static async Task<(VoiceController c, SlowUnlessKokoro h)> Make(string? savedEngine, string? savedVoice, string savedAccent)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = 10, Name = "Agent role", Status = "active", Note = "", Scopes = new Dictionary<string, List<string>>() });
        db.Users.Add(new UserDB { Id = 5, RoleId = 1, CompanyId = 10, Name = "Atlas", Email = "a5@factory-test.local", Status = "active", Kind = "service" });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = 5, CompanyId = 10, ClientId = "c5" });
        await db.SaveChangesAsync();
        var h = new SlowUnlessKokoro();
        var client = new VoiceClient(new HttpClient(h) { BaseAddress = new Uri("http://voice.test/") });
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Voice:SlowEngineSeconds"] = "0.2" }).Build();
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var c = new VoiceController(db, new VoiceService(db, client, cfg), client, new Ctx(), audit);
        var claims = new[] { new Claim("scope", "roles:roleUpdate"), new Claim("scope", "users:usersList") };
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } };
        if (savedEngine != null) await c.SaveProfile(5, new ProfilePayload(savedEngine, savedVoice, null, savedAccent, 1.0));
        return (c, h);
    }

    [Theory]
    // saved engine, saved voice, saved accent, requested engine, requested voice, ask for the agent, Kokoro voice expected
    [InlineData("chatterbox", "default", "british", null, null, true, "bf_emma")]
    [InlineData("qwen", "designed-british", "british", null, null, true, "bf_emma")]
    [InlineData("chatterbox", "default", "american", null, null, true, "af_heart")]
    [InlineData("chatterbox", "default", "british", "qwen", "designed-american", true, "af_heart")]
    [InlineData(null, null, "american", "qwen", "designed-british", false, "bf_emma")]
    [InlineData("chatterbox", "default", "british", "chatterbox", null, true, "bf_emma")]
    public async Task The_kokoro_stand_in_keeps_the_accent(string? savedEngine, string? savedVoice, string savedAccent, string? engine, string? voice, bool forAgent, string expected)
    {
        var (c, h) = await Make(savedEngine, savedVoice, savedAccent);
        var r = await c.Speak(new SpeakPayload("Hello", engine, voice, null, null, forAgent ? 5 : null, true), CancellationToken.None);
        r.Should().BeOfType<FileContentResult>();
        h.Bodies.Last().Should().Contain("\"engine\":\"kokoro\"").And.Contain($"\"{expected}\"");
    }
}
