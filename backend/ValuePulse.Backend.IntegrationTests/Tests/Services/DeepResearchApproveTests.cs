using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Deep research Run (approve) against access: a plan edited onto a data product the person cannot use is refused with
/// an access error, and the plan never becomes runnable, so nothing is queried. In-memory database, stubbed access rules.
/// </summary>
public class DeepResearchApproveTests
{
    private sealed class Me : ICurrentUserContext
    {
        public long UserId => 13;
        public long CompanyId => 1;
        public long RoleId => 2;
    }

    private static async Task<(DeepResearchController Controller, DeepResearchStore Store, ResearchPlanState Plan)> Setup()
    {
        var db = new ValuePulse.Backend.Repository.AppDbContext(new DbContextOptionsBuilder<ValuePulse.Backend.Repository.AppDbContext>()
            .UseInMemoryDatabase("deep-research-approve-" + Guid.NewGuid()).Options);
        db.Products.Add(new ValuePulse.Backend.Models.DB.ProductDB { Id = 1, Name = "factory-test allowed", CompanyId = 1, Kit = "360", Status = "published" });
        db.Products.Add(new ValuePulse.Backend.Models.DB.ProductDB { Id = 2, Name = "factory-test restricted", CompanyId = 1, Kit = "360", Status = "published" });
        await db.SaveChangesAsync();
        // user 13 may ask about product 1 only
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>> allowed = new Dictionary<string, IReadOnlyDictionary<string, bool>>
        {
            ["1"] = new Dictionary<string, bool> { ["productAIChat"] = true },
            ["2"] = new Dictionary<string, bool> { ["productAIChat"] = false },
        };
        var evaluator = AgentAuditTests.Stub.Of<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>(m =>
            m.Name == "EvaluatePermissionsForManyAsync" ? Task.FromResult(allowed) : null);
        var store = new DeepResearchStore();
        var plan = store.Add(new ResearchPlanState { UserId = 13, SessionId = "chat-13", Question = "Why did hero appearances fall?" });
        var controller = new DeepResearchController(store, new DeepResearchAccess(db, evaluator), new Me(), null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity("test")) } },
        };
        return (controller, store, plan);
    }

    private static ResearchStep Data(long product, string q) => new() { Title = "Heroes", Question = q, Source = new ResearchSource { Kind = ResearchSource.Product, ProductId = product } };

    [Fact]
    public async Task APlanEditedOntoAProductThePersonCannotUseIsRefusedAndNothingRuns()
    {
        var (controller, store, plan) = await Setup();
        var body = new DeepResearchController.ApproveBody { Steps = new() { Data(1, "Count heroes per publisher"), Data(2, "Count restricted rows") } };

        var result = await controller.Approve(plan.Id, body, default);

        var refused = result.Should().BeOfType<ObjectResult>().Subject;
        refused.StatusCode.Should().Be(403);
        refused.Value!.GetType().GetProperty("message")!.GetValue(refused.Value).Should().Be("Step 2 uses a data product you can't use. Change its source or remove the step.");
        // the plan was not approved: no run can take it, so no step is queried
        plan.Phase.Should().Be(ResearchPlanState.Planned);
        plan.Steps.Should().BeEmpty();
        store.TakeApproved(13, "chat-13").Should().BeNull();
    }

    [Fact]
    public async Task APlanOnProductsThePersonCanUseIsApprovedOnce()
    {
        var (controller, store, plan) = await Setup();
        var body = new DeepResearchController.ApproveBody { Steps = new() { Data(1, "Count heroes per publisher") } };

        (await controller.Approve(plan.Id, body, default)).Should().BeOfType<OkObjectResult>();
        plan.Steps.Single().Source.Name.Should().Be("factory-test allowed");
        store.TakeApproved(13, "chat-13").Should().BeSameAs(plan);
    }
}
