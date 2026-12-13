using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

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
        "Host=localhost;Port=5432;Database=valuepulse_test;Username=postgres;Password=postgres";

    public TestWebFactory()
    {
        // Program.cs reads connection strings while the builder is created, before the factory's
        // configuration callbacks run. Environment variables are visible at that point.
        var local = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ?? LocalPostgres;
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", local);
        Environment.SetEnvironmentVariable("ConnectionStrings__HangFireConnection", local);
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
