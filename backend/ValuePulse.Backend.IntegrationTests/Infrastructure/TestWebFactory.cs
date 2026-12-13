using System.Security.Cryptography;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Custom WebApplicationFactory that boots the real ASP.NET Core app
/// so tests can talk to the live DI container, controllers, and hubs.
/// Override services here when you need to swap out real external
/// dependencies (ArangoDB, Azure Blob, OpenAI, etc.) for test doubles.
/// </summary>
public class TestWebFactory : WebApplicationFactory<Program>
{
    /// <summary>
    /// Additional configuration overrides for the test run.
    /// Set connection strings / feature flags from test fixtures.
    /// </summary>
    public Dictionary<string, string?> ConfigOverrides { get; } = new();

    private const string LocalPostgres =
        "Host=localhost;Port=5433;Database=valuepulse_test;Username=postgres;Password=postgres";

    public TestWebFactory()
    {
        // Program.cs reads connection strings while the builder is created, before the factory's
        // configuration callbacks run. Environment variables are visible at that point.
        var local = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ?? LocalPostgres;
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", local);
        Environment.SetEnvironmentVariable("ConnectionStrings__HangFireConnection", local);

        // The host refuses to start with a placeholder signing key, so each test run makes its own.
        Environment.SetEnvironmentVariable("Jwt__SigningKey", TestSigningKey);
    }

    private static readonly string TestSigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    private static readonly object DatabaseLock = new();
    private static bool _databaseReady;

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        EnsureTestDatabase(host.Services);
        return host;
    }

    /// <summary>
    /// Creates the local test database and its tables on first use. It does nothing to a
    /// database that already has tables, and it only runs for a database named "*_test".
    /// </summary>
    private static void EnsureTestDatabase(IServiceProvider services)
    {
        lock (DatabaseLock)
        {
            if (_databaseReady) return;

            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (db.Database.IsNpgsql()
                && db.Database.GetDbConnection().Database.EndsWith("_test", StringComparison.Ordinal))
                db.Database.EnsureCreated();

            _databaseReady = true;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((ctx, cfg) =>
        {
            // Load appsettings.Testing.json if present
            cfg.AddJsonFile("appsettings.Testing.json", optional: true);

            // Local Postgres for the test host; set TEST_POSTGRES_CONNECTION to point elsewhere.
            var local = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ?? LocalPostgres;
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = local,
                ["ConnectionStrings:HangFireConnection"] = local
            });

            // Caller-supplied overrides take precedence
            if (ConfigOverrides.Any())
                cfg.AddInMemoryCollection(ConfigOverrides);
        });

        builder.ConfigureServices(services =>
        {
            // Hangfire runs on an empty, offline storage in tests: no database connection, no workers.
            services.RemoveAll<IGlobalConfiguration>();
            services.AddSingleton<IGlobalConfiguration>(GlobalConfiguration.Configuration);
            services.RemoveAll<JobStorage>();
            var storage = new TestHangfireStorage();
            JobStorage.Current = storage;
            services.AddSingleton<JobStorage>(storage);
            var servers = services.Where(d => d.ImplementationType?.Name == "BackgroundJobServerHostedService"
                                              || d.ImplementationFactory?.Method.ReturnType.Name == "BackgroundJobServerHostedService").ToList();
            foreach (var d in servers) services.Remove(d);

            // Suppress noisy logs in tests
            services.AddLogging(lb =>
            {
                lb.ClearProviders();
                lb.AddConsole();
                lb.SetMinimumLevel(LogLevel.Warning);
            });
        });

        builder.ConfigureLogging(lb =>
        {
            lb.ClearProviders();
            lb.AddConsole();
            lb.SetMinimumLevel(LogLevel.Warning);
        });
    }

    /// <summary>
    /// Creates a pre-configured HttpClient with JSON accept headers.
    /// </summary>
    public HttpClient CreateApiClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Add("Accept", "application/json");
        return client;
    }
}
