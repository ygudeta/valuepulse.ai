using ValuePulse.Backend.IntegrationTests.Infrastructure;

namespace ValuePulse.Backend.IntegrationTests.Tests;

public class TestHostStartsTests : IClassFixture<TestWebFactory>
{
    private readonly TestWebFactory _factory;

    public TestHostStartsTests(TestWebFactory factory) => _factory = factory;

    [Fact]
    public async Task Host_starts_and_answers_an_http_request()
    {
        var client = _factory.CreateApiClient();

        var response = await client.GetAsync("/hangfire");

        // Any HTTP answer proves the host started; the dashboard must not be open without credentials.
        ((int)response.StatusCode).Should().NotBe(200);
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
