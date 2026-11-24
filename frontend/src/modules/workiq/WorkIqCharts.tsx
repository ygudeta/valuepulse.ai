import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";

/** GridCraft's API (window.gridcraft). */
type Sheet = { execute: (command: string, params?: unknown) => Promise<any> };

type Chart = {
    /** PulseBI chart type (VPTypeData.ChartType) or an Excel variant */
    id: string;
    label: string;
    icon: string;
    /** native: an Excel chart (editable, follows the data); format: conditional formatting; visual: a PulseBI picture */
    how: "native" | "format" | "visual";
    type?: string;
    subtype?: string;
    /** what the selected range should look like */
    hint: string;
};

/** Every PulseBI chart type, mapped onto what a spreadsheet can hold. */
export const CHARTS: Array<Chart> = [
    {
        id: "column",
        label: "Column",
        icon: "vp:i-[solar--chart-2-bold-duotone]",
        how: "native",
        type: "column",
        subtype: "clustered",
        hint: "Categories in the first column, one or more value columns",
    },
    {
        id: "columnStacked",
        label: "Stacked column",
        icon: "vp:i-[solar--chart-2-bold-duotone]",
        how: "native",
        type: "column",
        subtype: "stacked",
        hint: "Categories, then the parts that add up",
    },
    {
        id: "bar",
        label: "Bar",
        icon: "vp:i-[solar--chart-square-bold-duotone]",
        how: "native",
        type: "bar",
        subtype: "clustered",
        hint: "Categories in the first column, one or more value columns",
    },
    {
        id: "barStacked",
        label: "Stacked bar",
        icon: "vp:i-[solar--chart-square-bold-duotone]",
        how: "native",
        type: "bar",
        subtype: "stacked",
        hint: "Categories, then the parts that add up",
    },
    {
        id: "line",
        label: "Line",
        icon: "vp:i-[solar--graph-up-bold-duotone]",
        how: "native",
        type: "line",
        subtype: "markers",
        hint: "Dates or periods in the first column, then series",
    },
    {
        id: "area",
        label: "Area",
        icon: "vp:i-[solar--graph-bold-duotone]",
        how: "native",
        type: "area",
        hint: "Periods in the first column, then series",
    },
    {
        id: "areaStacked",
        label: "Stacked area",
        icon: "vp:i-[solar--graph-bold-duotone]",
        how: "native",
        type: "area",
        subtype: "stacked",
        hint: "Periods, then the parts that add up",
    },
    {
        id: "combo",
        label: "Combo",
        icon: "vp:i-[solar--presentation-graph-bold-duotone]",
        how: "native",
        type: "combo",
        hint: "Categories, a value column (bars) and a second one (line)",
    },
    {
        id: "pie",
        label: "Pie",
        icon: "vp:i-[solar--pie-chart-2-bold-duotone]",
        how: "native",
        type: "pie",
        hint: "Labels and one value column",
    },
    {
        id: "donut",
        label: "Donut",
        icon: "vp:i-[solar--pie-chart-3-bold-duotone]",
        how: "native",
        type: "doughnut",
        hint: "Labels and one value column",
    },
    {
        id: "scatter",
        label: "Scatter",
        icon: "vp:i-[solar--graph-new-bold-duotone]",
        how: "native",
        type: "scatter",
        hint: "An X column and one or more Y columns",
    },
    {
        id: "bubble",
        label: "Bubble",
        icon: "vp:i-[solar--atom-bold-duotone]",
        how: "native",
        type: "bubble",
        hint: "X, Y and bubble size columns",
    },
    {
        id: "radar",
        label: "Radar",
        icon: "vp:i-[solar--radar-bold-duotone]",
        how: "native",
        type: "radar",
        hint: "Dimensions in the first column, a column per series",
    },
    {
        id: "funnel",
        label: "Funnel",
        icon: "vp:i-[solar--filter-bold-duotone]",
        how: "native",
        type: "funnel",
        hint: "Stages and their values, largest first",
    },
    {
        id: "treemap",
        label: "Treemap",
        icon: "vp:i-[solar--widget-4-bold-duotone]",
        how: "native",
        type: "treemap",
        hint: "Category (and sub-category) columns, then a value",
    },
    {
        id: "sunburst",
        label: "Sunburst",
        icon: "vp:i-[solar--sun-2-bold-duotone]",
        how: "native",
        type: "sunburst",
        hint: "Level columns (outer to inner), then a value",
    },
    {
        id: "boxplot",
        label: "Box plot",
        icon: "vp:i-[solar--align-vertical-spacing-bold-duotone]",
        how: "native",
        type: "boxWhisker",
        hint: "One column of values per group",
    },
    {
        id: "candle",
        label: "Candlestick",
        icon: "vp:i-[solar--chart-bold-duotone]",
        how: "native",
        type: "stock",
        hint: "Date, Open, High, Low, Close",
    },
    {
        id: "heatmap",
        label: "Heatmap",
        icon: "vp:i-[solar--widget-5-bold-duotone]",
        how: "format",
        hint: "A grid of numbers with row and column labels: colour shows the value",
    },
    {
        id: "gauge",
        label: "Gauge",
        icon: "vp:i-[solar--round-graph-bold-duotone]",
        how: "visual",
        hint: "A label and one value (a share like 0.82 shows as %)",
    },
    {
        id: "sankey",
        label: "Sankey",
        icon: "vp:i-[solar--routing-2-bold-duotone]",
        how: "visual",
        hint: "Source, Target and Value columns",
    },
    {
        id: "chord",
        label: "Chord",
        icon: "vp:i-[solar--refresh-circle-bold-duotone]",
        how: "visual",
        hint: "Source, Target and Value columns",
    },
    {
        id: "graph",
        label: "Network graph",
        icon: "vp:i-[solar--share-circle-bold-duotone]",
        how: "visual",
        hint: "Source and Target columns (Value optional)",
    },
    {
        id: "tree",
        label: "Tree",
        icon: "vp:i-[solar--structure-bold-duotone]",
        how: "visual",
        hint: "Parent and Child columns, or one column per level",
    },
    {
        id: "mapRegions",
        label: "Filled map",
        icon: "vp:i-[solar--map-bold-duotone]",
        how: "visual",
        hint: "A country, US state, province, US county (name or FIPS) or ZIP column + a value",
    },
    {
        id: "mapPoints",
        label: "Point map",
        icon: "vp:i-[solar--map-point-wave-bold-duotone]",
        how: "visual",
        hint: "Latitude and Longitude columns (a value column sizes the points)",
    },
];

// ---- maps: the same outlines as PulseBI's map widget (public/geo, Natural Earth + Census, public domain)

type Feature = {
    type: "Feature";
    properties: { code: string; name: string; short?: string; iso3?: string; alt?: Array<string>; country?: string };
    geometry: any;
};
type Geo = { type: "FeatureCollection"; features: Array<Feature> };
const geoCache: Record<string, Promise<any>> = {};
const geo = (file: string) => (geoCache[file] ??= fetch(`/geo/${file}.json`).then((r) => r.json()));
const key = (v: unknown) =>
    String(v ?? "")
        .normalize("NFD")
        .replace(/[\u0300-\u036f]/g, "")
        .toLowerCase()
        .replace(/\b(county|parish|borough|state of|republic of|the)\b/g, "")
        .replace(/[^a-z0-9]/g, "");
const MAP_RAMP = ["#cfe1f7", "#9cc2ee", "#5d97df", "#2f6cc4", "#1a4592"];
const LAT = /^(lat|latitude|y)$|(^|[ _])lat(itude)?$/i,
    LON = /^(lon|lng|long|longitude|x)$|(^|[ _])(lon|lng|long)(gitude)?$/i;

/** Which outlines a column of place names or codes belongs to, and the lookup from a cell to its outline. */
const regionsOf = async (values: Array<unknown>) => {
    const levels: Array<[string, (f: Feature) => Array<string>]> = [
        [
            "countries",
            (f) => [f.properties.code, f.properties.iso3 ?? "", f.properties.name, ...(f.properties.alt ?? [])],
        ],
        ["us-states", (f) => [f.properties.code, f.properties.name]],
        [
            "us-counties",
            (f) => [f.properties.code, f.properties.name, f.properties.short ?? "", +f.properties.code + ""],
        ],
        [
            "provinces",
            (f) => [
                f.properties.code,
                f.properties.name,
                f.properties.short ? `${f.properties.country}${f.properties.short}` : "",
            ],
        ],
    ];
    let best: { file: string; geo: Geo; find: Map<string, Feature>; hits: number } | null = null;
    for (const [file, names] of levels) {
        const g: Geo = await geo(file);
        const find = new Map<string, Feature>();
        for (const f of g.features) for (const n of names(f)) if (n && !find.has(key(n))) find.set(key(n), f);
        if (file == "us-counties") {
            // counties named without their state ("Alameda"): the state where most of the names are counties
            const bareStates = new Map<string, Array<string>>();
            for (const f of g.features) {
                const [name, st] = [f.properties.name.split(", ")[0]!, f.properties.name.split(", ").at(-1)!];
                const k = key(name);
                bareStates.set(k, [...(bareStates.get(k) ?? []), st]);
            }
            const byState = new Map<string, number>();
            for (const v of new Set(values.map(key)))
                for (const st of bareStates.get(v) ?? []) byState.set(st, (byState.get(st) ?? 0) + 1);
            const state = [...byState.entries()].sort((a, b) => b[1] - a[1])[0]?.[0];
            if (state)
                for (const f of g.features)
                    if (f.properties.name.endsWith(", " + state)) {
                        const bare = key(f.properties.name.split(", ")[0]);
                        if (!find.has(bare)) find.set(bare, f);
                    }
        }
        const hits = values.filter((v) => find.has(key(v))).length;
        if (!best || hits > best.hits) best = { file, geo: g, find, hits };
        if (hits >= values.length * 0.9) break; // countries before states before counties: the first that fits
    }
    return best!;
};

/** A filled (choropleth) or point map as an ECharts option, on outlines registered with ECharts. */
/** [minLon, minLat, maxLon, maxLat] of an outline. */
const bboxOf = (f: Feature) => {
    let b = [180, 90, -180, -90];
    const walk = (c: any): void => {
        if (typeof c[0] == "number")
            b = [Math.min(b[0]!, c[0]), Math.min(b[1]!, c[1]), Math.max(b[2]!, c[0]), Math.max(b[3]!, c[1])];
        else for (const x of c) walk(x);
    };
    walk(f.geometry?.coordinates ?? []);
    return b as [number, number, number, number];
};
/** The outlines whose centre is near an area (the data's extent plus a margin): the map zooms to where the data is,
 * and a huge neighbour (Russia next to Slovakia) doesn't pull the view out. */
const near = (features: Array<Feature>, box: [number, number, number, number], margin: number) => {
    const close = (b: [number, number, number, number]) => {
        const [x, y] = [(b[0] + b[2]) / 2, (b[1] + b[3]) / 2];
        return x >= box[0] - margin && x <= box[2] + margin && y >= box[1] - margin && y <= box[3] + margin;
    };
    const holds = (b: [number, number, number, number]) =>
        b[0] <= box[0] && b[2] >= box[2] && b[1] <= box[1] && b[3] >= box[3];
    return features
        .map((f) => {
            // a country's far islands (Svalbard, French Guiana) would stretch the view: keep only its parts near the data
            if (f.geometry?.type != "MultiPolygon") return f;
            const parts = (f.geometry.coordinates as Array<any>).filter((poly) => {
                const b = bboxOf({ ...f, geometry: { type: "Polygon", coordinates: poly } });
                return close(b) || holds(b);
            });
            return parts.length ? { ...f, geometry: { type: "MultiPolygon", coordinates: parts } } : f;
        })
        .filter((f) => close(bboxOf(f)) || holds(bboxOf(f)));
};
/** The extent of most of the points (0.5%-99.5%), so a stray row doesn't zoom the map out. */
const extent = (pts: Array<{ lat: number; lon: number }>): [number, number, number, number] => {
    const q = (xs: Array<number>, t: number) =>
        xs[Math.min(xs.length - 1, Math.max(0, Math.round(t * (xs.length - 1))))]!;
    const lons = pts.map((p) => p.lon).sort((a, b) => a - b),
        lats = pts.map((p) => p.lat).sort((a, b) => a - b);
    const cut = pts.length > 200 ? 0.005 : 0;
    return [q(lons, cut), q(lats, cut), q(lons, 1 - cut), q(lats, 1 - cut)];
};
const compact = (n: number) =>
    new Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 }).format(n);
/** Every selected column of a row, as tooltip lines (empty cells left out). */
const rowLines = (head: Array<string>, row: Array<unknown> | undefined, skip: Array<number> = []) =>
    (row ?? [])
        .map((v, i) =>
            skip.includes(i) || v === null || v === "" || !head[i] ? "" : `${head[i]}: <b>${fmtNum(v)}</b>`,
        )
        .filter(Boolean)
        .slice(0, 14)
        .join("<br>");
const fmtNum = (v: unknown) =>
    typeof v == "number" ? v.toLocaleString(undefined, { maximumFractionDigits: 2 }) : String(v ?? "");
/** live: the interactive version (zoom and pan); both carry hover tooltips, which a picture simply doesn't show */
const mapOption = async (id: string, rows: Array<Array<unknown>>, label: string, live = false) => {
    const echarts = await import("echarts");
    const head = rows[0]!.map((h) => String(h ?? "")),
        body = rows.slice(1);
    const numeric = (i: number) =>
        body.length > 0 && body.filter((r) => r[i] !== "" && r[i] != null).every((r) => num(r[i]) !== null);
    const base = {
        animation: false,
        backgroundColor: "#fff",
        title: { text: label, left: "center", textStyle: { fontSize: 16 } },
        tooltip: { trigger: "item", confine: true },
    };
    const visual = (vals: Array<number>, extra: any = {}) => ({
        type: "continuous",
        min: Math.min(...vals),
        max: Math.max(...vals),
        left: 16,
        bottom: 16,
        calculable: false,
        // the ends of the scale, so the shading reads as numbers
        text: [compact(Math.max(...vals)), compact(Math.min(...vals))],
        itemHeight: 120,
        inRange: { color: MAP_RAMP },
        textStyle: { fontSize: 11 },
        ...extra,
    });
    const register = (name: string, _g: Geo, features: Array<Feature>) =>
        echarts.registerMap(name, {
            type: "FeatureCollection",
            features: features.map((f) => ({ ...f, properties: { ...f.properties, name: f.properties.code } })),
        } as any);
    const latCol = head.findIndex((h) => LAT.test(h.trim())),
        lonCol = head.findIndex((h) => LON.test(h.trim()));
    const zipCol = head.findIndex(
        (h, i) => /zip|postal/i.test(h) && body.every((r) => /^\d{5}$/.test(String(r[i] ?? "").padStart(5, "0"))),
    );
    if (id == "mapPoints" || (latCol >= 0 && lonCol >= 0) || zipCol >= 0) {
        // points: latitude/longitude columns, or ZIP codes at their centroids
        let pts: Array<{ name: string; lat: number; lon: number; v: number | null; row: Array<unknown> }>;
        // the value that sizes the points: a measure, not an id or code column
        const valCol = head.findIndex(
            (h, i) =>
                i != latCol &&
                i != lonCol &&
                i != zipCol &&
                numeric(i) &&
                !/(^|[ _])(id|code|key|zip|fips|cds)s?$|^(id|code)/i.test(h.trim()),
        );
        const labelCol = head.findIndex((_, i) => i != latCol && i != lonCol && i != valCol && !numeric(i));
        if (latCol >= 0 && lonCol >= 0) {
            pts = body
                .map((r) => ({
                    name: String(r[labelCol] ?? ""),
                    lat: num(r[latCol])!,
                    lon: num(r[lonCol])!,
                    v: valCol >= 0 ? num(r[valCol]) : null,
                    row: r,
                }))
                .filter((p) => p.lat != null && p.lon != null && Math.abs(p.lat) <= 90 && Math.abs(p.lon) <= 180);
        } else if (zipCol >= 0) {
            const zips: Record<string, [number, number]> = await geo("us-zip");
            pts = body
                .map((r) => ({ z: String(r[zipCol] ?? "").padStart(5, "0"), r }))
                .filter(({ z }) => zips[z])
                .map(({ z, r }) => ({
                    name: labelCol >= 0 ? String(r[labelCol]) : z,
                    lat: zips[z]![0],
                    lon: zips[z]![1],
                    v: valCol >= 0 ? num(r[valCol]) : null,
                    row: r,
                }));
        } else throw new Error("A point map needs Latitude and Longitude columns (or a ZIP column).");
        if (pts.length == 0) throw new Error("None of the rows has a usable latitude and longitude.");
        // the outlines under the points: US states when they're all in the US, otherwise the world
        const inUs = pts.every((p) => p.lat > 18 && p.lat < 72 && p.lon > -180 && p.lon < -60);
        const g: Geo = await geo(inUs ? "us-states" : "countries");
        const vals = pts.map((p) => p.v).filter((v): v is number => v != null);
        const top = vals.length ? Math.max(...vals.map(Math.abs)) || 1 : 1;
        const box = extent(pts);
        // only the outlines around the points, so the map zooms to them (California schools show California, not the US)
        const all = inUs ? g.features : g.features.filter((f) => f.properties.code != "AQ");
        const shownOutlines = near(all, box, Math.max(inUs ? 1 : 4, 0.15 * Math.max(box[2] - box[0], box[3] - box[1])));
        const mapName = `vp-pts-${inUs ? "us" : "world"}-${box.map((x) => Math.round(x)).join("_")}`;
        register(mapName, g, shownOutlines.length ? shownOutlines : all);
        return {
            ...base,
            title: {
                ...base.title,
                text: `${label}: ${pts.length.toLocaleString()} locations${valCol >= 0 ? `, sized by ${head[valCol]}` : ""}`,
            },
            geo: {
                map: mapName,
                roam: live,
                top: 50,
                bottom: 20,
                itemStyle: { areaColor: "#f1f3f6", borderColor: "#c3c9d2", borderWidth: 0.6 },
                emphasis: { disabled: true },
            },
            ...(vals.length ? { visualMap: visual(vals, { dimension: 2, seriesIndex: 0 }) } : {}),
            series: [
                {
                    type: "scatter",
                    coordinateSystem: "geo",
                    // all points in one frame: progressive rendering would be captured half drawn
                    progressive: 0,
                    data: pts.map((p) => ({ name: p.name, value: [p.lon, p.lat, p.v ?? 1], row: p.row })),
                    // every selected column of the point's row, coordinates last
                    tooltip: {
                        formatter: (x: any) =>
                            `<b>${x.name || "Location"}</b><br>` +
                            rowLines(head, x.data?.row, [labelCol, latCol, lonCol]) +
                            `<br><small>${(+x.value[1]).toFixed(4)}, ${(+x.value[0]).toFixed(4)}</small>`,
                    },
                    symbolSize: (v: Array<number>) => (vals.length ? 6 + 22 * Math.sqrt(Math.abs(v[2]!) / top) : 8),
                    itemStyle: { color: "#2f6cc4", opacity: 0.8, borderColor: "#fff", borderWidth: 1 },
                    label:
                        pts.length <= 15
                            ? { show: true, formatter: "{b}", position: "right", fontSize: 10, color: "#333" }
                            : { show: false },
                },
            ],
        };
    }
    // filled: the place column is the text column whose values match the most outlines; the value is the first number column
    const idLike = (h: string) => /(^|[ _])(id|code|key|zip|fips|cds|year)s?$|^(id|code)/i.test(h.trim());
    const valCol =
        [head.findIndex((h, i) => numeric(i) && !idLike(h)), head.findIndex((_, i) => numeric(i))].find(
            (i) => i >= 0,
        ) ?? -1;
    if (valCol < 0) throw new Error("A filled map needs a value column (numbers) next to the places.");
    let place: Awaited<ReturnType<typeof regionsOf>> | null = null,
        placeCol = -1;
    for (let i = 0; i < head.length; i++) {
        if (i == valCol) continue;
        const r = await regionsOf(body.map((x) => x[i]));
        if (r.hits > 0 && (!place || r.hits > place.hits)) ((place = r), (placeCol = i));
    }
    if (!place || placeCol < 0)
        throw new Error("No column matches countries, US states, provinces, US counties or ZIPs.");
    // rows per place are added up (school-level rows make a county total)
    const byPlace = new Map<string, { f: Feature; v: number; label: string; rows: Array<Array<unknown>> }>();
    let dropped = 0;
    for (const r of body) {
        const f = place.find.get(key(r[placeCol])),
            v = num(r[valCol]);
        if (!f || v == null) {
            dropped++;
            continue;
        }
        const was = byPlace.get(f.properties.code);
        byPlace.set(f.properties.code, {
            f,
            v: (was?.v ?? 0) + v,
            label: String(r[placeCol]),
            rows: [...(was?.rows ?? []), r],
        });
    }
    const matched = [...byPlace.values()];
    if (!matched.length) throw new Error("None of the rows matches a place on the map.");
    // provinces and counties: only the countries / states that appear, so the map zooms to them
    const countries = new Set(matched.map((x) => x.f!.properties.country ?? x.f!.properties.code.slice(0, 2)));
    const states = new Set(matched.map((x) => x.f!.properties.name.split(", ").at(-1)));
    const shown =
        place.file == "provinces"
            ? place.geo.features.filter((f) => countries.has(f.properties.country!))
            : place.file == "us-counties"
              ? place.geo.features.filter((f) => states.has(f.properties.name.split(", ").at(-1)))
              : place.file == "countries"
                ? (() => {
                      // around the countries in the data (two neighbours in Europe show Europe, not the world)
                      const world = place.geo.features.filter((f) => f.properties.code != "AQ");
                      let box: [number, number, number, number] = [180, 90, -180, -90];
                      for (const x of matched) {
                          const b = bboxOf(x.f);
                          box = [
                              Math.min(box[0], b[0]),
                              Math.min(box[1], b[1]),
                              Math.max(box[2], b[2]),
                              Math.max(box[3], b[3]),
                          ];
                      }
                      return box[2] - box[0] > 200
                          ? world
                          : near(world, box, Math.max(6, 0.3 * Math.max(box[2] - box[0], box[3] - box[1])));
                  })()
                : place.geo.features.filter((f) => !["PR"].includes(f.properties.code));
    const mapName = `vp-${place.file}-${[...countries, ...states].join("-").slice(0, 60)}`;
    register(mapName, place.geo, shown);
    const vals = matched.map((x) => x.v!);
    return {
        ...base,
        title: { ...base.title, text: `${label}: ${head[valCol]} by ${head[placeCol]}` },
        visualMap: visual(vals),
        series: [
            {
                type: "map",
                map: mapName,
                roam: live,
                top: 50,
                bottom: 20,
                itemStyle: { areaColor: "#f1f3f6", borderColor: "#fff", borderWidth: 0.6 },
                emphasis: { disabled: true },
                label: {
                    show: matched.length <= 12,
                    fontSize: 9,
                    color: "#1f2937",
                    formatter: (p: any) =>
                        matched.find((x) => x.f!.properties.code == p.name)
                            ? matched.find((x) => x.f!.properties.code == p.name)!.label
                            : "",
                },
                data: matched.map((x) => ({ name: x.f!.properties.code, value: x.v })),
                tooltip: {
                    formatter: (x: any) => {
                        const hit = byPlace.get(x.name);
                        if (!hit) return `${x.name}<br><small>no data</small>`;
                        // one row: all its columns; several: the total, then each column of the first rows
                        return hit.rows.length == 1
                            ? `<b>${hit.label}</b><br>${rowLines(head, hit.rows[0], [placeCol])}`
                            : `<b>${hit.label}</b> <small>(${hit.rows.length} rows)</small><br>` +
                                  head
                                      .map((h, i) => {
                                          if (i == placeCol) return "";
                                          const ns = hit.rows
                                              .map((r) => num(r[i]))
                                              .filter((n): n is number => n != null);
                                          return ns.length == hit.rows.length && !idLike(h)
                                              ? `${h}: <b>${fmtNum(ns.reduce((a, b) => a + b, 0))}</b>`
                                              : "";
                                      })
                                      .filter(Boolean)
                                      .slice(0, 14)
                                      .join("<br>");
                    },
                },
            },
        ],
        // what didn't match is said, not silently dropped
        graphic:
            dropped > 0
                ? [
                      {
                          type: "text",
                          right: 16,
                          bottom: 16,
                          style: {
                              text: `${dropped} of ${body.length} rows not on the map`,
                              fill: "#6b7280",
                              fontSize: 11,
                          },
                      },
                  ]
                : [],
    };
};

const colLetters = (n: number) => {
    let s = "";
    for (n += 1; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s;
    return s;
};
const colIndex = (letters: string) => letters.split("").reduce((v, c) => v * 26 + c.charCodeAt(0) - 64, 0) - 1;
const parse = (range: string) => {
    const [a, b = a] = range.replace(/\$/g, "").split(":");
    const ca = a!.match(/([A-Z]+)(\d+)/)!,
        cb = b!.match(/([A-Z]+)(\d+)/)!;
    return { c1: colIndex(ca[1]!), r1: +ca[2]!, c2: colIndex(cb[1]!), r2: +cb[2]! };
};
const num = (v: unknown) =>
    typeof v == "number" ? v : typeof v == "string" && v.trim() !== "" && !isNaN(+v) ? +v : null;

/** The selected range (or, for a single cell, the data around it). Several selected columns (Ctrl/⌘-click) are read side
 * by side, so a map or visual can take "County" and "Enrollment" without them being next to each other. */
const selectedRange = async (ed: Sheet) => {
    let areas = String((await ed.execute("document.inspect", {}))?.selection ?? "A1")
        .split(",")
        .map((x) => x.trim())
        .filter(Boolean);
    if (areas.length == 1 && !areas[0]!.includes(":")) {
        await ed.execute("selection.currentRegion", {}).catch(() => undefined);
        areas = [String((await ed.execute("document.inspect", {}))?.selection ?? areas[0]).split(",")[0]!];
    }
    return { range: areas[0]!, ranges: areas, rows: await readAreas(ed, areas) };
};

/** Areas of the active sheet read side by side (one block of columns each), empty rows dropped. */
const readAreas = async (ed: Sheet, areas: Array<string>) => {
    const blocks: Array<Array<Array<unknown>>> = [];
    for (const area of areas.slice(0, 6)) {
        const read = await ed.execute("sheet.read", { range: area });
        blocks.push((read?.values ?? read ?? []) as Array<Array<unknown>>);
    }
    const height = Math.max(0, ...blocks.map((b) => b.length));
    const rows = Array.from({ length: height }, (_, i) =>
        blocks.flatMap((b) => b[i] ?? Array(b[0]?.length ?? 1).fill(null)),
    );
    return rows.filter((r) => r.some((v) => v !== null && v !== ""));
};

/** ECharts option for the PulseBI visuals a spreadsheet can't draw itself. */
const visualOption = (id: string, rows: Array<Array<unknown>>, title: string): any => {
    const head = rows[0] ?? [],
        body = rows.slice(1);
    const numCol = head.findIndex((_, i) => body.length > 0 && body.every((r) => num(r[i]) !== null));
    const textCols = head.map((_, i) => i).filter((i) => i != numCol);
    const base = {
        animation: false,
        backgroundColor: "#fff",
        title: { text: title, left: "center", textStyle: { fontSize: 16 } },
        tooltip: { trigger: "item", confine: true },
    };
    if (id == "gauge") {
        const v = num(body[0]?.[numCol >= 0 ? numCol : 1]) ?? num(head.find((x) => num(x) !== null)) ?? 0;
        const pct = v <= 1;
        const value = pct ? Math.round(v * 1000) / 10 : v;
        const max = pct ? 100 : Math.pow(10, Math.ceil(Math.log10(Math.max(1, value * 1.2))));
        return {
            ...base,
            series: [
                {
                    type: "gauge",
                    max,
                    progress: { show: true, width: 14 },
                    axisLine: { lineStyle: { width: 14 } },
                    detail: { formatter: pct ? "{value}%" : "{value}", fontSize: 28 },
                    data: [{ value, name: String(body[0]?.[textCols[0] ?? 0] ?? head[0] ?? "") }],
                },
            ],
        };
    }
    const [s, t] = [textCols[0] ?? 0, textCols[1] ?? 1];
    const links = body
        .filter((r) => r[s] != null && r[t] != null && String(r[s]) !== "" && String(r[t]) !== "")
        .map((r) => ({ source: String(r[s]), target: String(r[t]), value: numCol >= 0 ? (num(r[numCol]) ?? 1) : 1 }));
    const names = [...new Set(links.flatMap((l) => [l.source, l.target]))];
    if (!links.length) throw new Error($L.l2486);
    if (id == "sankey")
        return {
            ...base,
            tooltip: {},
            series: [
                {
                    type: "sankey",
                    top: 50,
                    data: names.map((name) => ({ name })),
                    links: links.filter((l) => l.source != l.target),
                    emphasis: { focus: "adjacency" },
                    lineStyle: { color: "gradient", curveness: 0.5 },
                },
            ],
        };
    if (id == "chord")
        return {
            ...base,
            tooltip: {},
            legend: { bottom: 0 },
            series: [
                {
                    type: "chord",
                    center: ["50%", "52%"],
                    radius: ["58%", "64%"],
                    label: { show: true },
                    data: names.map((name) => ({ name })),
                    links,
                },
            ],
        };
    if (id == "graph") {
        const weight = new Map<string, number>();
        links.forEach(
            (l) => (
                weight.set(l.source, (weight.get(l.source) ?? 0) + l.value),
                weight.set(l.target, (weight.get(l.target) ?? 0) + l.value)
            ),
        );
        const top = Math.max(...weight.values());
        return {
            ...base,
            tooltip: {},
            series: [
                {
                    type: "graph",
                    layout: "force",
                    roam: false,
                    top: 50,
                    label: { show: true, position: "right" },
                    force: { repulsion: 220, edgeLength: [60, 140] },
                    data: names.map((name) => ({ name, symbolSize: 12 + 30 * ((weight.get(name) ?? 0) / top) })),
                    links: links.map((l) => ({ source: l.source, target: l.target })),
                    lineStyle: { color: "source", curveness: 0.2, opacity: 0.6 },
                },
            ],
        };
    }
    // tree: parent/child pairs, or one column per level
    type Node = { name: string; children: Array<Node> };
    const nodes = new Map<string, Node>();
    const node = (n: string) => nodes.get(n) ?? (nodes.set(n, { name: n, children: [] }), nodes.get(n)!);
    const children = new Set<string>();
    if (textCols.length > 2)
        body.forEach((r) => {
            let parent: Node | null = null,
                path = "";
            for (const c of textCols) {
                if (r[c] == null || String(r[c]) === "") break;
                path = `${path}›${r[c]}`;
                const n = nodes.get(path) ?? (nodes.set(path, { name: String(r[c]), children: [] }), nodes.get(path)!);
                if (parent && !parent.children.includes(n)) (parent.children.push(n), children.add(path));
                parent = n;
            }
        });
    else links.forEach((l) => (node(l.source).children.push(node(l.target)), children.add(l.target)));
    const roots = [...nodes.entries()].filter(([k]) => !children.has(k)).map(([, n]) => n);
    const root = roots.length == 1 ? roots[0]! : { name: title, children: roots };
    return {
        ...base,
        tooltip: {},
        series: [
            {
                type: "tree",
                data: [root],
                top: 50,
                left: "12%",
                bottom: 20,
                right: "22%",
                symbolSize: 9,
                initialTreeDepth: -1,
                label: { position: "left", verticalAlign: "middle", align: "right" },
                leaves: { label: { position: "right", align: "left" } },
            },
        ],
    };
};

/** Renders a PulseBI visual off screen and returns a PNG (base64). */
const renderPng = async (option: any) => {
    const echarts = await import("echarts");
    const div = document.createElement("div");
    div.style.cssText = "position:fixed;left:-10000px;top:0;width:960px;height:600px";
    document.body.append(div);
    try {
        const chart = echarts.init(div, null, { renderer: "canvas" });
        chart.setOption(option);
        if (option.series?.[0]?.layout == "force") await new Promise((r) => setTimeout(r, 1500)); // let the layout settle
        const url = chart.getDataURL({ type: "png", pixelRatio: 2, backgroundColor: "#fff" });
        chart.dispose();
        return url.split(",")[1]!;
    } finally {
        div.remove();
    }
};

/** Adds the chart for the selected range. Returns a short description of what was added. */
export const insertChart = async (ed: Sheet, c: Chart) => {
    const { range, ranges, rows } = await selectedRange(ed);
    if (rows.length < 2) throw new Error($L.l2487);
    const b = parse(range);
    const title = String(rows[0]?.[rows[0].length - 1] ?? c.label);
    // next to the data, below the charts and pictures already on the sheet (about 18 rows each)
    const ins = await ed.execute("document.inspect", {}).catch(() => null);
    // activeSheet is the sheet's index (older builds gave its name)
    const sheet =
        (typeof ins?.activeSheet == "number" ? ins.sheets?.[ins.activeSheet] : null) ??
        (ins?.sheets ?? []).find((x: any) => x.name == ins?.activeSheet) ??
        ins?.sheets?.[0];
    const objects =
        (sheet?.charts?.length ?? 0) + (typeof sheet?.images == "number" ? sheet.images : (sheet?.images?.length ?? 0));
    // beside the whole table, not over it (a selection of two columns in a wide table would otherwise cover the rest)
    const used =
        typeof sheet?.usedRange == "string" && /[A-Z]+\d+:[A-Z]+\d+/.test(sheet.usedRange)
            ? parse(sheet.usedRange)
            : null;
    const right = Math.max(b.c2, ...(ranges ?? []).map((r) => parse(r).c2), used && used.r1 <= b.r1 + 1 ? used.c2 : -1);
    const at = `${colLetters(right + 2)}${b.r1 + objects * 18}`;
    if (c.how == "native") {
        await ed.execute("insert.chart", {
            range,
            type: c.type,
            ...(c.subtype ? { subtype: c.subtype } : {}),
            title: `${c.label}: ${title}`,
            at,
        });
        await ed.execute("selection.set", { range: at }).catch(() => undefined); // the view goes to the new chart
        return `${c.label} · ${range}`;
    }
    if (c.how == "format") {
        // heatmap: a three-colour scale over the numbers (labels in the first row and column stay as they are)
        const values = `${colLetters(b.c1 + 1)}${b.r1 + 1}:${colLetters(b.c2)}${b.r2}`;
        await ed.execute("home.conditionalFormat", {
            range: values,
            rule: { type: "colorScale", colors: ["#63BE7B", "#FFEB84", "#F8696B"] },
        });
        return `${c.label} · ${values}`;
    }
    const option = c.id.startsWith("map")
        ? await mapOption(c.id, rows, c.label)
        : visualOption(c.id, rows, `${c.label}: ${title}`);
    const png = await renderPng(option);
    await ed.execute("insert.picture", {
        base64: png,
        mime: "image/png",
        at,
        width: 480,
        height: 300,
        alt: `${c.label} (PulseBI) of ${range}`,
    });
    // the picture is static; the workbook remembers what it shows, so the live version (hover, zoom) can be opened
    await register(ed, {
        t: c.id,
        s: sheet?.name ?? "",
        r: ranges,
        at,
        title: option?.title?.text ?? `${c.label}: ${title}`,
    }).catch(() => undefined);
    await ed.execute("selection.set", { range: at }).catch(() => undefined); // the view goes to the new chart
    return `${c.label} · ${range}`;
};

// ---- live PulseBI visuals: pictures in the sheet, interactive in a viewer

/** What a PulseBI picture shows, kept in the workbook as a hidden defined name (saved with the file, like an add-in's
 * metadata): its type, sheet, the cell areas it reads and where the picture sits. */
export type VisualSpec = { t: string; s: string; r: Array<string>; at: string; title?: string; name?: string };
const PREFIX = "_PulseBI_";

const register = async (ed: Sheet, spec: VisualSpec) => {
    const names: Array<{ name: string }> = (await ed.execute("document.inspect", {}))?.names ?? [];
    const n =
        1 +
        Math.max(0, ...names.filter((x) => x.name.startsWith(PREFIX)).map((x) => +x.name.slice(PREFIX.length) || 0));
    const json = JSON.stringify(spec).replace(/"/g, '""');
    await ed.execute("formulas.defineName", { name: `${PREFIX}${n}`, refersTo: `="${json}"` });
};

/** The PulseBI visuals the workbook knows about (newest first). */
export const visualsOf = async (ed: Sheet): Promise<Array<VisualSpec>> => {
    const names: Array<{ name: string; refersTo: string }> = (await ed.execute("document.inspect", {}))?.names ?? [];
    return names
        .filter((x) => x.name.startsWith(PREFIX))
        .map((x) => {
            try {
                const json = x.refersTo.replace(/^="/, "").replace(/"$/, "").replace(/""/g, '"');
                return { ...(JSON.parse(json) as VisualSpec), name: x.name } as VisualSpec | null;
            } catch {
                return null as VisualSpec | null;
            }
        })
        .filter((x: VisualSpec | null): x is VisualSpec => !!x)
        .reverse();
};

/** The visuals of the workbook, and those on the sheet that's open (for the "Interactive visuals" button). */
export const visualsHere = async (ed: Sheet) => {
    const ins = await ed.execute("document.inspect", {});
    const active = typeof ins?.activeSheet == "number" ? ins.sheets?.[ins.activeSheet]?.name : ins?.activeSheet;
    const all = await visualsOf(ed);
    return { all, here: all.filter((v) => v.s == active) };
};

/** A visual's ECharts option from the cells as they are now (the picture may be older). */
const liveOption = async (ed: Sheet, v: VisualSpec) => {
    const ins = await ed.execute("document.inspect", {});
    const i = (ins?.sheets ?? []).findIndex((x: any) => x.name == v.s);
    if (i >= 0) await ed.execute("sheet.activate", { sheet: i });
    const rows = await readAreas(ed, v.r);
    if (rows.length < 2) throw new Error($L.l2487);
    const c = CHARTS.find((x) => x.id == v.t);
    const label = c?.label ?? v.t;
    return v.t.startsWith("map") ? await mapOption(v.t, rows, label, true) : visualOption(v.t, rows, v.title ?? label);
};

interface WorkIqVisualViewer extends VPTypeApp.DialogAttributes {
    editor: () => Sheet | undefined;
    visuals: Array<VisualSpec>;
    pick?: VisualSpec;
}

/** The PulseBI visuals of this workbook, live: hover for values, scroll to zoom, drag to pan; drawn from the cells now. */
export const WorkIqVisualViewer: m.ClosureComponent<WorkIqVisualViewer> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "large";
    let current = attrs.pick ?? attrs.visuals[0],
        chart: any = null,
        host: HTMLElement | null = null,
        busy = false,
        error = "";
    const show = async (v: VisualSpec) => {
        current = v;
        busy = true;
        error = "";
        m.redraw();
        try {
            const ed = attrs.editor();
            if (!ed || !host) return;
            const option = await liveOption(ed, v);
            const echarts = await import("echarts");
            if (!chart) {
                chart = echarts.init(host, null, { renderer: "canvas" });
                // the dialog settles its size after opening: follow it, so the map isn't cut off
                new ResizeObserver(() => chart?.resize()).observe(host);
            }
            chart.clear();
            chart.setOption({ ...option, animation: true });
        } catch (e: any) {
            error = e?.message ?? $L.l104;
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const resize = () => chart?.resize();
    return {
        oncreate: () => window.addEventListener("resize", resize),
        onremove: () => (window.removeEventListener("resize", resize), chart?.dispose()),
        view: () => (
            <article data-visual-viewer>
                <header>
                    <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l3046}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div>
                    <nav>
                        {attrs.visuals.map((v) => (
                            <button type="button" data-active={v === current} onclick={() => show(v)}>
                                <i
                                    class={
                                        CHARTS.find((c) => c.id == v.t)?.icon ?? "vp:i-[solar--chart-2-bold-duotone]"
                                    }
                                />
                                <span>
                                    <b>{v.title ?? v.t}</b>
                                    <small>
                                        {v.s} · {v.r.join(", ")}
                                    </small>
                                </span>
                            </button>
                        ))}
                    </nav>
                    <section data-busy={busy}>
                        <div
                            data-visual-canvas
                            oncreate={({ dom }) => {
                                // drawn once the element is in the page (the dialog mounts its content itself)
                                host = dom as HTMLElement;
                                if (current) requestAnimationFrame(() => show(current!));
                            }}
                        />
                        {error && <p data-visual-error>{error}</p>}
                        <small>{$L.l3048}</small>
                    </section>
                </div>
            </article>
        ),
    };
};

interface WorkIqChartGallery extends VPTypeApp.DialogAttributes {
    editor: () => Sheet | undefined;
}

/** Insert › Chart: every PulseBI chart type for the selected cells. */
export const WorkIqChartGallery: m.ClosureComponent<WorkIqChartGallery> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "large";
    let busy = "";
    const pick = async (c: Chart) => {
        const ed = attrs.editor();
        if (!ed || busy) return;
        busy = c.id;
        m.redraw();
        try {
            const done = await insertChart(ed, c);
            $U.dialog.close(attrs);
            $U.toast.open({ type: "success", message: `${$L.l2488} ${done}` });
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        } finally {
            busy = "";
            m.redraw();
        }
    };
    const group = (title: string, note: string, list: Array<Chart>) => (
        <section>
            <h4>
                {title} <small>{note}</small>
            </h4>
            <div data-chart-grid>
                {list.map((c) => (
                    <button
                        type="button"
                        data-chart={c.id}
                        data-busy={busy == c.id}
                        disabled={!!busy}
                        title={c.hint}
                        onclick={() => pick(c)}
                    >
                        <i class={busy == c.id ? "vp:i-[svg-spinners--ring-resize]" : c.icon} />
                        <b>{c.label}</b>
                        <small>{c.hint}</small>
                    </button>
                ))}
            </div>
        </section>
    );
    return {
        view: () => (
            <article data-chart-gallery>
                <header>
                    <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l2480}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div>
                    <p>{$L.l2481}</p>
                    {group(
                        $L.l2482,
                        $L.l2483,
                        CHARTS.filter((c) => c.how != "visual"),
                    )}
                    {group(
                        $L.l2484,
                        $L.l2485,
                        CHARTS.filter((c) => c.how == "visual"),
                    )}
                </div>
            </article>
        ),
    };
};
