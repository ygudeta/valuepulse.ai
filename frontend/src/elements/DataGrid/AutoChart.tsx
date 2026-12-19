import m from "mithril";
import { KpiEmptyNote, KpiError, KpiSkeleton, kpiMissing } from "@elements/KpiStates";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { ChartBoard } from "@elements/ChartBoard";
import { MapBoard } from "@elements/MapBoard";
import { ident, rows as sqlRows } from "@elements/DataGrid/duck";

/**
 * Visualization of a query result with PulseBI's chart catalogue and renderer (the same look as dashboards). The type is
 * picked with PulseBI's widget-selection rules (IntelligentChartSelectionTool) over a profile of the WHOLE result (DuckDB),
 * plus: geography (latitude/longitude → point map, country/state → filled map), one unit per axis (counts, money and rates
 * never share an axis: they get their own panel) and rates averaged rather than summed. Every type can be chosen; the
 * ones the data cannot draw are disabled with the reason, and the automatic pick says why it was chosen.
 */
export type VizType = VPTypeData.ChartType | "kpi" | "map" | "table";
export type ChartSpec = {
    type: VizType;
    x?: string;
    y?: string;
    measures: Array<string>;
    series?: string;
    /** the name on a point (scatter, bubble, map points) */
    label?: string;
    /** the map's region level (filled maps) */
    level?: Region;
    reason?: string;
};
type Region = "country" | "us-state" | "province";
type Col = { name: string; type: string };
type Role = "time" | "metric" | "dimension" | "lat" | "lon";
type PCol = Col & { role: Role; distinct: number; percent: boolean; max: number; region?: Region };
type Profile = { cols: Array<PCol>; rows: number };

const NUM = /^(TINYINT|SMALLINT|INTEGER|BIGINT|HUGEINT|UTINYINT|USMALLINT|UINTEGER|UBIGINT|FLOAT|DOUBLE|REAL|DECIMAL)/i;
const DATE = /^(DATE|TIMESTAMP)/i;
const ID_LIKE = /(^|_)(id|key|code|zip|postal|phone|number|no|nr|rank|rn|row_num|row_number)$/i;
const TIME_PART = /(^|_)(year|month|quarter|week|day|date|period)$/i;
const RATE = /(rate|pct|percent|percentage|share|ratio|factor)/i;
const AVERAGED = /(rate|pct|percent|share|ratio|avg|average|mean|factor|score)/i;
const MONEY =
    /(revenue|amount|price|cost|sales|spend|balance|profit|income|margin(?!_pct)|value|fare|paid|payment|budget)/i;
const LAT = /(^|_)(lat|latitude)$/i,
    LON = /(^|_)(lon|lng|long|longitude)$/i;

/** PulseBI types in the picker's order (dashboards' own catalogue). */
const TYPES: Array<VizType> = [
    "bar",
    "line",
    "area",
    "combo",
    "pie",
    "donut",
    "kpi",
    "gauge",
    "map",
    "scatter",
    "bubble",
    "heatmap",
    "radar",
    "funnel",
    "boxplot",
    "treemap",
    "sunburst",
    "tree",
    "sankey",
    "chord",
    "graph",
    "candle",
    "table",
];
const TWO_DIMS = ["heatmap", "sankey", "chord", "graph", "treemap", "sunburst", "tree"];

const label = (name: string) => name.replace(/_/g, " ").replace(/\b\w/g, (c) => c.toUpperCase());
/** Durations (minutes of delay, hours) are their own unit: on a flight-count axis they flatten to zero. */
const DURATION = /(minute|(^|_)mins?($|_)|hour|duration|delay|(^|_)days?($|_)|seconds?)/i;
const unitOf = (name: string) =>
    RATE.test(name) ? "rate" : MONEY.test(name) ? "money" : DURATION.test(name) ? "duration" : "count";
const agg = (c: string) => `${AVERAGED.test(c) ? "avg" : "sum"}(${ident(c)})::DOUBLE`;
/** How the chart rolls a measure up: rates and averages are averaged, amounts summed (as on the Visualization tab). */
export const aggOf = (c: string) => (AVERAGED.test(c) ? "AVG" : "SUM");
/**
 * The chart's data as SQL in the source's dialect: the query as a subquery, grouped and rolled up the way the chart
 * shows it, so a dashboard widget made from it draws the same picture (not, say, one line per airport of the raw rows).
 * Charts of single rows (scatter, box plot, candles, a table) keep the query as it is.
 */
/** Where the first SELECT outside any parentheses, string or comment starts (-1: none). */
const topLevelSelect = (sql: string) => {
    let depth = 0;
    for (let i = 0; i < sql.length; i++) {
        const c = sql[i]!;
        if (c == "'" || c == '"' || c == "[") {
            const close = c == "[" ? "]" : c;
            i = sql.indexOf(close, i + 1);
            if (i < 0) return -1;
        } else if (c == "-" && sql[i + 1] == "-") i = sql.indexOf("\n", i) < 0 ? sql.length : sql.indexOf("\n", i);
        else if (c == "/" && sql[i + 1] == "*") i = sql.indexOf("*/", i) < 0 ? sql.length : sql.indexOf("*/", i) + 1;
        else if (c == "(") depth++;
        else if (c == ")") depth--;
        else if (depth == 0 && /^select\b/i.test(sql.slice(i, i + 7)) && !/\w/.test(sql[i - 1] ?? " ")) return i;
    }
    return -1;
};
const RESERVED = new Set(
    "all and as asc between by case cast check column constraint create cross current_date current_time current_timestamp current_user date default delete desc distinct drop else end except exists false fetch for foreign from full grant group having in inner insert intersect interval into is join key left like limit natural not null of offset on or order outer primary references right row rows select set some table then time timestamp to true union unique update user using values when where window with year month day hour minute second level size comment rank".split(
        " ",
    ),
);
export const chartSql = (sql: string, s: ChartSpec, platform?: string) => {
    const inner = sql.trim().replace(/;+\s*$/, "");
    // a plain name stays unquoted (case-insensitive everywhere: Snowflake's ORDER_MONTH is order_month); others are
    // quoted the source's way, upper-cased where unquoted names are stored in capitals
    const plain = (n: string) => /^[A-Za-z_][A-Za-z0-9_]*$/.test(n) && !RESERVED.has(n.toLowerCase());
    const q = (n: string) =>
        plain(n)
            ? n
            : /mysql|bigquery|databricks|spark|hive/i.test(platform ?? "")
              ? `\`${n.replace(/`/g, "``")}\``
              : /mssql|sqlserver/i.test(platform ?? "")
                ? `[${n.replace(/]/g, "]]")}]`
                : `"${(/snowflake|oracle/i.test(platform ?? "") && /^[A-Za-z_][A-Za-z0-9_]*$/.test(n) ? n.toUpperCase() : n).replace(/"/g, '""')}"`;
    const groups =
        s.type == "kpi" || s.type == "gauge"
            ? []
            : s.type == "map"
              ? s.y
                  ? [s.x, s.y, s.label]
                  : [s.x]
              : ["bar", "line", "area", "combo"].includes(s.type)
                ? [s.x, s.series]
                : ["pie", "donut", "funnel", "radar"].includes(s.type)
                  ? [s.x]
                  : ["heatmap", "sankey", "chord", "graph", "treemap", "sunburst", "tree"].includes(s.type)
                    ? [s.x, s.y]
                    : null;
    if (!groups || !s.measures.length) return inner;
    const g = groups.filter((x): x is string => !!x).map(q);
    // SQL Server refuses ORDER BY in a subquery without TOP / OFFSET: the outer query orders anyway
    const body =
        /mssql|sqlserver/i.test(platform ?? "") && !/\btop\s*\(?\d|\boffset\s+\d+\s+rows/i.test(inner)
            ? inner.replace(/\border\s+by\s+[^()]*$/i, "")
            : inner;
    const ms = s.measures.map((m) => `${aggOf(m)}(${q(m)}) AS ${q(m)}`),
        outer =
            `SELECT ${[...g, ...ms].join(", ")}\nFROM chart_source` +
            (g.length ? `\nGROUP BY ${g.join(", ")}\nORDER BY ${g[0]}` : "");
    // SQL Server can't nest a WITH query in a derived table: the query's final SELECT becomes one more step of its
    // WITH list (CTE bodies sit in parentheses, so the first SELECT at depth 0 is the final one)
    if (/mssql|sqlserver/i.test(platform ?? "") && /^\s*with\b/i.test(body)) {
        const at = topLevelSelect(body);
        if (at < 0) return inner;
        const head = body.slice(0, at).replace(/\s+$/, ""),
            last = body.slice(at).replace(/\border\s+by\s+[^()]*$/i, "");
        return `${head},\nchart_source AS (\n${last}\n)\n${outer}`;
    }
    return outer.replace("FROM chart_source", `FROM (\n${body}\n) chart_source`);
};
const val = (v: unknown) => (typeof v == "bigint" ? Number(v) : v instanceof Date ? v.toISOString().slice(0, 10) : v);
const txt = (v: unknown) => String(val(v) ?? "");
/** A time value as an ISO date (DuckDB hands dates back as epoch milliseconds); other values unchanged. */
const when = (v: unknown, isTime: boolean) => {
    if (!isTime) return txt(v);
    const n = typeof v == "bigint" ? Number(v) : v;
    if (n instanceof Date) return n.toISOString().slice(0, 10);
    if (typeof n == "number" && Math.abs(n) > 1e10) return new Date(n).toISOString().slice(0, 10);
    return txt(v);
};
const num = (v: unknown) => {
    const n = Number(val(v));
    return Number.isFinite(n) ? n : 0;
};

/** What each column is, over the whole result. */
export const profile = async (table: string, columns: Array<Col>): Promise<Profile> => {
    const t = ident(table);
    const nums = columns.map((c, i) => [c, i] as const).filter(([c]) => NUM.test(c.type));
    const [r] = await sqlRows(
        `SELECT count(*)::BIGINT AS n${columns.map((c, i) => `, approx_count_distinct(${ident(c.name)})::BIGINT AS d${i}`).join("")}` +
            nums
                .map(([c, i]) => `, min(${ident(c.name)})::DOUBLE AS mn_${i}, max(${ident(c.name)})::DOUBLE AS mx_${i}`)
                .join("") +
            ` FROM ${t}`,
    );
    return {
        rows: Number(r?.n ?? 0),
        cols: columns.map((c, i) => {
            const distinct = Number((r as any)?.[`d${i}`] ?? 0),
                mn = Number((r as any)?.[`mn_${i}`]),
                mx = Number((r as any)?.[`mx_${i}`]);
            const isNum = NUM.test(c.type);
            const role: Role =
                LAT.test(c.name) && isNum
                    ? "lat"
                    : LON.test(c.name) && isNum
                      ? "lon"
                      : DATE.test(c.type) || (TIME_PART.test(c.name) && (!isNum || /year|month/i.test(c.name)))
                        ? "time"
                        : isNum && !ID_LIKE.test(c.name)
                          ? "metric"
                          : "dimension";
            const region = /(^|_)(country|nation)(_name|_code)?$/i.test(c.name)
                ? "country"
                : /(^|_)(state|us_state)(_name|_code)?$/i.test(c.name)
                  ? "us-state"
                  : /(^|_)province$/i.test(c.name)
                    ? "province"
                    : undefined;
            const percent =
                role == "metric" && (RATE.test(c.name) || (mn >= 0 && mx <= 1 && /avg|share|rate/i.test(c.name)));
            return { ...c, role, distinct, percent, max: mx, region };
        }),
    };
};

/** PulseBI's widget selection (IntelligentChartSelectionTool), ported, with the reason a person would give. */
export const pickType = (p: Profile, firstRows: Array<Record<string, unknown>>): ChartSpec | null => {
    const metrics = p.cols.filter((c) => c.role == "metric"),
        times = p.cols.filter((c) => c.role == "time"),
        dims = p.cols.filter((c) => c.role == "dimension"),
        lat = p.cols.find((c) => c.role == "lat"),
        lon = p.cols.find((c) => c.role == "lon");
    if (!p.rows) return null;
    let dimCount = dims.length;
    // a code and its name (DTW / Detroit Metropolitan) are one category
    if (dimCount == 2 && dims.every((d) => d.distinct >= p.rows * 0.95)) dimCount = 1;
    const m = metrics.map((c) => c.name);
    const d0 = dims[0];
    // 1. one value
    if (p.rows == 1 && metrics.length >= 1 && dimCount == 0 && times.length == 0) {
        const v = num(firstRows[0]?.[m[0]!]);
        if (metrics.length == 1 && metrics[0]!.percent && v >= 0 && v <= 100)
            return { type: "gauge", measures: m.slice(0, 1), reason: $L.l2561 };
        return { type: "kpi", measures: m.slice(0, 6), reason: $L.l2562 };
    }
    // 2. geography: coordinates → points; a country / state column → filled regions
    if (lat && lon && metrics.length)
        return {
            type: "map",
            x: lat.name,
            y: lon.name,
            measures: m.slice(0, 2),
            // the point's name: a name column (airport_name, city) reads better than a code
            label: (dims.find((d) => /name|city|title/i.test(d.name)) ?? dims[0])?.name,
            reason: $L.l2563,
        };
    const place = dims.find((c) => c.region);
    if (place && metrics.length && place.distinct >= 2)
        return {
            type: "map",
            x: place.name,
            level: place.region,
            measures: m.slice(0, 1),
            reason: $L.l2564.replace("%c%", place.name),
        };
    // 3. candlestick
    const lower = new Set(m.map((x) => x.toLowerCase()));
    if (times.length == 1 && ["open", "high", "low", "close"].every((k) => lower.has(k)))
        return {
            type: "candle",
            x: times[0]!.name,
            measures: ["open", "close", "low", "high"].map((k) => m.find((x) => x.toLowerCase() == k)!),
            reason: $L.l2565,
        };
    // 4. flows
    if (dimCount == 2 && metrics.length == 1) {
        const src = dims.find((d) => /source|from|origin/i.test(d.name)),
            tgt = dims.find((d) => /target|to$|destination|dest/i.test(d.name));
        if (src && tgt) return { type: "sankey", x: src.name, y: tgt.name, measures: m, reason: $L.l2566 };
    }
    // 5. over time, unless the result is a list of things that carry a date (one row per player, listed before the date)
    const subject = p.cols.find((c) => c.role == "dimension" && c.distinct >= p.rows * 0.95 && p.rows > 1);
    const listOfThings = !!subject && !!times[0] && p.cols.indexOf(subject) < p.cols.indexOf(times[0]);
    if (listOfThings && subject && metrics.length >= 1)
        return { type: "bar", x: subject.name, measures: m.slice(0, 5), reason: $L.l2578 };
    if (times.length >= 1 && metrics.length >= 1) {
        const series = dims
            .filter((d) => d.distinct >= 2 && d.distinct <= 8)
            .sort((a, b) => a.distinct - b.distinct)[0];
        if (series)
            return {
                type: "line",
                x: times[0]!.name,
                measures: m.slice(0, 1),
                series: series.name,
                reason: $L.l2567.replace("%c%", series.name),
            };
        return {
            type: metrics.length >= 2 && new Set(m.map(unitOf)).size == 1 ? "area" : "line",
            x: times[0]!.name,
            measures: m.slice(0, 5),
            reason: $L.l2568,
        };
    }
    // 5b. a rate by category: rank the rate
    if (dimCount == 1 && d0 && metrics.length >= 2 && metrics.some((c) => c.percent))
        return { type: "bar", x: d0.name, measures: m.slice(0, 5), reason: $L.l2569 };
    // 5c. one row per measure: a comparison table
    if (d0 && /^(metric|measure|kpi|indicator|statistic|stat)(_name)?$/i.test(d0.name))
        return { type: "table", measures: m, reason: $L.l2570 };
    // 6. several measures in one unit on a few categories (8 at most; a longer ranking is a sorted bar): radar
    if (metrics.length >= 3 && dimCount == 1 && d0 && p.rows >= 3 && p.rows <= 8 && new Set(m.map(unitOf)).size == 1)
        return { type: "radar", x: d0.name, measures: m.slice(0, 6), reason: $L.l2571 };
    // 7. correlation
    if (dimCount <= 1 && metrics.length >= 2 && (!d0 || d0.distinct > 30))
        return { type: metrics.length >= 3 ? "bubble" : "scatter", x: m[0], measures: m.slice(1, 3), reason: $L.l2572 };
    // 8. two categories and a value
    if (dimCount == 2 && metrics.length >= 1 && dims[1]) {
        if (dims.every((d) => d.distinct <= 30))
            return { type: "heatmap", x: d0!.name, y: dims[1].name, measures: m.slice(0, 1), reason: $L.l2573 };
        return {
            type: "bar",
            x: d0!.name,
            measures: m.slice(0, 1),
            series: dims[1].distinct <= 8 ? dims[1].name : undefined,
            reason: $L.l2574,
        };
    }
    // 9. a distribution: many rows per category
    if (
        dimCount == 1 &&
        d0 &&
        metrics.length == 1 &&
        d0.distinct >= 2 &&
        d0.distinct <= 20 &&
        p.rows / d0.distinct >= 8
    )
        return { type: "boxplot", x: d0.name, measures: m, reason: $L.l2575 };
    // 10. a funnel: 3–8 falling steps
    if (
        dimCount == 1 &&
        d0 &&
        metrics.length == 1 &&
        p.rows >= 3 &&
        p.rows <= 8 &&
        /stage|step|funnel|phase/i.test(d0.name)
    ) {
        const vs = firstRows.map((r) => num(r[m[0]!]));
        if (vs.every((v, i) => i == 0 || v <= vs[i - 1]!))
            return { type: "funnel", x: d0.name, measures: m, reason: $L.l2576 };
    }
    // 11. one category
    if (dimCount >= 1 && d0 && metrics.length >= 1) {
        if (d0.distinct >= 2 && d0.distinct <= 6 && metrics.length == 1 && !metrics[0]!.percent)
            return { type: "donut", x: d0.name, measures: m, reason: $L.l2577 };
        if (d0.distinct <= 40) return { type: "bar", x: d0.name, measures: m.slice(0, 5), reason: $L.l2578 };
        return { type: "bar", x: d0.name, measures: m.slice(0, 1), reason: $L.l2579 };
    }
    return { type: "table", measures: m, reason: $L.l2580 };
};

/** Why a type cannot draw this result (null = it can). */
const cannot = (t: VizType, p: Profile): string | null => {
    const metrics = p.cols.filter((c) => c.role == "metric").length,
        dims = p.cols.filter((c) => c.role == "dimension" || c.role == "time").length,
        geo = p.cols.some((c) => c.role == "lat") && p.cols.some((c) => c.role == "lon"),
        region = p.cols.some((c) => c.region);
    if (t == "table") return null;
    if (!metrics) return $L.l2581;
    if (t == "map" && !geo && !region) return $L.l2582;
    if (TWO_DIMS.includes(t) && dims < 2) return $L.l2583;
    if ((t == "scatter" || t == "bubble") && metrics < (t == "bubble" ? 3 : 2)) return $L.l2584;
    if (t == "candle") {
        const names = new Set(p.cols.map((c) => c.name.toLowerCase()));
        if (!["open", "high", "low", "close"].every((k) => names.has(k))) return $L.l2585;
    }
    if (!["kpi", "gauge", "scatter", "bubble", "map"].includes(t) && dims < 1) return $L.l2586;
    return null;
};

/**
 * The coordinate system of each type. Types of one family read the same inputs, so switching between them (bar → line →
 * area → combo, pie → donut, treemap → sunburst, sankey → chord) keeps every field as it is.
 */
type Family =
    | "cartesian"
    | "xy"
    | "matrix"
    | "polar"
    | "steps"
    | "radar"
    | "single"
    | "geo"
    | "flow"
    | "hierarchy"
    | "spread"
    | "candle"
    | "table";
const FAMILY: Record<VizType, Family> = {
    bar: "cartesian",
    line: "cartesian",
    area: "cartesian",
    combo: "cartesian",
    scatter: "xy",
    bubble: "xy",
    heatmap: "matrix",
    pie: "polar",
    donut: "polar",
    funnel: "steps",
    radar: "radar",
    kpi: "single",
    gauge: "single",
    map: "geo",
    sankey: "flow",
    chord: "flow",
    graph: "flow",
    treemap: "hierarchy",
    sunburst: "hierarchy",
    tree: "hierarchy",
    boxplot: "spread",
    candle: "candle",
    table: "table",
} as Record<VizType, Family>;

/** How many measures a type draws. */
const maxMeasures = (s: ChartSpec) =>
    FAMILY[s.type] == "cartesian"
        ? s.series
            ? 1
            : 5
        : s.type == "radar" || s.type == "kpi"
          ? 6
          : s.type == "bubble" || (s.type == "map" && s.y)
            ? 2
            : s.type == "candle"
              ? 4
              : 1;

/** The inputs of a type: which column goes where in its coordinate system. */
type Well = {
    key: "x" | "y" | "series" | "label" | "m0" | "m1" | "measures" | "level" | "style";
    title: string;
    hint?: string;
    from: "dims" | "metrics" | "lat" | "lon" | "places" | "series";
    optional?: boolean;
};
export const wellsOf = (s: ChartSpec): { caption: string; wells: Array<Well> } => {
    switch (FAMILY[s.type]) {
        case "cartesian":
            return {
                caption: $L.l2632,
                wells: [
                    { key: "x", title: $L.l2590, hint: $L.l2591, from: "dims" },
                    { key: "measures", title: $L.l2592, hint: $L.l2593, from: "metrics" },
                    { key: "series", title: $L.l2594, from: "series", optional: true },
                ],
            };
        case "xy":
            return {
                caption: $L.l2633,
                wells: [
                    { key: "x", title: $L.l2648, from: "metrics" },
                    { key: "m0", title: $L.l2647, from: "metrics" },
                    ...(s.type == "bubble" ? [{ key: "m1", title: $L.l2645, from: "metrics" } as Well] : []),
                    { key: "label", title: $L.l2597, from: "dims", optional: true },
                ],
            };
        case "matrix":
            return {
                caption: $L.l2634,
                wells: [
                    { key: "x", title: $L.l2598, from: "dims" },
                    { key: "y", title: $L.l2599, from: "dims" },
                    { key: "m0", title: $L.l2600, from: "metrics" },
                ],
            };
        case "polar":
            return {
                caption: $L.l2635,
                wells: [
                    { key: "x", title: $L.l2601, hint: $L.l2602, from: "dims" },
                    { key: "m0", title: $L.l2603, from: "metrics" },
                ],
            };
        case "steps":
            return {
                caption: $L.l2646,
                wells: [
                    { key: "x", title: $L.l2604, from: "dims" },
                    { key: "m0", title: $L.l2605, from: "metrics" },
                ],
            };
        case "radar":
            return {
                caption: $L.l2636,
                wells: [
                    { key: "x", title: $L.l2606, hint: $L.l2607, from: "dims" },
                    { key: "measures", title: $L.l2608, hint: $L.l2609, from: "metrics" },
                ],
            };
        case "single":
            return {
                caption: $L.l2637,
                wells: [
                    s.type == "gauge"
                        ? { key: "m0", title: $L.l2611, from: "metrics" }
                        : { key: "measures", title: $L.l2610, from: "metrics" },
                ],
            };
        case "geo":
            return s.y
                ? {
                      caption: $L.l2638,
                      wells: [
                          { key: "style", title: $L.l2612, from: "dims" },
                          { key: "x", title: $L.l2615, from: "lat" },
                          { key: "y", title: $L.l2616, from: "lon" },
                          { key: "m0", title: $L.l2645, from: "metrics" },
                          { key: "m1", title: $L.l2644, from: "metrics", optional: true },
                          { key: "label", title: $L.l2597, from: "dims", optional: true },
                      ],
                  }
                : {
                      caption: $L.l2639,
                      wells: [
                          { key: "style", title: $L.l2612, from: "dims" },
                          { key: "x", title: $L.l2617, from: "places" },
                          { key: "level", title: $L.l2618, from: "dims" },
                          { key: "m0", title: $L.l2622, from: "metrics" },
                      ],
                  };
        case "flow":
            return {
                caption: $L.l2640,
                wells: [
                    { key: "x", title: $L.l2623, from: "dims" },
                    { key: "y", title: $L.l2624, from: "dims" },
                    { key: "m0", title: $L.l2625, from: "metrics" },
                ],
            };
        case "hierarchy":
            return {
                caption: $L.l2641,
                wells: [
                    { key: "x", title: $L.l2626, from: "dims" },
                    { key: "y", title: $L.l2627, from: "dims" },
                    { key: "m0", title: $L.l2596, from: "metrics" },
                ],
            };
        case "spread":
            return {
                caption: $L.l2642,
                wells: [
                    { key: "x", title: $L.l2628, from: "dims" },
                    { key: "m0", title: $L.l2629, from: "metrics" },
                ],
            };
        case "candle":
            return { caption: $L.l2643, wells: [{ key: "x", title: $L.l2630, hint: $L.l2631, from: "dims" }] };
        default:
            return { caption: "", wells: [] };
    }
};

/**
 * The fields for a type the person picks. In the same family nothing changes but the type; across families the category,
 * the second category and the measures move to the matching inputs of the new coordinate system.
 */
const specFor = (
    t: VizType,
    p: Profile,
    prev: ChartSpec | null,
    memo: Partial<Record<Family, ChartSpec>> = {},
): ChartSpec => {
    const metrics = p.cols.filter((c) => c.role == "metric").map((c) => c.name),
        dims = p.cols.filter((c) => c.role == "dimension" || c.role == "time").map((c) => c.name),
        lat = p.cols.find((c) => c.role == "lat"),
        lon = p.cols.find((c) => c.role == "lon"),
        place = p.cols.find((c) => c.region);
    // same family, or back to a family used before: its inputs as they were
    const same = prev && FAMILY[prev.type] == FAMILY[t] ? prev : memo[FAMILY[t]];
    if (same) {
        const next = { ...same, type: t, reason: undefined };
        return { ...next, measures: next.measures.slice(0, maxMeasures(next)) };
    }
    const fam = FAMILY[t];
    // what the previous chart was about: its category, its second category, its measures
    const wasXy = prev && FAMILY[prev.type] == "xy";
    const kept = [...(wasXy && prev?.x ? [prev.x] : []), ...(prev?.measures ?? [])].filter((x) => metrics.includes(x));
    const ms = kept.length ? kept : metrics.slice(0, 1);
    const isTime = (d?: string) => p.cols.find((c) => c.name == d)?.role == "time";
    let cat = prev?.x && dims.includes(prev.x) ? prev.x : dims[0];
    // parts of a whole, outlines, nested levels: by a category, not by date, when the result has one
    const plain = [prev?.series, prev?.y, prev?.label, ...dims].find((d) => d && dims.includes(d) && !isTime(d));
    if (["polar", "radar", "hierarchy", "flow"].includes(FAMILY[t]) && isTime(cat) && plain) cat = plain;
    const second =
        [prev?.y, prev?.series, prev?.label].find((d) => d && dims.includes(d) && d != cat) ??
        dims.find((d) => d != cat);
    const base = { type: t, series: prev?.series, label: prev?.label } as ChartSpec;
    switch (fam) {
        case "geo":
            return lat && lon
                ? { ...base, x: lat.name, y: lon.name, measures: ms.slice(0, 2), label: prev?.label ?? dims[0] }
                : { ...base, x: place?.name, level: place?.region, measures: ms.slice(0, 1) };
        case "xy": {
            const nums = [...ms, ...metrics.filter((x) => !ms.includes(x))];
            return { ...base, x: nums[0], measures: nums.slice(1, t == "bubble" ? 3 : 2), label: prev?.label ?? cat };
        }
        case "matrix":
        case "flow":
        case "hierarchy":
            return { ...base, x: cat, y: second, measures: ms.slice(0, 1) };
        case "single":
            return { ...base, measures: ms.slice(0, t == "kpi" ? 6 : 1) };
        case "radar":
            return { ...base, x: cat, measures: [...ms, ...metrics.filter((x) => !ms.includes(x))].slice(0, 6) };
        case "candle":
            return {
                ...base,
                x: p.cols.find((c) => c.role == "time")?.name,
                measures: ["open", "close", "low", "high"]
                    .map((k) => metrics.find((x) => x.toLowerCase() == k)!)
                    .filter(Boolean),
            };
        case "cartesian":
            return { ...base, x: cat, measures: ms.slice(0, prev?.series ? 1 : 5) };
        default:
            return { ...base, x: cat, measures: ms.slice(0, 1) };
    }
};

/**
 * The chart the question asks for ("… in a geo map", "trend of …", "share of …"): named chart types first, then the
 * intent words. Used only when that chart can draw the result; otherwise the data's own pick stands.
 */
const ASKED: Array<[RegExp, VizType]> = [
    [/\b(geo ?map|map|choropleth|on a globe|geograph\w*)\b/i, "map"],
    [/\bheat ?map\b/i, "heatmap"],
    [/\bsankey|\bflows?\b/i, "sankey"],
    [/\btree ?map\b/i, "treemap"],
    [/\bsunburst\b/i, "sunburst"],
    [/\bfunnel\b/i, "funnel"],
    [/\bradar|spider\b/i, "radar"],
    [/\bbox ?plot|distribution\b/i, "boxplot"],
    [/\bscatter|correlat\w*|relationship between\b/i, "scatter"],
    [/\bpie\b/i, "pie"],
    [/\b(donut|doughnut|share|proportion|composition|breakdown|mix)\b/i, "donut"],
    [/\bcombo\b/i, "combo"],
    [/\barea chart\b/i, "area"],
    [/\b(line chart|trend\w*|over time|time series|monthly|weekly|daily|by (month|week|day|year|quarter))\b/i, "line"],
    [/\b(bar chart|bars|top \d+|rank\w*|highest|lowest|compare|comparison)\b/i, "bar"],
    [/\b(kpi|headline number)\b/i, "kpi"],
];
export const askedSpec = (ask: string | undefined, p: Profile, auto: ChartSpec | null): ChartSpec | null => {
    if (!ask || !auto) return null;
    for (const [re, t] of ASKED) {
        if (!re.test(ask)) continue;
        if (t == auto.type || (t == "donut" && auto.type == "pie")) return null;
        if (cannot(t, p)) continue;
        // a trend needs a date; "monthly" on a result without one is just words
        if (t == "line" && !p.cols.some((c) => c.role == "time")) continue;
        const s = specFor(t, p, auto, {});
        return { ...s, reason: $L.l2649.replace("%t%", String($A.safe.label("dashboards", t)).toLowerCase()) };
    }
    return null;
};

type Panel = { title?: string; view: VPTypeData.ChartView; height: number };
export type Rendered =
    | { kind: "chart"; panels: Array<Panel> }
    | { kind: "map"; view: VPTypeData.MapView; display: VPTypeBI.MapDisplay }
    | { kind: "kpi"; tiles: Array<{ label: string; value: string }> }
    | { kind: "table" };

/** PulseBI's number format for a measure: rates as percentages (0–1 or 0–100), money as currency. */
const formatOf = (name: string, p?: Profile) => {
    const max = p?.cols.find((c) => c.name == name)?.max;
    if (RATE.test(name)) return max != null && Number.isFinite(max) && Math.abs(max) > 1.5 ? "percent100" : "percent";
    if (MONEY.test(name)) return "currency";
    // minutes / hours: one decimal, and a format of their own so a chart gives them their own axis
    return DURATION.test(name) ? "number|1" : undefined;
};
const fmtNumber = (v: unknown, name: string, p?: Profile) => {
    const raw = val(v);
    // a NULL measure is missing, never 0 (Number(null) is 0)
    if (kpiMissing(raw)) return $U.number.kpi(null);
    const n = Number(raw);
    if (!Number.isFinite(n)) return txt(v);
    return $U.number.kpi(n, formatOf(name, p));
};
/** A measure as a PulseBI dataset dimension (its label and number format, which PulseBI's axes and labels use). */
const mdim = (name: string, p: Profile, title = label(name)) => ({ name: title, format: formatOf(name, p) });

const heightFor = (s: ChartSpec, cats: number, measures: number) =>
    s.type == "bar" && cats > 8
        ? Math.max(260, cats * (8 + measures * 10) + 80)
        : ["pie", "donut", "radar"].includes(s.type)
          ? 360
          : 320;

const view = (
    type: string,
    dims: Array<{ name: string; type?: "number" | "ordinal" | "time"; format?: string }>,
    source: Array<Array<string | number>>,
) => ({ type, dataset: { dimensions: dims, source } }) as unknown as VPTypeData.ChartView;

/** Normalised measures (0..1) and their ranges, for map markers and regions. */
const scaled = (data: Array<Record<string, unknown>>, measures: Array<string>, p: Profile) => {
    const ranges = measures.map((_, i) => {
        const vs = data.map((r) => Number(val(r[`m${i}`]))).filter(Number.isFinite);
        return { min: Math.min(...vs), max: Math.max(...vs) };
    });
    const at = (r: Record<string, unknown>) =>
        measures.map((_, i) => {
            const v = Number(val(r[`m${i}`])),
                g = ranges[i]!;
            return Number.isFinite(v) ? (g.max > g.min ? (v - g.min) / (g.max - g.min) : 1) : null;
        });
    const meta = measures.map((x, i) => ({
        name: label(x),
        min: ranges[i]!.min,
        max: ranges[i]!.max,
        minLabel: fmtNumber(ranges[i]!.min, x, p),
        maxLabel: fmtNumber(ranges[i]!.max, x, p),
    }));
    return { at, meta };
};

/**
 * The chart's panels, as measure sets: one unit per axis (counts, money and rates each get a panel, never a dual axis);
 * radar / pie / funnel take one set. A combo is the one place for two units (amounts as bars on the left, a rate as a
 * line on the right); a third unit (minutes of delay next to flights and an on-time rate) gets a panel of its own.
 */
export const measureGroups = (s: ChartSpec): Array<Array<string>> => {
    if (s.series && ["bar", "line", "area", "combo"].includes(s.type)) return [s.measures.slice(0, 1)];
    const byUnit = Object.values(
        s.measures.reduce((g: Record<string, Array<string>>, c) => ((g[unitOf(c)] ??= []).push(c), g), {}),
    );
    return ["bar", "line", "area"].includes(s.type) && s.measures.length > 1
        ? byUnit
        : s.type == "combo" && byUnit.length > 2
          ? [[...byUnit[0]!, ...byUnit[1]!], ...byUnit.slice(2)]
          : [s.measures];
};

/** The data for the spec, shaped as PulseBI views, from the result's DuckDB table. */
export const render = async (table: string, s: ChartSpec, p: Profile): Promise<Rendered> => {
    const t = ident(table);
    const isTime = !!s.x && p.cols.find((c) => c.name == s.x)?.role == "time";
    if (s.type == "table") return { kind: "table" };
    if (s.type == "kpi" || s.type == "gauge") {
        const [r] = await sqlRows(`SELECT ${s.measures.map((x) => `${agg(x)} AS ${ident(x)}`).join(", ")} FROM ${t}`);
        if (s.type == "kpi")
            return { kind: "kpi", tiles: s.measures.map((x) => ({ label: label(x), value: fmtNumber(r?.[x], x, p) })) };
        const v = num(r?.[s.measures[0]!]);
        return {
            kind: "chart",
            panels: [
                {
                    view: view(
                        "gauge",
                        [{ name: "name", type: "ordinal" }, { name: label(s.measures[0]!) }],
                        [[label(s.measures[0]!), RATE.test(s.measures[0]!) && v <= 1 ? Math.round(v * 1000) / 10 : v]],
                    ),
                    height: 300,
                },
            ],
        };
    }
    if (s.type == "map") {
        const ms = s.measures.map((x, i) => `, ${agg(x)} AS m${i}`).join("");
        if (s.y) {
            // points at latitude/longitude, sized (and coloured) by the measures
            const labelCol = p.cols.find((c) => c.name == s.label && c.role != "metric");
            const data = await sqlRows(
                `SELECT ${ident(s.x!)}::DOUBLE AS lat, ${ident(s.y)}::DOUBLE AS lon, ${labelCol ? `${ident(labelCol.name)}::VARCHAR` : "NULL"} AS label${ms}
                 FROM ${t} WHERE ${ident(s.x!)} IS NOT NULL AND ${ident(s.y)} IS NOT NULL GROUP BY 1, 2, 3 LIMIT 5000`,
            );
            const { at, meta } = scaled(data, s.measures, p);
            return {
                kind: "map",
                display: { layer: "points", sizeBy: 0, colorBy: s.measures.length > 1 ? 1 : 0 } as VPTypeBI.MapDisplay,
                view: {
                    layer: "points",
                    measures: meta,
                    static: data.map((r, k) => ({
                        id: String(k),
                        name: txt(r.label) || `${txt(r.lat)}, ${txt(r.lon)}`,
                        latlon: [txt(r.lat), txt(r.lon)] as [string, string],
                        m: at(r),
                        extra: s.measures.map((x, i) => `${label(x)}: <b>${fmtNumber(r[`m${i}`], x, p)}</b>`),
                    })),
                } as VPTypeData.MapView,
            };
        }
        // regions: a filled map by country / state
        const col = p.cols.find((c) => c.name == s.x);
        const data = await sqlRows(
            `SELECT ${ident(s.x!)}::VARCHAR AS r${ms} FROM ${t} WHERE ${ident(s.x!)} IS NOT NULL GROUP BY 1`,
        );
        const { at, meta } = scaled(data, s.measures, p);
        const level = s.level ?? col?.region ?? "country";
        return {
            kind: "map",
            display: { layer: "regions", regionLevel: level, colorBy: 0 } as VPTypeBI.MapDisplay,
            view: {
                layer: "regions",
                regionLevel: level,
                dimension: s.x,
                measures: meta,
                regions: data.map((r) => {
                    const name = txt(r.r);
                    return {
                        id: name,
                        name,
                        code: name.length <= 3 ? name : undefined,
                        note: s.measures.map((x, i) => `${label(x)}: ${fmtNumber(r[`m${i}`], x, p)}`).join(" · "),
                        m: at(r),
                    };
                }),
            } as VPTypeData.MapView,
        };
    }
    if (s.type == "scatter" || s.type == "bubble") {
        const lab = p.cols.find((c) => c.name == s.label && c.role != "metric");
        const cols = [s.x!, ...s.measures];
        const data = await sqlRows(
            `SELECT ${cols.map((c) => `${ident(c)}::DOUBLE AS ${ident(c)}`).join(", ")}${lab ? `, ${ident(lab.name)}::VARCHAR AS ${ident(lab.name)}` : ""} FROM ${t} LIMIT 3000`,
        );
        return {
            kind: "chart",
            panels: [
                {
                    view: view(
                        s.type,
                        [
                            ...cols.map((c) => ({ ...mdim(c, p), type: "number" as const })),
                            ...(lab ? [{ name: lab.name, type: "ordinal" as const }] : []),
                        ],
                        data.map((r) => [...cols.map((c) => num(r[c])), ...(lab ? [txt(r[lab.name])] : [])]),
                    ),
                    height: 380,
                },
            ],
        };
    }
    if (s.type == "heatmap") {
        const data = await sqlRows(
            `SELECT ${ident(s.x!)}::VARCHAR AS a, ${ident(s.y!)}::VARCHAR AS b, ${agg(s.measures[0]!)} AS v FROM ${t} GROUP BY 1, 2 LIMIT 2000`,
        );
        return {
            kind: "chart",
            panels: [
                {
                    view: view(
                        "heatmap",
                        [{ name: s.x!, type: "ordinal" }, { name: s.y!, type: "ordinal" }, mdim(s.measures[0]!, p)],
                        data.map((r) => [txt(r.a), txt(r.b), num(r.v)]),
                    ),
                    height: 420,
                },
            ],
        };
    }
    if (s.type == "sankey" || s.type == "chord" || s.type == "graph") {
        const data = await sqlRows(
            `SELECT ${ident(s.x!)}::VARCHAR AS a, ${ident(s.y!)}::VARCHAR AS b, ${agg(s.measures[0]!)} AS v FROM ${t}
             WHERE ${ident(s.x!)} IS NOT NULL AND ${ident(s.y!)} IS NOT NULL GROUP BY 1, 2 ORDER BY 3 DESC LIMIT 200`,
        );
        // a sankey cannot loop: a name on both sides gets a trailing space on the target side
        const target = (r: Record<string, unknown>) =>
            s.type == "sankey" && txt(r.a) == txt(r.b) ? `${txt(r.b)} ` : txt(r.b);
        const names = new Map<string, number>();
        data.forEach((r) => {
            names.set(txt(r.a), (names.get(txt(r.a)) ?? 0) + num(r.v));
            names.set(target(r), (names.get(target(r)) ?? 0) + num(r.v));
        });
        if (s.type != "graph")
            // PulseBI's sankey/chord: the nodes are the dataset's dimensions, each row a [source, target, value] link
            return {
                kind: "chart",
                panels: [
                    {
                        view: view(
                            s.type,
                            [...names.keys()].map((name) => ({ name })),
                            data.map((r) => [txt(r.a), target(r), num(r.v)]),
                        ),
                        height: 460,
                    },
                ],
            };
        return {
            kind: "chart",
            panels: [
                {
                    view: {
                        type: s.type,
                        graph: {
                            categories: [{ name: label(s.x!) }, { name: label(s.y!) }],
                            nodes: [...names].map(([name, value]) => ({ id: name, name, value, category: 0 })),
                            links: data.map((r) => ({ source: txt(r.a), target: target(r), value: num(r.v) })),
                        },
                    } as unknown as VPTypeData.ChartView,
                    height: 460,
                },
            ],
        };
    }
    if (s.type == "treemap" || s.type == "sunburst" || s.type == "tree") {
        const data = await sqlRows(
            `SELECT ${ident(s.x!)}::VARCHAR AS a, ${s.y ? `${ident(s.y)}::VARCHAR` : "NULL"} AS b, ${agg(s.measures[0]!)} AS v FROM ${t} GROUP BY 1, 2 ORDER BY 3 DESC LIMIT 500`,
        );
        const top = new Map<string, Array<{ name: string; value: number }>>();
        data.forEach((r) => {
            const list = top.get(txt(r.a)) ?? [];
            if (r.b != null) list.push({ name: txt(r.b), value: num(r.v) });
            top.set(txt(r.a), list);
        });
        const tree = [...top].map(([name, children]) => ({
            name,
            value: children.reduce((a, c) => a + c.value, 0),
            children: children.length ? children : undefined,
            collapsed: s.type == "tree",
        }));
        return {
            kind: "chart",
            panels: [
                {
                    view: {
                        type: s.type,
                        tree: s.type == "tree" ? [{ name: label(s.x!), children: tree }] : tree,
                    } as unknown as VPTypeData.ChartView,
                    height: 460,
                },
            ],
        };
    }
    if (s.type == "boxplot") {
        const x = ident(s.x!),
            mm = ident(s.measures[0]!);
        const data = await sqlRows(
            `SELECT ${x}::VARCHAR AS a, min(${mm})::DOUBLE AS lo, quantile_cont(${mm}, 0.25)::DOUBLE AS q1, median(${mm})::DOUBLE AS md,
                    quantile_cont(${mm}, 0.75)::DOUBLE AS q3, max(${mm})::DOUBLE AS hi
             FROM ${t} GROUP BY 1 ORDER BY md DESC LIMIT 20`,
        );
        return {
            kind: "chart",
            panels: [
                {
                    view: view(
                        "boxplot",
                        ["name", "min", "Q1", "median", "Q3", "max"].map((n, i) => ({
                            name: n,
                            type: i ? ("number" as const) : ("ordinal" as const),
                        })),
                        data.map((r) => [txt(r.a), ...["lo", "q1", "md", "q3", "hi"].map((k) => num(r[k]))]),
                    ),
                    height: 380,
                },
            ],
        };
    }
    if (s.type == "candle") {
        const data = await sqlRows(
            `SELECT ${ident(s.x!)} AS x, ${s.measures.map((x) => `${ident(x)}::DOUBLE AS ${ident(x)}`).join(", ")} FROM ${t} ORDER BY 1 LIMIT 500`,
        );
        return {
            kind: "chart",
            panels: [
                {
                    view: view(
                        "candle",
                        [{ name: s.x!, type: "time" }, ...s.measures.map((n) => ({ name: n }))],
                        data.map((r) => [when(r.x, true), ...s.measures.map((x) => num(r[x]))]),
                    ),
                    height: 380,
                },
            ],
        };
    }

    // category / time families: bar, line, area, combo, pie, donut, radar, funnel
    const x = ident(s.x!);
    const limit = isTime ? 400 : ["pie", "donut", "funnel"].includes(s.type) ? 8 : s.type == "radar" ? 12 : 30;
    const xDim = { name: label(s.x!), type: isTime ? ("time" as const) : ("ordinal" as const) };
    if (s.series && ["bar", "line", "area", "combo"].includes(s.type)) {
        const m0 = s.measures[0]!;
        const data = await sqlRows(
            `WITH top AS (SELECT ${x} AS k FROM ${t} GROUP BY 1 ORDER BY ${agg(m0)} DESC NULLS LAST LIMIT ${limit})
             SELECT ${x} AS x, ${ident(s.series)}::VARCHAR AS s, ${agg(m0)} AS v FROM ${t} WHERE ${x} IN (SELECT k FROM top) GROUP BY 1, 2 ORDER BY 1`,
        );
        const keys = [...new Set(data.map((r) => txt(r.s)))].slice(0, 8);
        const xs = [...new Set(data.map((r) => txt(r.x)))];
        const source = xs.map((k) => [
            when(data.find((r) => txt(r.x) == k)?.x, isTime),
            ...keys.map((sk) => num(data.find((r) => txt(r.x) == k && txt(r.s) == sk)?.v)),
        ]);
        if (!isTime)
            source.sort(
                (a, b) =>
                    (b.slice(1) as Array<number>).reduce((q, c) => q + c, 0) -
                    (a.slice(1) as Array<number>).reduce((q, c) => q + c, 0),
            );
        return {
            kind: "chart",
            panels: [
                {
                    view: view(s.type, [xDim, ...keys.map((n) => mdim(m0, p, n))], source),
                    height: heightFor(s, xs.length, 1),
                },
            ],
        };
    }
    const data = await sqlRows(
        `SELECT ${x} AS x, ${s.measures.map((c) => `${agg(c)} AS ${ident(c)}`).join(", ")} FROM ${t} WHERE ${x} IS NOT NULL GROUP BY 1
         ORDER BY ${isTime ? "1" : "2 DESC NULLS LAST"} LIMIT ${limit}`,
    );
    const groups = measureGroups(s);
    return {
        kind: "chart",
        panels: groups.map((ms, i) => ({
            title: groups.length > 1 ? ms.map(label).join(", ") : undefined,
            view: view(
                // a combo's extra unit reads as a line under it
                s.type == "combo" && i > 0 ? "line" : s.type,
                [xDim, ...ms.map((n) => mdim(n, p))],
                data.map((r) => [when(r.x, isTime), ...ms.map((c) => num(r[c]))]),
            ),
            height: heightFor(s, data.length, ms.length),
        })),
    };
};

/** The inputs of the chosen type, in its coordinate system: one select per position, checkboxes for a set of measures. */
const wellsView = ({
    spec,
    prof,
    choose,
}: {
    spec: ChartSpec;
    prof: Profile;
    choose: (patch: Partial<ChartSpec>) => void;
}) => {
    const cols = prof.cols;
    const { caption, wells } = wellsOf(spec);
    const lat = cols.find((c) => c.role == "lat"),
        lon = cols.find((c) => c.role == "lon"),
        place = cols.find((c) => c.region);
    const optionsFor = (w: Well) => {
        switch (w.from) {
            case "metrics":
                return cols.filter((c) => c.role == "metric");
            case "lat":
                return cols.filter((c) => c.role == "lat");
            case "lon":
                return cols.filter((c) => c.role == "lon");
            case "places":
                return cols
                    .filter((c) => c.role == "dimension")
                    .sort((a, b) => Number(!!b.region) - Number(!!a.region));
            case "series":
                return cols.filter(
                    (c) => c.role == "dimension" && c.distinct >= 2 && c.distinct <= 12 && c.name != spec.x,
                );
            default:
                return cols.filter((c) => c.role == "dimension" || c.role == "time");
        }
    };
    const valueOf = (w: Well) =>
        w.key == "m0"
            ? spec.measures[0]
            : w.key == "m1"
              ? spec.measures[1]
              : w.key == "style"
                ? spec.y
                    ? "points"
                    : "regions"
                : (spec as any)[w.key];
    const set = (w: Well, v: string | undefined) => {
        if (w.key == "m0") return choose({ measures: [v!, ...spec.measures.slice(1).filter((x) => x != v)] });
        if (w.key == "m1") return choose({ measures: v ? [spec.measures[0]!, v] : spec.measures.slice(0, 1) });
        if (w.key == "series") return choose({ series: v, measures: v ? spec.measures.slice(0, 1) : spec.measures });
        if (w.key == "level") return choose({ level: v as Region });
        if (w.key == "style")
            return choose(
                v == "points"
                    ? { x: lat?.name, y: lon?.name, label: spec.label ?? cols.find((c) => c.role == "dimension")?.name }
                    : {
                          x: place?.name ?? cols.find((c) => c.role == "dimension")?.name,
                          y: undefined,
                          level: place?.region ?? "country",
                          measures: spec.measures.slice(0, 1),
                      },
            );
        return choose({ [w.key]: v } as Partial<ChartSpec>);
    };
    // a column already placed elsewhere is not offered again (x against y, X measure against Y measure)
    const taken = (w: Well) =>
        new Set(
            w.key == "y" || w.key == "series"
                ? [spec.x]
                : w.key == "x" && spec.y && FAMILY[spec.type] != "geo"
                  ? [spec.y]
                  : w.key == "m0" || w.key == "m1"
                    ? [
                          FAMILY[spec.type] == "xy" ? spec.x : undefined,
                          w.key == "m1" ? spec.measures[0] : spec.measures[1],
                      ]
                    : [],
        );
    const max = maxMeasures(spec);
    return (
        <div data-chart-wells>
            {caption && (
                <p data-chart-coords>
                    <i class="vp:i-[solar--ruler-angular-linear]" /> {caption}
                </p>
            )}
            {wells.map((w) =>
                w.key == "measures" ? (
                    <fieldset>
                        <span>
                            {w.title} {w.hint && <small>· {w.hint}</small>}
                        </span>
                        {optionsFor(w).map((c) => {
                            const on = spec.measures.includes(c.name);
                            return (
                                <label data-chart-measure>
                                    <input
                                        type="checkbox"
                                        checked={on}
                                        disabled={!on && spec.measures.length >= max && max > 1}
                                        onchange={() =>
                                            choose({
                                                measures: on
                                                    ? spec.measures.filter((x) => x != c.name)
                                                    : max == 1
                                                      ? [c.name]
                                                      : [...spec.measures, c.name].slice(0, max),
                                            })
                                        }
                                    />
                                    {c.name}
                                    {AVERAGED.test(c.name) && <small>avg</small>}
                                </label>
                            );
                        })}
                    </fieldset>
                ) : (
                    <label>
                        <span>
                            {w.title} {w.hint && <small>· {w.hint}</small>}
                        </span>
                        {w.key == "style" ? (
                            <select onchange={(e: Event) => set(w, (e.target as HTMLSelectElement).value)}>
                                <option value="points" disabled={!(lat && lon)} selected={valueOf(w) == "points"}>
                                    {$L.l2613}
                                </option>
                                <option value="regions" selected={valueOf(w) == "regions"}>
                                    {$L.l2614}
                                </option>
                            </select>
                        ) : w.key == "level" ? (
                            <select onchange={(e: Event) => set(w, (e.target as HTMLSelectElement).value)}>
                                {(
                                    [
                                        ["country", $L.l2619],
                                        ["us-state", $L.l2620],
                                        ["province", $L.l2621],
                                    ] as const
                                ).map(([v, t]) => (
                                    <option
                                        value={v}
                                        selected={
                                            (spec.level ?? cols.find((c) => c.name == spec.x)?.region ?? "country") == v
                                        }
                                    >
                                        {t}
                                    </option>
                                ))}
                            </select>
                        ) : spec.type == "candle" ? null : (
                            <select onchange={(e: Event) => set(w, (e.target as HTMLSelectElement).value || undefined)}>
                                {w.optional && (
                                    <option value="" selected={!valueOf(w)}>
                                        {$L.l2550}
                                    </option>
                                )}
                                {optionsFor(w)
                                    .filter((c) => !taken(w).has(c.name))
                                    .map((c) => (
                                        <option value={c.name} selected={valueOf(w) == c.name}>
                                            {c.name}
                                        </option>
                                    ))}
                            </select>
                        )}
                    </label>
                ),
            )}
        </div>
    );
};

interface AutoChart {
    table: string;
    columns: Array<Col>;
    /** a new value per query run: the automatic pick runs again */
    run?: number;
    /** the question this result answers (PulseIQ): a chart it names ("in a geo map") is drawn when the data allows */
    ask?: string;
    /** told the chart on screen each time it is drawn */
    onChart?: (spec: ChartSpec) => void;
    /** changes when the rows change (a filter or calculated column in Results): redraw, keeping the chart picked */
    rowsKey?: string;
}

export const AutoChart: m.ClosureComponent<AutoChart> = ({ attrs }) => {
    let prof: Profile | null = null,
        auto: ChartSpec | null = null,
        spec: ChartSpec | null = null,
        out: Rendered | null = null,
        error = "",
        busy = false,
        run = attrs.run,
        showTypes = false,
        /** the inputs last used per coordinate family, restored when the person comes back to it */
        memo: Partial<Record<Family, ChartSpec>> = {},
        /** one per finished render: PulseBI's ChartBoard/MapBoard read their option only when created */
        renders = 0;
    const colorStore = { stop: 0 } as VPTypeApp.ColorStore;

    const load = async () => {
        busy = true;
        error = "";
        m.redraw();
        try {
            if (!prof) {
                // kept only once the sample is read too, so "Try again" repeats whatever failed
                const next = await profile(attrs.table, attrs.columns);
                auto = pickType(next, await sqlRows(`SELECT * FROM ${ident(attrs.table)} LIMIT 12`));
                auto = askedSpec(attrs.ask, next, auto) ?? auto;
                spec = auto;
                prof = next;
            }
            out = spec ? await render(attrs.table, spec, prof) : null;
            renders++;
            spec && attrs.onChart?.(spec);
        } catch (e) {
            // the card shows the shared message; the detail stays in the console
            console.error(e);
            error = String((e as Error)?.message ?? e);
            out = null;
        }
        busy = false;
        m.redraw();
    };
    const choose = (patch: Partial<ChartSpec>) => {
        spec = { ...(spec ?? { type: "bar", measures: [] }), ...patch, reason: undefined };
        load();
    };
    load();

    return {
        onbeforeupdate: ({ attrs: next }) => {
            if (next.run == run && next.rowsKey != attrs.rowsKey) {
                // same result, other rows (filtered in Results): profile them again, keep the chart type and fields
                attrs = next;
                prof = null;
                const keep = spec;
                profile(attrs.table, attrs.columns)
                    .then((p) => ((prof = p), (spec = keep), load()))
                    .catch(() => load());
                return true;
            }
            if (next.run != run || next.table != attrs.table) {
                run = next.run;
                attrs = next;
                prof = auto = spec = null;
                memo = {};
                load();
            }
            return true;
        },
        view: () => {
            return (
                <div data-auto-chart data-busy={busy}>
                    <div data-chart-canvas>
                        {spec?.reason && (
                            <p data-chart-reason>
                                <i class="vp:i-[solar--magic-stick-3-linear]" /> {spec.reason}
                            </p>
                        )}
                        {error ? (
                            m(KpiError, { onretry: load })
                        ) : !prof || (busy && !out) ? (
                            m(KpiSkeleton)
                        ) : !spec || !out ? (
                            <p data-chart-empty>{$L.l2544}</p>
                        ) : out.kind == "kpi" ? (
                            <div data-chart-kpis>
                                {out.tiles.map((k) => (
                                    <div data-kpi-card role="group" aria-label={$U.number.kpiSentence(k.label, k.value, "", k.value == "—" ? $L.l6788 : "")}>
                                        <div data-kpi-body>
                                            <span data-kpi-label title={k.label}>
                                                {k.label}
                                            </span>
                                            <div data-kpi-value>
                                                <b>{k.value}</b>
                                            </div>
                                            {k.value == "—" && m(KpiEmptyNote)}
                                        </div>
                                    </div>
                                ))}
                            </div>
                        ) : out.kind == "table" ? (
                            <p data-chart-empty>{$L.l2587}</p>
                        ) : out.kind == "map" ? (
                            <section data-chart-map>
                                {m(MapBoard, {
                                    key: `${renders}-${$U.color.isDark()}`,
                                    option: out.view,
                                    display: out.display,
                                })}
                            </section>
                        ) : (
                            out.panels.map((p, i) => (
                                // keyed on the theme too: a chart's inks are set when it is built
                                <section key={`${renders}-${i}-${$U.color.isDark()}`}>
                                    {p.title && <h5>{p.title}</h5>}
                                    {/* a one-line text summary of the chart for screen readers */}
                                    <p data-chart-summary>
                                        {[spec?.type, ...(spec?.measures ?? []).map((x) => label(x))].filter(Boolean).join(", ")}
                                    </p>
                                    <div data-chart-panel style={`height: ${p.height}px`}>
                                        {m(ChartBoard, { option: $U.chart.buildOption({ colorStore, view: p.view }) })}
                                    </div>
                                </section>
                            ))
                        )}
                    </div>
                    {prof && (
                        <aside data-chart-config>
                            <h4>{$L.l2545}</h4>
                            <label>
                                <span>{$L.l2546}</span>
                                <button type="button" data-chart-type-current onclick={() => (showTypes = !showTypes)}>
                                    {/* no chart yet (nothing to chart, or SQL not run since a fix): a prompt, not "NO LABEL" */}
                                    {spec ? <i class={$A.safe.icon("dashboards", spec.type)} /> : <i class="vp:i-[solar--chart-2-linear]" />}
                                    {spec ? $A.safe.label("dashboards", spec.type) : $L.l6207}
                                    {spec && auto?.type == spec.type && <small>auto</small>}
                                    <i class="vp:ml-auto vp:i-[solar--alt-arrow-down-linear]" />
                                </button>
                            </label>
                            {showTypes && (
                                <div data-chart-types>
                                    {TYPES.map((t) => {
                                        const why = cannot(t, prof!);
                                        return (
                                            <button
                                                type="button"
                                                title={why ?? $A.safe.label("dashboards", t)}
                                                disabled={!!why}
                                                data-active={spec?.type == t}
                                                data-best={auto?.type == t}
                                                onclick={() => (
                                                    (showTypes = false),
                                                    spec && (memo[FAMILY[spec.type]] = spec),
                                                    (spec = specFor(t, prof!, spec, memo)),
                                                    load()
                                                )}
                                            >
                                                <i class={$A.safe.icon("dashboards", t)} />
                                                <span>{$A.safe.label("dashboards", t)}</span>
                                                {auto?.type == t && <small>{$L.l2588}</small>}
                                            </button>
                                        );
                                    })}
                                </div>
                            )}
                            {spec && wellsView({ spec, prof: prof!, choose })}
                            {auto && spec != auto && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                    onclick={() => ((spec = auto), load())}
                                >
                                    {$L.l2551}
                                </button>
                            )}
                        </aside>
                    )}
                </div>
            );
        },
    };
};
