using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>N3: errors never carry a stack trace, path or header; a broken mail server is a plain 503.</summary>
public class SafeErrorResponseTests
{
    private const string Unreachable = "The mail server isn't reachable.";

    // ---- the global handler, on a host in Development, where WebApplication adds the developer exception page (A4)
    // A small host, not the whole app: booting that in Development would reach for the developer's databases.

    [Fact]
    public async Task Unhandled_exception_in_Development_is_a_generic_problem_with_a_trace_id()
    {
        const string token = "factory-test-token-value";
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.UseSafeErrorResponses();
        app.MapGet("/boom", string () => throw new InvalidOperationException("secret-marker in /Users/someone/repo"));
        await app.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/boom");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);

        var response = await app.GetTestClient().SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        JsonDocument.Parse(body).RootElement.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
        foreach (var secret in new[] { token, "Bearer", "HEADERS", "secret-marker", "InvalidOperationException", "Exception", "   at ", "/Users/" })
            body.Should().NotContain(secret);
    }

    // ---- a path can hold a secret (a share link's token), so the server log names the route, not the path

    private sealed class CapturingLogs : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level)) Lines.Add(formatter(state, exception));
        }
        public void Dispose() { }
    }

    [Fact]
    public async Task Unhandled_exception_is_logged_with_the_route_template_not_the_path()
    {
        var logs = new CapturingLogs();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().AddProvider(logs);
        await using var app = builder.Build();
        app.UseSafeErrorResponses();
        app.MapGet("/files/public/{token}", string (string token) => throw new InvalidOperationException("boom"));
        await app.StartAsync();

        await app.GetTestClient().GetAsync("/files/public/factory-test-share-token");

        logs.Lines.Should().Contain(l => l.Contains("/files/public/{token}"));
        logs.Lines.Should().NotContain(l => l.Contains("factory-test-share-token"));
    }

    // ---- mail endpoints (A2, A3)

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => 1;
        public long CompanyId => 10;
        public long RoleId => 1;
    }

    /// <summary>Mail settings whose IMAP and SMTP host can't be read without the given failure, so it is thrown from
    /// inside the mail service's connect call.</summary>
    private sealed class FailingMailConfig(Exception failure) : IConfiguration
    {
        public string? this[string key] { get => key is "Collab:ImapHost" or "Collab:SmtpHost" ? throw failure : null; set { } }
        public IConfigurationSection GetSection(string key) => throw new NotSupportedException();
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => throw new NotSupportedException();
    }

    private static CollabController Controller(IConfiguration config)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CollabMailboxes.Add(new CollabMailboxDb { CompanyId = 10, UserId = 1, Address = "factory-test@collab.local" });
        db.SaveChanges();
        var mail = new CollabMailService(db, config, NullLogger<CollabMailService>.Instance, new ServiceCollection().BuildServiceProvider());
        return new CollabController(null!, mail, null!, null!, new Ctx(), null!, NullLogger<CollabController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static void ShouldBeUnreachable(ActionResult result)
    {
        var response = result.Should().BeOfType<ObjectResult>().Subject;
        response.StatusCode.Should().Be(503);
        response.ContentTypes.Should().Contain("application/problem+json");
        var problem = response.Value.Should().BeOfType<ProblemDetails>().Subject;
        problem.Extensions["message"].Should().Be(Unreachable);
        problem.Detail.Should().BeNull();
    }

    public static TheoryData<Exception> MailFailures => new()
    {
        new MailKit.Net.Imap.ImapProtocolException("The IMAP server has unexpectedly disconnected."),
        new MailKit.Net.Smtp.SmtpProtocolException("The SMTP server has unexpectedly disconnected."),
        new MailKit.ServiceNotConnectedException("not connected"),
        new IOException("broken pipe"),
        new TimeoutException("timed out"),
    };

    [Theory]
    [MemberData(nameof(MailFailures))]
    public async Task Mail_endpoints_answer_503_for_connection_failures(Exception failure)
    {
        var c = Controller(new FailingMailConfig(failure));

        ShouldBeUnreachable(await c.Folders(default));
        ShouldBeUnreachable(await c.Messages(null, null, 0, default));
        ShouldBeUnreachable(await c.Message(null, 1, default));
        ShouldBeUnreachable(await c.Attachment(null, 1, 0, default));
    }

    [Fact]
    public async Task A_mail_server_that_drops_the_connection_is_a_503()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accept = Task.Run(async () => (await listener.AcceptTcpClientAsync()).Close());
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Collab:ImapHost"] = "127.0.0.1",
                ["Collab:ImapPort"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(),
            }).Build();

            ShouldBeUnreachable(await Controller(config).Folders(default));
            await accept;
        }
        finally { listener.Stop(); }
    }

    // ---- the same drop over HTTP: real routing, safe handler and MailKit (A2)

    private sealed class CollabOnly : ControllerFeatureProvider
    {
        protected override bool IsController(TypeInfo type) => type.AsType() == typeof(CollabController);
    }

    private sealed class Activator(Func<object> create) : IControllerActivator
    {
        public object Create(ControllerContext context) => create();
        public void Release(ControllerContext context, object controller) { }
    }

    [Fact]
    public async Task Mail_folders_over_HTTP_with_a_dropping_server_is_a_503_without_the_token()
    {
        const string token = "factory-test-token-value";
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accept = Task.Run(async () => (await listener.AcceptTcpClientAsync()).Close());
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Collab:ImapHost"] = "127.0.0.1",
                ["Collab:ImapPort"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(),
            }).Build();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Services.AddAuthentication();
            builder.Services.AddAuthorization();
            builder.Services.AddControllers()
                .AddApplicationPart(typeof(CollabController).Assembly)
                .ConfigureApplicationPartManager(parts =>
                {
                    parts.FeatureProviders.Remove(parts.FeatureProviders.OfType<ControllerFeatureProvider>().Single());
                    parts.FeatureProviders.Add(new CollabOnly());
                });
            builder.Services.AddSingleton<IControllerActivator>(new Activator(() => Controller(config)));
            await using var app = builder.Build();
            app.UseSafeErrorResponses();
            // a signed-in user with CollabIQ access; checking the token is not under test here
            app.Use((context, next) =>
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scope", "collabiq:collabAccess")], "test"));
                return next(context);
            });
            app.MapControllers().AllowAnonymous();
            await app.StartAsync();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/collab/mail/folders");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);

            var response = await app.GetTestClient().SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();

            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
            JsonDocument.Parse(body).RootElement.GetProperty("message").GetString().Should().Be(Unreachable);
            foreach (var secret in new[] { token, "Bearer", "HEADERS", "Exception", "   at ", "/Users/" })
                body.Should().NotContain(secret);
            await accept;
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task An_unreachable_mail_server_keeps_its_502()
    {
        var result = await Controller(new FailingMailConfig(new SocketException())).Folders(default);

        result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(502);
    }
}
