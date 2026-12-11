using System;
using System.Collections.Generic;
using System.Linq;
using ValuePulse.Backend.Models.API.BI;

namespace ValuePulse.Backend.API.Hubs.Dashboard;

/// <summary>
/// Places widgets on the 12-column board with no holes: each zone (headline KPIs, trends, drivers) is split into
/// balanced rows and every row's widgets share the full width (1 -> 12, 2 -> 6+6, 3 -> 4+4+4, 4 -> 3x4).
/// </summary>
public static class DashboardLayoutPacker
{
    public const int Columns = 12;

    /// <summary>Row sizes for <paramref name="count"/> items, at most <paramref name="max"/> per row, as even as possible.</summary>
    public static List<int> RowSizes(int count, int max, bool remainderFirst = false)
    {
        if (count <= 0) return new List<int>();
        var rows = (int)Math.Ceiling(count / (double)max);
        var baseSize = count / rows;
        var extra = count % rows;
        // larger rows first by default (5 -> 3+2); remainderFirst puts the smaller row first (3 -> 1+2)
        var sizes = Enumerable.Range(0, rows).Select(i => baseSize + (i < extra ? 1 : 0)).ToList();
        if (remainderFirst) sizes.Reverse();
        return sizes;
    }

    /// <summary>Packs one zone starting at row <paramref name="y"/>; returns the next free row.</summary>
    public static int Pack(IReadOnlyList<WidgetCommon> widgets, int y, int height, int maxPerRow, bool remainderFirst = false)
    {
        var i = 0;
        foreach (var size in RowSizes(widgets.Count, maxPerRow, remainderFirst))
        {
            var width = Columns / size;
            var x = 0;
            for (var k = 0; k < size; k++, i++)
            {
                // last widget in a row absorbs any rounding so the row always reaches column 12
                var w = k == size - 1 ? Columns - x : width;
                widgets[i].Grid = new GridPosition { X = x, Y = y, W = w, H = height };
                x += w;
            }
            y += height;
        }
        return y;
    }

    /// <summary>Hero KPIs (2 high, up to 4 per row), trends (6 high, up to 2 per row, a single one full width first), drivers (5 high, up to 3 per row).</summary>
    public static int Layout(List<WidgetCommon> heroes, List<WidgetCommon> trends, List<WidgetCommon> drivers, int startY)
    {
        var y = Pack(heroes, startY, 2, 4);
        // a map needs room to read: its own full-width row, right after the headline numbers
        var maps = trends.Concat(drivers).Where(w => w.Type == "map" || w.Type == "seatmap").ToList();
        trends = trends.Except(maps).ToList();
        drivers = drivers.Except(maps).ToList();
        y = Pack(maps, y, 7, 1);
        y = Pack(trends, y, 6, 2, remainderFirst: true);
        return Pack(drivers, y, 5, 3);
    }
}
