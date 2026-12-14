using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>One role name inside another (address_id and billing_address_id): both columns must stay selectable.</summary>
public class OntologyRolePlayingOverlapTests
{
    [Theory]
    [InlineData("address_id", "billing_address_id", "billing_address_id", "billing_address_id")]
    [InlineData("address_id", "billing_address_id", "address_id", "address_id")]
    [InlineData("address_id", "billing_address_id", "HAS_BILLING_ADDRESS", "billing_address_id")]
    [InlineData("address_id", "billing_address_id", "billing address", "billing_address_id")]
    [InlineData("address_id", "billing_address_id", "HAS_ADDRESS", "address_id")]
    [InlineData("team_id", "home_team_id", "home_team_id", "home_team_id")]
    [InlineData("team_id", "home_team_id", "team_id", "team_id")]
    [InlineData("user_id", "assigned_user_id", "assigned_user_id", "assigned_user_id")]
    [InlineData("AddressID", "BillingAddressID", "BillingAddressID", "BillingAddressID")]
    public void The_named_column_is_picked_when_role_names_overlap(string first, string second, string via, string expected)
    {
        var pairs = new List<(string LeftCol, string RightCol)> { (first, "id"), (second, "id") };
        var (narrowed, error) = OntologyGraphExplorerService.NarrowRolePairs(pairs, via, any: false);
        error.Should().BeNull();
        narrowed.Should().Equal((expected, "id"));
    }

    [Fact]
    public void Columns_on_the_previous_side_overlap_the_same_way()
    {
        var pairs = new List<(string LeftCol, string RightCol)> { ("id", "address_id"), ("id", "billing_address_id") };
        var (narrowed, error) = OntologyGraphExplorerService.NarrowRolePairs(pairs, "billing_address_id", any: false);
        error.Should().BeNull();
        narrowed.Should().Equal(("id", "billing_address_id"));
    }

    [Theory]
    [InlineData("HAS_LOCATION")]
    [InlineData("")]
    public void Words_naming_neither_column_are_still_an_error(string via)
    {
        var pairs = new List<(string LeftCol, string RightCol)> { ("address_id", "id"), ("billing_address_id", "id") };
        var (_, error) = OntologyGraphExplorerService.NarrowRolePairs(pairs, via, any: false);
        error.Should().Be("address_id, billing_address_id");
    }
}
