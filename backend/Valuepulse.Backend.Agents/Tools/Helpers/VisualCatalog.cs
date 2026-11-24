using System.Text;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Every visual the board can draw, told to the dashboard planner the way a designer would know it: what question it
    /// answers, what it needs, and when it is the wrong choice. The `visualPattern` token is what the planner writes.
    /// </summary>
    public static class VisualCatalog
    {
        public static string Block(bool hasTime) => new StringBuilder()
            .AppendLine("# VISUAL CATALOGUE (set `visualPattern` to the token in brackets)")
            .AppendLine("Pick the visual that answers the question most directly for a business reader. A specific visual (maps, seat map) beats a generic chart whenever the data fits it.")
            .AppendLine("- [Scalar] Headline number (KPI card, compared with the previous period automatically). One measure, no breakdown. For the 2-4 numbers the audience checks first.")
            .AppendLine(hasTime
                ? "- [Trend] Line/area over months (or weeks). One time dimension + 1-3 measures, optionally split by one category with few values. For direction and change."
                : "- [Trend] (not available: no time field in scope).")
            .AppendLine("- [Ranking] Bar chart, top N of a category. For 'which ones lead/lag'. Never for geography when a map fits, never for flows between places.")
            .AppendLine("- [Composition] Donut/treemap of shares of a total. For mix (fare-class mix, channel share). Additive measures only, at most ~8 parts.")
            .AppendLine("- [Correlation] Scatter of two measures across >12 entities (routes, stores). For 'what drives what' and outliers (e.g. load factor vs yield by route).")
            .AppendLine("- [Distribution] Box plot of one measure across a category. For spread and outliers of prices, durations.")
            .AppendLine("- [Hierarchy] Sunburst/treemap of a parent over a child (region > station). Totals only.")
            .AppendLine("- [Flow] Sankey of stages or categories flowing into others (channel > fare class > status). NOT for places: use PathMap when both ends are locations.")
            .AppendLine("- [Time pattern] Heatmap of weekday x hour from a timestamp. For when things happen.")
            .AppendLine($"- [{GeoWidgets.PointMap}] Points on a map at each place with coordinates (airports, stores, sites), sized and coloured by measures. dimensions: the place; the coordinates are added for you.")
            .AppendLine($"- [{GeoWidgets.Choropleth}] Regions shaded by a value: country, US state, US county (name or FIPS) or ZIP code. dimensions: exactly one region field (e.g. Airport · State, Destination airport · Country). For 'by state / by country / by market'.")
            .AppendLine($"- [{GeoWidgets.PathMap}] Curved lines between two places on a map (flight paths, routes, shipping lanes, O&D markets); line width and colour = measures. dimensions: exactly two location fields of the same kind, origin first then destination (e.g. Origin Airport, Destination Airport); coordinates are added for you. Use whenever the request mentions routes, paths, lanes, network or origin-destination.")
            .AppendLine($"- [{GeoWidgets.SeatMap}] An aircraft drawn seat by seat from its real cabin layout (Delta One/First, Premium Select, Comfort+, Main), each cabin shaded by its value, total or per seat; the reader switches aircraft. dimensions: the fare class (or cabin) field; the aircraft type is added for you through the flight. metrics: additive measures (revenue, bookings) - the visual divides by the cabin's seats itself. Use for price/revenue/bookings per seat, cabin mix, premium vs economy.")
            .AppendLine("- [Table] Detail rows when exact values matter (top flights, exceptions list).")
            .ToString();
    }
}
