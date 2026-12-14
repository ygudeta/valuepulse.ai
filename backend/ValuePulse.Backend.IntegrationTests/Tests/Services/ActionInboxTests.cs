using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A13: the inbox lists an ontology action only to someone its approve and reject endpoints would accept.</summary>
public class ActionInboxTests
{
    private const long Co = 1, Viewer = 1, Requester = 13, Someone = 15, Product = 5;

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private async Task<int> Listed(Action<ProductDB>? arrange = null, bool mayUpdate = true)
    {
        var product = new ProductDB { Id = Product, CompanyId = Co, Name = "factory-test product", Kit = "asset", Status = "active", OwnerId = Someone };
        arrange?.Invoke(product);
        _db.Products.Add(product);
        await _db.SaveChangesAsync();
        var pending = new[] { new OntologyActionRunDoc { ProductId = Product.ToString(), RequestedById = Requester } };
        var rule = ActionInbox.MayDecide(_db, Co, Viewer, _ => Task.FromResult(mayUpdate));
        return (await ActionInbox.DecidableAsync(pending, Viewer, rule)).Count;
    }

    private static List<UserLight> Custodian(long id) => new() { new UserLight { Id = id.ToString(), Name = "c", Status = "active" } };
    private static List<ProductApprovalPayload> Approver(long id) => new() { new ProductApprovalPayload { Step = 1, Signatory = id.ToString() } };

    [Fact]
    public async Task ProductUpdateAlone_IsNotEnough() => Assert.Equal(0, await Listed());

    [Fact]
    public async Task OtherPeoplesCustodiansAndApprovers_DoNotCount() =>
        Assert.Equal(0, await Listed(p => { p.Custodians = Custodian(Someone); p.Approvals = Approver(Someone); }));

    [Fact]
    public async Task Owner_IsListed() => Assert.Equal(1, await Listed(p => p.OwnerId = Viewer));

    [Fact]
    public async Task Custodian_IsListed() => Assert.Equal(1, await Listed(p => p.Custodians = Custodian(Viewer)));

    [Fact]
    public async Task NamedApprover_IsListed() => Assert.Equal(1, await Listed(p => p.Approvals = Approver(Viewer)));

    [Fact]
    public async Task Custodian_WithoutProductUpdate_IsNotListed() =>
        Assert.Equal(0, await Listed(p => p.Custodians = Custodian(Viewer), mayUpdate: false));

    [Fact]
    public async Task AProductOfAnotherCompany_IsNotListed() =>
        Assert.Equal(0, await Listed(p => { p.CompanyId = 2; p.OwnerId = Viewer; }));
}
