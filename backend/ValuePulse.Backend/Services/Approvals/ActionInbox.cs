using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Approvals;

/// <summary>Which pending ontology actions a person sees in the inbox: the same rules as deciding them.</summary>
public static class ActionInbox
{
    /// <summary>What the approve and reject endpoints require: productUpdate, and being one of the product's deciders.</summary>
    public static Func<long, Task<bool>> MayDecide(AppDbContext db, long companyId, long viewerId, Func<long, Task<bool>> mayUpdateProduct) =>
        async productId =>
        {
            var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId);
            return product != null && OntologyActionService.IsDecider(product, viewerId) && await mayUpdateProduct(productId);
        };

    public static async Task<List<OntologyActionRunDoc>> DecidableAsync(IEnumerable<OntologyActionRunDoc> pending, long viewerId, Func<long, Task<bool>> mayDecide)
    {
        var allowed = new Dictionary<long, bool>();
        var result = new List<OntologyActionRunDoc>();
        foreach (var run in pending)
        {
            if (run.Status != "pending" || run.RequestedById == viewerId || !long.TryParse(run.ProductId, out var pid)) continue;
            if (!allowed.TryGetValue(pid, out var ok)) allowed[pid] = ok = await mayDecide(pid);
            if (ok) result.Add(run);
        }
        return result;
    }
}
