import m from "mithril";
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
    reason?: string;
};
type Col = { name: string; type: string };
type Role = "time" | "metric" | "dimension" | "lat" | "lon";
type PCol = Col & { role: Role; distinct: number; percent: boolean; region?: "country" | "us-state" | "province" };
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
const ONE_MEASURE = [
    "pie",
    "donut",
    "gauge",
    "funnel",
    "heatmap",
    "sankey",
    "chord",
    "graph",
    "treemap",
    "sunburst",
    "tree",
    "boxplot",
];
const TWO_DIMS = ["heatmap", "sankey", "chord", "graph", "treemap", "sunburst", "tree"];

const label = (name: string) => name.replace(/_/g, " ").replace(/\b\w/g, (c) => c.toUpperCase());
const unitOf = (name: string) => (RATE.test(name) ? "rate" : MONEY.test(name) ? "money" : "count");
const agg = (c: string) => `${AVERAGED.test(c) ? "avg" : "sum"}(${ident(c)})::DOUBLE`;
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
            return { ...c, role, distinct, percent, region };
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
        return { type: "map", x: lat.name, y: lon.name, measures: m.slice(0, 3), reason: $L.l2563 };
    const place = dims.find((c) => c.region);
    if (place && metrics.length && place.distinct >= 2)
        return { type: "map", x: place.name, measures: m.slice(0, 3), reason: $L.l2564.replace("%c%", place.name) };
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
    // 6. several measures in one unit on a few categories: radar
    if (metrics.length >= 3 && dimCount == 1 && d0 && p.rows <= 12 && new Set(m.map(unitOf)).size == 1)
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

/** The default fields for a type the person picks. */
const specFor = (t: VizType, p: Profile, prev: ChartSpec | null): ChartSpec => {
    const metrics = p.cols.filter((c) => c.role == "metric").map((c) => c.name),
        dims = p.cols.filter((c) => c.role == "dimension" || c.role == "time"),
        lat = p.cols.find((c) => c.role == "lat"),
        lon = p.cols.find((c) => c.role == "lon"),
        place = p.cols.find((c) => c.region);
    const keep = prev?.measures?.filter((x) => metrics.includes(x)) ?? [];
    const ms = keep.length ? keep : metrics.slice(0, 1);
    const x = prev?.x && dims.some((d) => d.name == prev.x) ? prev.x : dims[0]?.name;
    if (t == "map")
        return lat && lon
            ? { type: t, x: lat.name, y: lon.name, measures: ms }
            : { type: t, x: place?.name, measures: ms };
    if (t == "scatter" || t == "bubble")
        return { type: t, x: metrics[0], measures: metrics.slice(1, t == "bubble" ? 3 : 2) };
    if (TWO_DIMS.includes(t)) return { type: t, x, y: dims.find((d) => d.name != x)?.name, measures: ms.slice(0, 1) };
    if (t == "kpi") return { type: t, measures: metrics.slice(0, 6) };
    if (ONE_MEASURE.includes(t)) return { type: t, x, measures: ms.slice(0, 1) };
    return { type: t, x, measures: ms, series: prev?.series };
};

type Panel = { title?: string; view: VPTypeData.ChartView; height: number };
type Rendered =
    | { kind: "chart"; panels: Array<Panel> }
    | { kind: "map"; view: VPTypeData.MapView; display: VPTypeBI.MapDisplay }
    | { kind: "kpi"; tiles: Array<{ label: string; value: string }> }
    | { kind: "table" };

const fmtNumber = (v: unknown, name: string) => {
    const n = Number(val(v));
    if (!Number.isFinite(n)) return txt(v);
    if (RATE.test(name) && Math.abs(n) <= 1.5) return `${(n * 100).toFixed(1)}%`;
    return String($U.number.humanized(n) ?? n);
};

const heightFor = (s: ChartSpec, cats: number, measures: number) =>
    s.type == "bar" && cats > 8
        ? Math.max(260, cats * (8 + measures * 10) + 80)
        : ["pie", "donut", "radar"].includes(s.type)
          ? 360
          : 320;

const view = (
    type: string,
    dims: Array<{ name: string; type?: "number" | "ordinal" | "time" }>,
    source: Array<Array<string | number>>,
) => ({ type, dataset: { dimensions: dims, source } }) as unknown as VPTypeData.ChartView;

/** Normalised measures (0..1) and their ranges, for map markers and regions. */
const scaled = (data: Array<Record<string, unknown>>, measures: Array<string>) => {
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
        minLabel: fmtNumber(ranges[i]!.min, x),
        maxLabel: fmtNumber(ranges[i]!.max, x),
    }));
    return { at, meta };
};

/** The data for the spec, shaped as PulseBI views, from the result's DuckDB table. */
const render = async (table: string, s: ChartSpec, p: Profile): Promise<Rendered> => {
    const t = ident(table);
    const isTime = !!s.x && p.cols.find((c) => c.name == s.x)?.role == "time";
    if (s.type == "table") return { kind: "table" };
    if (s.type == "kpi" || s.type == "gauge") {
        const [r] = await sqlRows(`SELECT ${s.measures.map((x) => `${agg(x)} AS ${ident(x)}`).join(", ")} FROM ${t}`);
        if (s.type == "kpi")
            return { kind: "kpi", tiles: s.measures.map((x) => ({ label: label(x), value: fmtNumber(r?.[x], x) })) };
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
            const labelCol = p.cols.find((c) => c.role == "dimension");
            const data = await sqlRows(
                `SELECT ${ident(s.x!)}::DOUBLE AS lat, ${ident(s.y)}::DOUBLE AS lon, ${labelCol ? `${ident(labelCol.name)}::VARCHAR` : "NULL"} AS label${ms}
                 FROM ${t} WHERE ${ident(s.x!)} IS NOT NULL AND ${ident(s.y)} IS NOT NULL GROUP BY 1, 2, 3 LIMIT 5000`,
            );
            const { at, meta } = scaled(data, s.measures);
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
                        extra: s.measures.map((x, i) => `${label(x)}: <b>${fmtNumber(r[`m${i}`], x)}</b>`),
                    })),
                } as VPTypeData.MapView,
            };
        }
        // regions: a filled map by country / state
        const col = p.cols.find((c) => c.name == s.x);
        const data = await sqlRows(
            `SELECT ${ident(s.x!)}::VARCHAR AS r${ms} FROM ${t} WHERE ${ident(s.x!)} IS NOT NULL GROUP BY 1`,
        );
        const { at, meta } = scaled(data, s.measures);
        const level = col?.region ?? "country";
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
                        note: s.measures.map((x, i) => `${label(x)}: ${fmtNumber(r[`m${i}`], x)}`).join(" · "),
                        m: at(r),
                    };
                }),
            } as VPTypeData.MapView,
        };
    }
    if (s.type == "scatter" || s.type == "bubble") {
        const lab = p.cols.find((c) => c.role == "dimension");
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
                            ...cols.map((c) => ({ name: label(c), type: "number" as const })),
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
                        [
                            { name: s.x!, type: "ordinal" },
                            { name: s.y!, type: "ordinal" },
                            { name: label(s.measures[0]!) },
                        ],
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
                    view: view(s.type, [xDim, ...keys.map((n) => ({ name: n }))], source),
                    height: heightFor(s, xs.length, 1),
                },
            ],
        };
    }
    const data = await sqlRows(
        `SELECT ${x} AS x, ${s.measures.map((c) => `${agg(c)} AS ${ident(c)}`).join(", ")} FROM ${t} WHERE ${x} IS NOT NULL GROUP BY 1
         ORDER BY ${isTime ? "1" : "2 DESC NULLS LAST"} LIMIT ${limit}`,
    );
    // one unit per axis: counts, money and rates get their own panel (never a dual axis); radar/pie/funnel take one set
    const groups =
        ["bar", "line", "area"].includes(s.type) && s.measures.length > 1
            ? Object.values(
                  s.measures.reduce((g: Record<string, Array<string>>, c) => ((g[unitOf(c)] ??= []).push(c), g), {}),
              )
            : [s.measures];
    return {
        kind: "chart",
        panels: groups.map((ms) => ({
            title: groups.length > 1 ? ms.map(label).join(", ") : undefined,
            view: view(
                s.type,
                [xDim, ...ms.map((n) => ({ name: label(n) }))],
                data.map((r) => [when(r.x, isTime), ...ms.map((c) => num(r[c]))]),
            ),
            height: heightFor(s, data.length, ms.length),
        })),
    };
};

interface AutoChart {
    table: string;
    columns: Array<Col>;
    /** a new value per query run: the automatic pick runs again */
    run?: number;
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
        /** one per finished render: PulseBI's ChartBoard/MapBoard read their option only when created */
        renders = 0;
    const colorStore = { stop: 0 } as VPTypeApp.ColorStore;

    const load = async () => {
        busy = true;
        error = "";
        m.redraw();
        try {
            if (!prof) {
                prof = await profile(attrs.table, attrs.columns);
                auto = pickType(prof, await sqlRows(`SELECT * FROM ${ident(attrs.table)} LIMIT 12`));
                spec = auto;
            }
            out = spec ? await render(attrs.table, spec, prof) : null;
            renders++;
        } catch (e) {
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
            if (next.run != run || next.table != attrs.table) {
                run = next.run;
                attrs = next;
                prof = auto = spec = null;
                load();
            }
            return true;
        },
        view: () => {
            const cols = prof?.cols ?? [];
            const metrics = cols.filter((c) => c.role == "metric");
            const dims = cols.filter((c) => c.role == "dimension" || c.role == "time");
            const maxMeasures = ONE_MEASURE.includes(spec?.type ?? "") || spec?.series ? 1 : 5;
            return (
                <div data-auto-chart data-busy={busy}>
                    <div data-chart-canvas>
                        {spec?.reason && (
                            <p data-chart-reason>
                                <i class="vp:i-[solar--magic-stick-3-linear]" /> {spec.reason}
                            </p>
                        )}
                        {error ? (
                            <p data-chart-empty>{error}</p>
                        ) : !prof || (busy && !out) ? (
                            <p data-chart-empty>{$L.l2543}</p>
                        ) : !spec || !out ? (
                            <p data-chart-empty>{$L.l2544}</p>
                        ) : out.kind == "kpi" ? (
                            <div data-chart-kpis>
                                {out.tiles.map((k) => (
                                    <div>
                                        <small>{k.label}</small>
                                        <b>{k.value}</b>
                                    </div>
                                ))}
                            </div>
                        ) : out.kind == "table" ? (
                            <p data-chart-empty>{$L.l2587}</p>
                        ) : out.kind == "map" ? (
                            <section data-chart-map>
                                {m(MapBoard, {
                                    key: renders,
                                    option: out.view,
                                    display: out.display,
                                })}
                            </section>
                        ) : (
                            out.panels.map((p, i) => (
                                <section key={`${renders}-${i}`}>
                                    {p.title && <h5>{p.title}</h5>}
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
                                    <i class={$A.safe.icon("dashboards", spec?.type)} />
                                    {$A.safe.label("dashboards", spec?.type)}
                                    {auto?.type == spec?.type && <small>auto</small>}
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
                                                    (spec = specFor(t, prof!, spec)),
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
                            {spec && !["kpi", "table"].includes(spec.type) && (
                                <label>
                                    <span>
                                        {spec.type == "map" && spec.y
                                            ? "Latitude"
                                            : spec.type == "scatter" || spec.type == "bubble"
                                              ? "X (measure)"
                                              : $L.l2547}
                                    </span>
                                    <select
                                        onchange={(e: Event) => choose({ x: (e.target as HTMLSelectElement).value })}
                                    >
                                        {(spec.type == "scatter" || spec.type == "bubble"
                                            ? metrics
                                            : spec.type == "map" && spec.y
                                              ? cols.filter((c) => c.role == "lat")
                                              : dims
                                        ).map((c) => (
                                            <option value={c.name} selected={spec?.x == c.name}>
                                                {c.name}
                                            </option>
                                        ))}
                                    </select>
                                </label>
                            )}
                            {spec && TWO_DIMS.includes(spec.type) && (
                                <label>
                                    <span>{$L.l2589}</span>
                                    <select
                                        onchange={(e: Event) => choose({ y: (e.target as HTMLSelectElement).value })}
                                    >
                                        {dims
                                            .filter((c) => c.name != spec?.x)
                                            .map((c) => (
                                                <option value={c.name} selected={spec?.y == c.name}>
                                                    {c.name}
                                                </option>
                                            ))}
                                    </select>
                                </label>
                            )}
                            {spec?.type != "table" && (
                                <fieldset>
                                    <span>{$L.l2548}</span>
                                    {metrics
                                        .filter((c) => c.name != spec?.x)
                                        .map((c) => {
                                            const on = !!spec?.measures.includes(c.name);
                                            return (
                                                <label data-chart-measure>
                                                    <input
                                                        type="checkbox"
                                                        checked={on}
                                                        disabled={
                                                            !on &&
                                                            (spec?.measures.length ?? 0) >= maxMeasures &&
                                                            maxMeasures > 1
                                                        }
                                                        onchange={() =>
                                                            choose({
                                                                measures: on
                                                                    ? spec!.measures.filter((x) => x != c.name)
                                                                    : maxMeasures == 1
                                                                      ? [c.name]
                                                                      : [...(spec?.measures ?? []), c.name].slice(
                                                                            0,
                                                                            maxMeasures,
                                                                        ),
                                                            })
                                                        }
                                                    />
                                                    {c.name}
                                                    {AVERAGED.test(c.name) && <small>avg</small>}
                                                </label>
                                            );
                                        })}
                                </fieldset>
                            )}
                            {spec && ["bar", "line", "area", "combo"].includes(spec.type) && (
                                <label>
                                    <span>{$L.l2549}</span>
                                    <select
                                        onchange={(e: Event) => {
                                            const v = (e.target as HTMLSelectElement).value || undefined;
                                            choose({
                                                series: v,
                                                measures: v ? spec!.measures.slice(0, 1) : spec!.measures,
                                            });
                                        }}
                                    >
                                        <option value="" selected={!spec.series}>
                                            {$L.l2550}
                                        </option>
                                        {cols
                                            .filter(
                                                (c) =>
                                                    c.role == "dimension" &&
                                                    c.distinct >= 2 &&
                                                    c.distinct <= 12 &&
                                                    c.name != spec?.x,
                                            )
                                            .map((c) => (
                                                <option value={c.name} selected={spec?.series == c.name}>
                                                    {c.name}
                                                </option>
                                            ))}
                                    </select>
                                </label>
                            )}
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
