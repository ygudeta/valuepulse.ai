using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// What a subject-matter expert brings to a dashboard: who reads it, the decisions they make, the industry's standard
    /// KPIs (with their definitions) and the visuals those people expect. Chosen from the data and the request, so the
    /// planner designs like an analyst who knows the business instead of filling a generic cockpit.
    /// </summary>
    public static class IndustryPlaybooks
    {
        private sealed record Playbook(string Name, Regex Signal, string Body);

        private static readonly List<Playbook> All = new()
        {
            new("Airline", new Regex(@"(?i)\b(airline|aircraft|airport|flight|fare.?class|cabin|pnr|itinerar|load.?factor|delta.?one|crew|tail.?number)"), @"
AUDIENCES AND THEIR DECISIONS
- Revenue management / pricing: which fares to open or close, cabin and fare-class mix, overbooking, where yield is leaking. Reads price and revenue per seat, per cabin, per route, and how they move.
- Network planning: which routes to add, cut or up-gauge; frequency and aircraft assignment. Reads route revenue, load factor, stage length, connectivity.
- Operations (OCC, stations): on-time, delays and causes, turn times, disruptions. Reads OTP, delay minutes by cause and station, when delays happen.
- Commercial / loyalty / distribution: channel mix, ancillary revenue, loyalty tiers, direct vs indirect.
STANDARD KPIs (use these names; compute only from fields that exist)
- Average fare = passenger revenue / passengers (or bookings), by cabin / fare class / route. 'Price per seat' = revenue / seats sold, or per available seat when capacity is known.
- RASM / PRASM = (passenger) revenue / available seat miles (seats x distance). Yield = passenger revenue / revenue passenger miles (passengers x distance).
- Load factor = passengers (RPM) / seats (ASM). Premium share = premium-cabin revenue / total revenue. Fare-class mix = share of bookings by fare class.
- Ancillary revenue per passenger; cancellation / no-show rate; booking lead time (days from booking to departure) - the booking curve.
- OTP = flights arriving within 15 min of schedule / flights operated; completion factor; average delay minutes; delay minutes by cause.
SIGNATURE VISUALS
- Price or revenue per seat by cabin -> SeatMap (per seat), one aircraft at a time, the reader switches type.
- Routes / flight paths / O&D markets -> PathMap (line width = revenue or passengers); route count or distinct routes as a Scalar.
- Revenue or passengers by origin/destination market -> Choropleth (country or US state); hubs and stations -> PointMap.
- Yield and load factor together across routes -> Correlation (finds under-priced full routes and empty expensive ones).
- Fare-class or cabin mix -> Composition; average fare by month and cabin -> Trend; booking curve by days before departure -> Trend.
- Delays: by cause -> Ranking/Composition, weekday x hour -> Time pattern, by station -> PointMap.
AVOID: averaging averages across cabins; summing load factors; a Sankey or chord for routes between airports (that is a PathMap)."),

            new("Retail & e-commerce", new Regex(@"(?i)\b(retail|store|sku|basket|order_line|cart|merchandis|pos\b|e-?commerce|shopper|product_category)"), @"
AUDIENCES: merchandising (assortment, pricing, markdowns), store operations (sales per store, staffing), e-commerce (conversion, funnel), supply (stock-outs, inventory).
STANDARD KPIs: net sales; units; average order value = sales / orders; units per transaction; gross margin % = (sales - COGS) / sales; sell-through = units sold / units received; inventory turns; stock-out rate; same-store sales growth; conversion = orders / sessions; return rate.
SIGNATURE VISUALS: sales by store -> PointMap; by state/region -> Choropleth; category > subcategory -> Hierarchy; funnel stages -> Flow; margin vs volume by SKU -> Correlation; sales by weekday x hour -> Time pattern; weekly sales vs last year -> Trend.
AVOID: margin % summed across categories; pies with more than 8 slices."),

            new("Banking & financial services", new Regex(@"(?i)\b(loan|deposit|account_balance|transaction|card|credit|delinquen|branch|portfolio|aum|interest_rate|chargeback|kyc)"), @"
AUDIENCES: retail banking (balances, growth, branches), credit risk (delinquency, losses), payments/fraud (volume, fraud rate), treasury (NIM, liquidity).
STANDARD KPIs: deposits and loans outstanding; net interest margin; delinquency rate (30/60/90+ days past due / outstanding); charge-off rate; fraud rate (bps of volume); transaction volume and value; cost-to-income; customer acquisition and attrition.
SIGNATURE VISUALS: balances over time -> Trend; delinquency buckets -> Composition/Trend; branches -> PointMap; exposure by state -> Choropleth; transaction flows between channels -> Flow; risk vs return by segment -> Correlation; fraud by hour -> Time pattern.
AVOID: averaging rates without weights; mixing stocks (balances) and flows (transactions) in one total."),

            new("Insurance", new Regex(@"(?i)\b(policy|premium|claim|underwrit|insured|loss_ratio|actuar|coverage)"), @"
AUDIENCES: underwriting (pricing, risk selection), claims (frequency, severity, cycle time), distribution (agents, channels).
STANDARD KPIs: gross written premium; loss ratio = incurred losses / earned premium; combined ratio; claim frequency = claims / exposures; severity = losses / claims; claim cycle time; retention.
SIGNATURE VISUALS: loss ratio by state -> Choropleth; claims trend -> Trend; severity distribution -> Distribution; line of business > product -> Hierarchy; frequency vs severity by segment -> Correlation."),

            new("Healthcare", new Regex(@"(?i)\b(patient|encounter|admission|diagnos|icd|cpt|provider|clinic|hospital|readmission|bed|payer|claim_line)"), @"
AUDIENCES: hospital operations (beds, throughput, ED), quality (readmissions, outcomes), finance / revenue cycle (denials, AR days), population health.
STANDARD KPIs: admissions; average length of stay; bed occupancy; 30-day readmission rate; ED wait time; denial rate; days in AR; cost per case; patient satisfaction.
SIGNATURE VISUALS: facilities -> PointMap; patients by county/ZIP -> Choropleth (county or ZIP); arrivals by weekday x hour -> Time pattern; patient flow between departments -> Flow; length of stay distribution -> Distribution.
AVOID: averaging rates across facilities without weights; exposing patient-level detail."),

            new("Manufacturing & supply chain", new Regex(@"(?i)\b(plant|production|work_order|machine|oee|scrap|yield_rate|defect|bom|supplier|inventory|warehouse|shipment|lead_time)"), @"
AUDIENCES: plant operations (OEE, downtime, scrap), quality (defects, first-pass yield), supply chain (supplier on-time, inventory, lead times), logistics.
STANDARD KPIs: OEE = availability x performance x quality; downtime hours by cause; scrap rate; first-pass yield; supplier on-time in-full; inventory days of supply; order fill rate; lead time.
SIGNATURE VISUALS: plants/warehouses -> PointMap; supplier to plant to customer lanes -> PathMap; downtime by cause -> Ranking/Composition; production by shift x weekday -> Time pattern; material flow -> Flow."),

            new("Logistics & transportation", new Regex(@"(?i)\b(shipment|lane|carrier|freight|parcel|delivery|route_id|depot|truck|vessel|container|pickup)"), @"
AUDIENCES: network / lane planning, carrier management, last-mile operations.
STANDARD KPIs: on-time delivery %; cost per shipment / per mile; lane volume; transit time; capacity utilization; damage / exception rate.
SIGNATURE VISUALS: lanes origin -> destination -> PathMap; depots -> PointMap; deliveries by ZIP -> Choropleth (ZIP); exceptions by hour -> Time pattern."),

            new("Telecom", new Regex(@"(?i)\b(subscriber|arpu|churn|cell_site|tower|msisdn|data_usage|dropped_call|plan_type)"), @"
STANDARD KPIs: subscribers; ARPU; churn rate; data usage per subscriber; dropped-call rate; network availability.
SIGNATURE VISUALS: sites -> PointMap; churn by state/county -> Choropleth; usage by hour -> Time pattern; plan mix -> Composition."),

            new("SaaS & digital", new Regex(@"(?i)\b(subscription|mrr|arr|tenant|workspace|seat_count|trial|churn|active_user|feature_usage|session)"), @"
STANDARD KPIs: MRR/ARR; net revenue retention; logo churn; expansion; DAU/MAU; activation rate; trial conversion.
SIGNATURE VISUALS: MRR movements (new, expansion, churn) -> Flow or Trend; customers by country -> Choropleth; usage by weekday x hour -> Time pattern; retention cohorts -> Trend."),

            new("Hospitality", new Regex(@"(?i)\b(hotel|room_night|occupancy|adr|revpar|reservation|property|guest)"), @"
STANDARD KPIs: occupancy; ADR = room revenue / rooms sold; RevPAR = room revenue / rooms available; booking lead time; cancellation rate; channel mix.
SIGNATURE VISUALS: properties -> PointMap; guest origin by country -> Choropleth; booking curve -> Trend; channel mix -> Composition."),

            new("Energy & utilities", new Regex(@"(?i)\b(meter|kwh|outage|feeder|substation|consumption|generation|grid|tariff)"), @"
STANDARD KPIs: consumption; peak demand; SAIDI/SAIFI (outage duration/frequency); losses; revenue per kWh.
SIGNATURE VISUALS: substations/assets -> PointMap; consumption by county/ZIP -> Choropleth; load by hour x weekday -> Time pattern; outages by cause -> Ranking."),
        };

        /// <summary>A ready-made dashboard for a role: what it covers and the prompt that builds it.</summary>
        public sealed record Template(string Id, string Title, string Audience, string Icon, string Visuals, string Prompt);

        private static readonly Dictionary<string, (List<Template> Templates, List<string> Asks)> Starters = new()
        {
            ["Airline"] = (new()
            {
                new("airline-ceo", "CEO Overview", "CEO / executive team", "tabler--building-skyscraper", "KPIs · seat map · route map · trends",
                    "Build a CEO dashboard with these tabs, in order: Commercial · Revenue Mgmt; Commercial · Marketing Intel; Operations · Flight Ops; Operations · Crew Ops; Operations · Network Planning; Operations · Maintenance. Each tab starts with its headline KPIs, then the most fitting visuals."),
                new("airline-rm", "Revenue Management", "Revenue management & pricing", "tabler--currency-dollar", "Seat map · fare mix · yield trend",
                    "Build a revenue management dashboard: average price and revenue per seat by cabin for every aircraft (seat map), fare-class mix, average fare trend by cabin, revenue by route on a map, and the routes where load factor and yield diverge."),
                new("airline-occ", "Operations Control", "OCC / flight operations", "tabler--plane-departure", "OTP · delay heatmap · airport map",
                    "Build an operations control dashboard: on-time performance, delay rate and average delay; delays by cause; when delays happen by weekday and hour; and delay rate by departure airport on a map."),
                new("airline-network", "Network Planning", "Network planning", "tabler--route", "Path map · load factor vs revenue",
                    "Build a network planning dashboard: every route on a path map sized by revenue, route revenue per weekly flight, load factor versus revenue per flight by route, and passengers by destination country."),
                new("airline-crew", "Crew & Compliance", "Crew scheduling", "tabler--users-group", "FAR 117 · duty heatmap · bases",
                    "Build a crew compliance dashboard: FAR 117 compliance rate and its trend, rest hours, duty starts by weekday and hour, and crew headcount by base airport on a map."),
                new("airline-mx", "Maintenance & Reliability", "Maintenance / tech ops", "tabler--tool", "Spend · MEL · duration spread",
                    "Build a maintenance dashboard: total maintenance spend and its trend, MEL deferral rate, spend by check type, check duration spread by type, and fleet age versus utilization by aircraft type."),
            }, new()
            {
                "Average price per seat by cabin for every aircraft",
                "Every route on a map, sized by revenue",
                "When delays happen, by weekday and hour",
                "FAR 117 compliance by crew base",
            }),
            ["Retail & e-commerce"] = (new()
            {
                new("retail-exec", "Executive Overview", "Leadership", "tabler--building-store", "Sales · margin · stores map", "Build an executive retail dashboard: net sales, gross margin and average order value with trends, sales by store on a map, category mix, and margin versus volume by product."),
                new("retail-merch", "Merchandising", "Merchandising & pricing", "tabler--tags", "Category tree · sell-through", "Build a merchandising dashboard: sales by category and subcategory, sell-through, markdown impact and the best and worst sellers."),
            }, new() { "Sales by store on a map", "Category mix and margin", "Sales by weekday and hour" }),
            ["Banking & financial services"] = (new()
            {
                new("bank-exec", "Executive Overview", "Leadership", "tabler--building-bank", "Balances · NIM · risk", "Build an executive banking dashboard: deposits and loans outstanding with trends, delinquency buckets, branches on a map and exposure by state."),
                new("bank-risk", "Credit Risk", "Risk", "tabler--shield-half", "Delinquency · charge-offs", "Build a credit risk dashboard: delinquency rate by bucket over time, charge-off rate, and risk versus return by segment."),
            }, new() { "Delinquency trend by bucket", "Exposure by state on a map", "Transactions by hour" }),
            ["Healthcare"] = (new()
            {
                new("hc-ops", "Hospital Operations", "Operations", "tabler--building-hospital", "Occupancy · LOS · arrivals", "Build a hospital operations dashboard: admissions, bed occupancy and average length of stay with trends, ED arrivals by weekday and hour, and patients by county."),
            }, new() { "Arrivals by weekday and hour", "Patients by county", "Readmission rate trend" }),
        };

        private static readonly (List<Template> Templates, List<string> Asks) Generic = (new()
        {
            new("generic-exec", "Executive Overview", "Leadership", "tabler--layout-dashboard", "KPIs · trends · mix", "Build an executive overview: the 3-4 headline KPIs with trends, the main breakdowns, and where things are changing."),
            new("generic-ops", "Operations", "Operations", "tabler--settings-cog", "Volumes · timing · locations", "Build an operations dashboard: volumes and service levels, when work happens by weekday and hour, and performance by location on a map."),
        }, new() { "Headline KPIs with trends", "What changed this month", "Performance by location" });

        /// <summary>Templates and quick asks for the industry the evidence points to (or generic ones).</summary>
        public static (string? Industry, List<Template> Templates, List<string> Asks) StartersFor(params string?[] evidence)
        {
            var industry = Match(evidence).FirstOrDefault();
            var set = industry != null && Starters.TryGetValue(industry, out var s) ? s : Generic;
            return (industry, set.Templates, set.Asks);
        }

        /// <summary>The playbooks whose signals appear most in the data and request (at most two), as a planner block.</summary>
        public static string Block(params string?[] evidence)
        {
            var text = string.Join("\n", evidence.Where(e => !string.IsNullOrWhiteSpace(e)));
            var hits = All.Select(p => (p, n: p.Signal.Matches(text).Count)).Where(x => x.n >= 3).OrderByDescending(x => x.n).Take(2).ToList();
            if (hits.Count == 0) return "";
            var sb = new StringBuilder("# SUBJECT-MATTER EXPERTISE (act as a senior analyst in this industry)\n");
            foreach (var (p, _) in hits) sb.AppendLine($"## {p.Name}").AppendLine(p.Body.Trim());
            return sb.ToString();
        }

        /// <summary>The industries matched (for traces and notes).</summary>
        public static List<string> Match(params string?[] evidence)
        {
            var text = string.Join("\n", evidence.Where(e => !string.IsNullOrWhiteSpace(e)));
            return All.Select(p => (p.Name, n: p.Signal.Matches(text).Count)).Where(x => x.n >= 3).OrderByDescending(x => x.n).Take(2).Select(x => x.Name).ToList();
        }
    }
}
