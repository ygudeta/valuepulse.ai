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

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((ctx, cfg) =>
        {
            // Load appsettings.Testing.json if present
            cfg.AddJsonFile("appsettings.Testing.json", optional: true);

            // Caller-supplied overrides take precedence
            if (ConfigOverrides.Any())
                cfg.AddInMemoryCollection(ConfigOverrides);
        });

        builder.ConfigureServices(services =>
        {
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
