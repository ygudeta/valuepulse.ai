using System.Net;
using ValuePulse.Backend.IntegrationTests.Infrastructure;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>The drill, records and export endpoints are never reachable without signing in; nothing is returned for an anonymous caller.
/// (Body validation and the access checks run behind sign-in and are proven in the UI journey and in WidgetDrillSqlTests.)</summary>
[Collection("Integration")]
public class BiDrillControllerTests : IClassFixture<TestWebFactory>
{
    private readonly ApiTestClient _client;

    public BiDrillControllerTests(TestWebFactory factory) => _client = new ApiTestClient(factory.CreateApiClient());

    [Theory]
    [InlineData("drill")]
    [InlineData("drill/levels")]
    [InlineData("records")]
    [InlineData("records/export")]
    [InlineData("export")]
    [Trait("Category", "Integration")]
    public async Task Anonymous_callers_get_no_rows_and_no_file(string tail)
    {
        var res = await _client.PostRawAsync($"/bi/factory-test-none/widgets/factory-test-none/{tail}", new { page = 1, format = "csv" });
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        res.RawBody.Should().NotContain("rows");
    }
}
