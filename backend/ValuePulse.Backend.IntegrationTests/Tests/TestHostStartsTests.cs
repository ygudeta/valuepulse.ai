using Hangfire;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.IntegrationTests.Infrastructure;

namespace ValuePulse.Backend.IntegrationTests.Tests;

public class TestHostStartsTests : IClassFixture<TestWebFactory>
{
    private readonly TestWebFactory _factory;

    public TestHostStartsTests(TestWebFactory factory) => _factory = factory;

    [Fact]
    public async Task Host_starts_and_answers_an_http_request()
    {
        // The dashboard sets an antiforgery cookie that is https only.
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/hangfire");

        // An HTTP answer proves the host started; the dashboard must not be open without credentials.
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void Hangfire_is_offline_and_runs_no_job_server_in_tests()
    {
        _factory.Services.GetRequiredService<JobStorage>().Should().BeOfType<TestHangfireStorage>();

        _factory.Services.GetServices<IHostedService>()
            .Select(s => s.GetType().Name)
            .Should().NotContain("BackgroundJobServerHostedService");
    }

    [Fact]
    public void Test_connection_strings_do_not_use_a_staging_host()
    {
        var config = _factory.Services.GetService(typeof(Microsoft.Extensions.Configuration.IConfiguration))
            as Microsoft.Extensions.Configuration.IConfiguration;

        config!["ConnectionStrings:DefaultConnection"].Should().Contain("localhost");
        config["ConnectionStrings:HangFireConnection"].Should().Contain("localhost");
    }
}
