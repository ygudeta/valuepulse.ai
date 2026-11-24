using ValuePulse.Backend.Models.API.BI;
using Valuepulse.Backend.Agents.Agents.Dashboard;

namespace ValuePulse.Backend.API.Hubs.Dashboard;

/// <summary>
/// A migrated dashboard keeps the source's layout: each widget goes where its visual was (fractions of the page ->
/// the 12-column grid), overlaps pushed down, and widgets without a source visual below them.
/// </summary>
public static class DashboardReferenceLayout
{
    public static void Apply(List<WidgetCommon> widgets, Func<WidgetCommon, ReferenceVisual?> slotOf, int startY, double aspect)
    {
        // rows of the grid on a full-width page of this shape (a grid row is about 0.43 of a column's width)
        var pageRows = Math.Clamp(12 * aspect * 2.3, 8, 60);
        var placed = new List<GridPosition>();
        var withSlot = widgets.Where(w => slotOf(w) != null).OrderBy(w => slotOf(w)!.Y).ThenBy(w => slotOf(w)!.X).ToList();
        foreach (var w in withSlot)
        {
            var v = slotOf(w)!;
            var kpi = w.Type is "kpi" or "gauge";
            var x = Math.Clamp((int)Math.Round(v.X * 12), 0, 11);
            var width = Math.Clamp((int)Math.Round(v.W * 12), kpi ? 2 : 3, 12);
            if (x + width > 12) x = Math.Max(0, 12 - width);
            var height = Math.Max(kpi ? 2 : 4, (int)Math.Round(v.H * pageRows));
            var grid = new GridPosition { X = x, Y = startY + (int)Math.Round(v.Y * pageRows), W = width, H = height };
            // push down until it overlaps nothing placed
            while (placed.Any(p => p.X < grid.X + grid.W && grid.X < p.X + p.W && p.Y < grid.Y + grid.H && grid.Y < p.Y + p.H))
                grid.Y = placed.Where(p => p.X < grid.X + grid.W && grid.X < p.X + p.W && p.Y < grid.Y + grid.H && grid.Y < p.Y + p.H).Max(p => p.Y + p.H);
            w.Grid = grid;
            placed.Add(grid);
        }
        // pull each widget up into empty rows above it (the source had title bars and margins)
        foreach (var g in placed.OrderBy(p => p.Y))
            while (g.Y > startY && !placed.Any(p => p != g && p.X < g.X + g.W && g.X < p.X + p.W && p.Y < g.Y && g.Y - 1 < p.Y + p.H))
                g.Y--;
        // widgets with no source visual go below, packed
        var rest = widgets.Where(w => slotOf(w) == null).ToList();
        if (rest.Count > 0)
            DashboardLayoutPacker.Pack(rest, placed.Count == 0 ? startY : placed.Max(p => p.Y + p.H), 5, 3);
    }
}
