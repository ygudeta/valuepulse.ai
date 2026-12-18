using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkTracker;

/// <summary>
/// The two recorded values of an item: its cost and the merge date of a pull request link. Both live in the append-only
/// history (the latest entry wins, and says who recorded it), so there is no second copy to drift from it.
/// </summary>
public static class WorkRecorded
{
    public const string CostField = "cost (USD)", MergedType = "link.merged";

    public static async Task<Dictionary<long, decimal>> CostsAsync(AppDbContext db, long companyId, List<long> itemIds, CancellationToken ct)
    {
        var rows = await db.WorkItemEvents.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.Field == CostField && e.ItemId != null && itemIds.Contains(e.ItemId.Value))
            .Select(e => new { e.Id, ItemId = e.ItemId!.Value, e.NewValue }).ToListAsync(ct);
        var costs = new Dictionary<long, decimal>();
        foreach (var e in rows.OrderBy(e => e.Id))
            if (decimal.TryParse(e.NewValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var cost)) costs[e.ItemId] = cost;
            else costs.Remove(e.ItemId); // cleared
        return costs;
    }

    /// <summary>By link id: the merge date ("yyyy-MM-dd") and the account that recorded it.</summary>
    public static async Task<Dictionary<long, (string Date, long By)>> MergesAsync(AppDbContext db, long companyId, List<long> itemIds, CancellationToken ct)
    {
        var rows = await db.WorkItemEvents.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.Type == MergedType && e.ItemId != null && itemIds.Contains(e.ItemId.Value))
            .ToListAsync(ct);
        var merges = new Dictionary<long, (string, long)>();
        foreach (var e in rows.OrderBy(e => e.Id))
        {
            if (!long.TryParse(e.Field, out var link)) continue;
            if (e.NewValue == null) merges.Remove(link);
            else merges[link] = (e.NewValue, e.ActorId);
        }
        return merges;
    }
}
