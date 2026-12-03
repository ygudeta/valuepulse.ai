import m from "mithril";
import L from "leaflet";
import "leaflet/dist/leaflet.css";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface MapBoard {
    option: VPTypeData.MapView;
    /** Marker and basemap style set in the widget editor (drawn here; never re-runs the query). */
    display?: VPTypeBI.MapDisplay;
    className?: string;
    onMount?: (map: L.Map) => void;
    /** Click a region: drill into it (zoom) and filter the board by it; returns true when the board was filtered. */
    onPick?: (value: string) => boolean | void;
}

type Point = NonNullable<VPTypeData.MapView["static"]>[number];

/** Sequential ramps, light -> deep (one hue each). Dark mode reads them deep -> light so big values stay brightest. */
export const MAP_RAMPS: Record<string, Array<string>> = {
    blue: ["#cfe1f7", "#9cc2ee", "#5d97df", "#2f6cc4", "#1a4592"],
    orange: ["#fde3c4", "#fbb57a", "#f2803f", "#d2512a", "#9b2a1b"],
    green: ["#d3eed8", "#9fd8ac", "#5fb878", "#2f8f4e", "#16632f"],
    purple: ["#e6dcf7", "#c5abef", "#9b74df", "#7148c2", "#4a2a8f"],
    gray: ["#e1e4e8", "#b9bfc7", "#8b939e", "#5d6672", "#353c46"],
};
export const MAP_SHAPES = [
    "circle",
    "square",
    "plus",
    "diamond",
    "triangle",
    "triangleDown",
    "star",
    "cross",
    "pin",
] as const;
/** Basemaps (Tableau's set, on OpenStreetMap / OpenTopoMap tiles, no key needed). auto = light grey / dark by theme. */
export const MAP_BASEMAPS = [
    "auto",
    "light",
    "muted",
    "dark",
    "navy",
    "streets",
    "terrain",
    "satellite",
    "ocean",
    "none",
] as const;

/**
 * Density (heat) layer: each point a soft disc weighted by its value, summed on a canvas and coloured along the ramp
 * (Tableau's density marks). Redrawn on pan and zoom; ignores the mouse so the map stays usable.
 */
const HeatLayer = (L.Layer as any).extend({
    initialize(
        points: Array<[number, number, number]>,
        options: { radius: number; ramp: Array<string>; opacity: number },
    ) {
        this._points = points;
        this._o = options;
    },
    onAdd(map: L.Map) {
        this._map = map;
        const c = (this._canvas = L.DomUtil.create("canvas", "vp-heat") as HTMLCanvasElement);
        c.style.position = "absolute";
        c.style.pointerEvents = "none";
        map.getPanes().overlayPane.appendChild(c);
        map.on("moveend zoomend resize", this._draw, this);
        this._draw();
    },
    onRemove(map: L.Map) {
        map.off("moveend zoomend resize", this._draw, this);
        this._canvas.remove();
    },
    _palette() {
        const c = document.createElement("canvas");
        c.width = 256;
        c.height = 1;
        const ctx = c.getContext("2d")!,
            g = ctx.createLinearGradient(0, 0, 256, 0),
            ramp = this._o.ramp as Array<string>;
        ramp.forEach((col, i) => g.addColorStop(0.15 + (0.85 * i) / Math.max(1, ramp.length - 1), col));
        g.addColorStop(0, ramp[0]);
        ctx.fillStyle = g;
        ctx.fillRect(0, 0, 256, 1);
        return ctx.getImageData(0, 0, 256, 1).data;
    },
    _draw() {
        const map = this._map as L.Map,
            size = map.getSize(),
            c = this._canvas as HTMLCanvasElement,
            r = this._o.radius as number;
        L.DomUtil.setPosition(c, map.containerPointToLayerPoint([0, 0]));
        c.width = size.x;
        c.height = size.y;
        const ctx = c.getContext("2d", { willReadFrequently: true })!;
        ctx.clearRect(0, 0, size.x, size.y);
        for (const [lat, lon, w] of this._points as Array<[number, number, number]>) {
            const p = map.latLngToContainerPoint([lat, lon]);
            if (p.x < -r || p.y < -r || p.x > size.x + r || p.y > size.y + r) continue;
            const g = ctx.createRadialGradient(p.x, p.y, 0, p.x, p.y, r);
            g.addColorStop(0, `rgba(0,0,0,${0.12 + 0.6 * w})`);
            g.addColorStop(1, "rgba(0,0,0,0)");
            ctx.fillStyle = g;
            ctx.fillRect(p.x - r, p.y - r, r * 2, r * 2);
        }
        const img = ctx.getImageData(0, 0, size.x, size.y),
            px = img.data,
            pal = (this._pal ??= this._palette());
        for (let i = 3; i < px.length; i += 4) {
            const a = px[i]!;
            if (!a) continue;
            const j = Math.min(255, a * 2) * 4;
            px[i - 3] = pal[j]!;
            px[i - 2] = pal[j + 1]!;
            px[i - 1] = pal[j + 2]!;
            px[i] = Math.min(255, a * 2.2) * this._o.opacity;
        }
        ctx.putImageData(img, 0, 0);
    },
});

const hex = (h: string) => [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16));
const mix = (a: string, b: string, t: number) =>
    "#" +
    hex(a)
        .map((v, i) =>
            Math.round(v + (hex(b)[i] - v) * t)
                .toString(16)
                .padStart(2, "0"),
        )
        .join("");
/** Colour at t (0..1) along a ramp, interpolated between steps. */
export const rampAt = (ramp: Array<string>, t: number) => {
    const x = Math.min(1, Math.max(0, t)) * (ramp.length - 1),
        i = Math.min(ramp.length - 2, Math.floor(x));
    return mix(ramp[i], ramp[i + 1], x - i);
};
const themedRamp = (id: string, dark: boolean) => {
    const ramp = MAP_RAMPS[id] ?? MAP_RAMPS.blue;
    // dark: start one step in (the palest step glares on a dark map) and end on the palest
    return dark ? [...ramp].reverse().slice(0, 4).concat(ramp[0]).slice(-5) : ramp;
};
/** Losses orange, gains blue, zero a quiet grey: colour-blind safe, the way Tableau shows a signed measure. */
const DIVERGING = {
    light: { neg: ["#c2410c", "#f59e5b", "#e6e7eb"], pos: ["#e6e7eb", "#7fb0e8", "#1d4fa8"] },
    dark: { neg: ["#f97316", "#b45a22", "#4a505c"], pos: ["#4a505c", "#3b6fb8", "#8cc0ff"] },
};
/** The measure crosses zero: where zero falls on its 0..1 scale (else undefined). */
export const zeroAt = (m?: { min: number; max: number }) =>
    m && m.min < 0 && m.max > 0 ? -m.min / (m.max - m.min) : undefined;
/** A colour for a 0..1 value: diverging around zero when the measure is signed, else along the ramp. */
/** lowerBetter: for a delay or a cost, below zero is good, so the poles swap (blue below, orange above). */
export const paintFor = (
    m: { min: number; max: number } | undefined,
    ramp: Array<string>,
    dark: boolean,
    lowerBetter = false,
) => {
    const z = zeroAt(m);
    if (z == undefined) return (t: number) => rampAt(ramp, t);
    const base = dark ? DIVERGING.dark : DIVERGING.light,
        d = lowerBetter ? { neg: [...base.pos].reverse(), pos: [...base.neg].reverse() } : base;
    return (t: number) => (t < z ? rampAt(d.neg, z > 0 ? t / z : 1) : rampAt(d.pos, z < 1 ? (t - z) / (1 - z) : 0));
};

/** A point's 0..1 value for a measure; older views carry only the size scale (0.8..2.4 of the first measure). */
const valueOf = (point: Point | { m?: Array<number | null>; scale?: number }, index: number) => {
    const v = (point as any).m?.[index];
    if (typeof v == "number") return v;
    if (index == 0 && typeof point.scale == "number") return (point.scale - 0.8) / 1.6;
    return 0.5;
};
/** Outline of each shape on a 0..1 square (polygons), drawn at any size. */
const SHAPE_POINTS: Record<string, Array<[number, number]>> = {
    square: [
        [0.1, 0.1],
        [0.9, 0.1],
        [0.9, 0.9],
        [0.1, 0.9],
    ],
    diamond: [
        [0.5, 0.04],
        [0.96, 0.5],
        [0.5, 0.96],
        [0.04, 0.5],
    ],
    triangle: [
        [0.5, 0.06],
        [0.96, 0.9],
        [0.04, 0.9],
    ],
    triangleDown: [
        [0.04, 0.1],
        [0.96, 0.1],
        [0.5, 0.94],
    ],
    plus: [
        [0.36, 0.04],
        [0.64, 0.04],
        [0.64, 0.36],
        [0.96, 0.36],
        [0.96, 0.64],
        [0.64, 0.64],
        [0.64, 0.96],
        [0.36, 0.96],
        [0.36, 0.64],
        [0.04, 0.64],
        [0.04, 0.36],
        [0.36, 0.36],
    ],
    cross: [
        [0.2, 0.04],
        [0.5, 0.34],
        [0.8, 0.04],
        [0.96, 0.2],
        [0.66, 0.5],
        [0.96, 0.8],
        [0.8, 0.96],
        [0.5, 0.66],
        [0.2, 0.96],
        [0.04, 0.8],
        [0.34, 0.5],
        [0.04, 0.2],
    ],
    star: Array.from({ length: 10 }, (_, i) => {
        const r = i % 2 ? 0.21 : 0.48,
            a = -Math.PI / 2 + (i * Math.PI) / 5;
        return [0.5 + r * Math.cos(a), 0.54 + r * Math.sin(a)] as [number, number];
    }),
};
/** A marker shape as SVG markup (also used for the picker buttons). */
export const shapeSvg = (shape: string, size: number, fill: string, stroke: string, opacity: number) => {
    const s = Math.max(8, Math.round(size * 2)),
        common = `fill="${fill}" fill-opacity="${opacity}" stroke="${stroke}" stroke-width="1.5" stroke-linejoin="round"`,
        points = SHAPE_POINTS[shape],
        body = points
            ? `<polygon points="${points.map(([x, y]) => `${(x * s).toFixed(1)},${(y * s).toFixed(1)}`).join(" ")}" ${common}/>`
            : shape == "pin"
              ? `<path d="M${s / 2} ${s - 1}C${s / 2} ${s - 1} 2 ${s * 0.55} 2 ${s * 0.36}a${s / 2 - 2} ${s / 2 - 2} 0 1 1 ${s - 4} 0C${s - 2} ${s * 0.55} ${s / 2} ${s - 1} ${s / 2} ${s - 1}z" ${common}/><circle cx="${s / 2}" cy="${s * 0.36}" r="${s * 0.12}" fill="${stroke}"/>`
              : `<circle cx="${s / 2}" cy="${s / 2}" r="${s / 2 - 1.5}" ${common}/>`;
    return `<svg width="${s}" height="${s}" viewBox="0 0 ${s} ${s}" xmlns="http://www.w3.org/2000/svg">${body}</svg>`;
};

/** Region outlines (Natural Earth, public/geo), loaded once per level. */
const outlines: Record<string, Promise<any>> = {};
const OUTLINE_FILES: Record<string, string> = {
    country: "countries",
    "us-state": "us-states",
    /** states and provinces of every country (Natural Earth admin-1) */
    province: "provinces",
    "us-county": "us-counties",
    "us-zip": "us-zip",
};
const loadOutlines = (level: string) =>
    (outlines[level] ??= fetch(`/geo/${OUTLINE_FILES[level] ?? "countries"}.json`)
        .then((r) => r.json())
        .catch(() => (delete outlines[level], level == "us-zip" ? {} : { type: "FeatureCollection", features: [] })));
/** Region levels a choropleth can draw (ZIP codes as points: their outlines are too detailed for a browser). */
export const REGION_LEVELS = ["auto", "country", "province", "us-state", "us-county", "us-zip"] as const;
/** One spelling for matching: "Fulton County, GA" = "FULTON, GA"; a 4-digit FIPS or ZIP regains its leading zero. */
const regionKey = (value: unknown) => {
    const s = String(value ?? "")
        .trim()
        .toUpperCase()
        .replace(/\s+(COUNTY|PARISH|BOROUGH|CENSUS AREA|MUNICIPALITY|CITY AND BOROUGH)\b/g, "")
        .replace(/\s+/g, " ");
    return /^\d{4}$/.test(s) ? "0" + s : s;
};

/** The centre of a region: the area-weighted centroid of its largest polygon (Michigan's mainland, not the lakes). */
const centroidOf = (geometry: any): [number, number] | undefined => {
    const polys: Array<Array<Array<[number, number]>>> =
        geometry?.type == "Polygon"
            ? [geometry.coordinates]
            : geometry?.type == "MultiPolygon"
              ? geometry.coordinates
              : [];
    let best: { a: number; x: number; y: number } | undefined;
    for (const poly of polys) {
        const ring = poly[0] ?? [];
        let a = 0,
            cx = 0,
            cy = 0;
        for (let i = 0; i < ring.length - 1; i++) {
            const [x0, y0] = ring[i],
                [x1, y1] = ring[i + 1],
                f = x0 * y1 - x1 * y0;
            a += f;
            cx += (x0 + x1) * f;
            cy += (y0 + y1) * f;
        }
        if (!a) continue;
        const area = Math.abs(a / 2);
        if (!best || area > best.a) best = { a: area, x: cx / (3 * a), y: cy / (3 * a) };
    }
    return best ? [best.y, best.x] : undefined;
};

/**
 * A name label on the map, as its own layer: Leaflet gives a shape or marker one tooltip, and that one shows the
 * values on hover, so a label must not take it.
 */
const nameLabel = (
    at: L.LatLngExpression,
    text: string,
    direction: L.Direction = "right",
    offset: L.PointExpression = [0, 0],
) =>
    L.tooltip({ permanent: true, direction, offset, className: "vp-map-label", interactive: false })
        .setLatLng(at)
        .setContent(text);

/** A gentle arc from a to b (quadratic curve bowed to the left of travel), as lat/lng points. */
const arc = (a: [number, number], b: [number, number], bend = 0.2): Array<[number, number]> => {
    const [y1, x1] = a,
        [y2, x2] = b,
        mx = (x1 + x2) / 2,
        my = (y1 + y2) / 2,
        cx = mx - (y2 - y1) * bend,
        cy = my + (x2 - x1) * bend;
    return Array.from({ length: 33 }, (_, i) => {
        const t = i / 32,
            u = 1 - t;
        return [u * u * y1 + 2 * u * t * cy + t * t * y2, u * u * x1 + 2 * u * t * cx + t * t * x2];
    });
};

/** The resolved style for a map, with defaults. */
export const mapStyle = (display: VPTypeBI.MapDisplay | undefined, measures: number, layer?: string) => ({
    shape: display?.shape ?? "circle",
    size: display?.size ?? 1,
    sizeBy: Math.min(display?.sizeBy ?? 0, measures - 1),
    // a path map with two measures: width follows the first (volume), colour the second (e.g. delay)
    colorBy: Math.min(display?.colorBy ?? (layer == "flows" && measures > 1 ? 1 : 0), measures - 1),
    color: display?.color ?? "blue",
    opacity: display?.opacity ?? 0.78,
    labels: !!display?.labels,
    basemap: display?.basemap ?? "auto",
    density: !!display?.density,
    washout: Math.min(0.9, Math.max(0, display?.washout ?? 0)),
    placeNames: display?.placeNames !== false,
    regionLevel: display?.regionLevel ?? "auto",
    /** path map: the N biggest routes (0 = all) */
    top: display?.top ?? 50,
});

export const MapBoard: m.ClosureComponent<MapBoard> = () => {
    let id = $U.random.id(),
        map: L.Map,
        resizeObserver: ResizeObserver,
        drawn = "",
        /** what to frame when it is not everything drawn (US states: the lower 48 when there are others) */
        focus: L.LatLngBounds | undefined,
        /** how close a fit may zoom: city level for points, closer for counties and ZIP codes */
        fitMax = 7,
        tiles: { light: L.Layer; dark: L.Layer } | undefined,
        /** drill-down: the region zoomed into, and whether the board is filtered by it */
        drilled: { label: string; value: string; filtered: boolean } | undefined,
        pickFn: MapBoard["onPick"];
    const layer = L.featureGroup(),
        markers = [] as Array<L.Layer & { getLatLng: () => L.LatLng }>,
        zoomIn = () => map.zoomIn(),
        zoomOut = () => map.zoomOut(),
        fit = () => {
            // keep points clear of the legend (bottom-left) when it is open on a wide map
            const legend = map.getContainer().parentElement?.querySelector("[data-map-legend]") as HTMLElement | null,
                wide = map.getContainer().clientWidth >= 640,
                left = legend && wide ? legend.offsetWidth + 20 : 28,
                bounds = focus ?? layer.getBounds();
            map.getContainer().parentElement?.toggleAttribute("data-map-narrow", !wide);
            bounds.isValid() &&
                map.fitBounds(bounds, {
                    paddingTopLeft: [left, 28],
                    paddingBottomRight: [40, 28],
                    maxZoom: fitMax,
                });
        },
        /** Drill into a region: frame it and filter the board by it (a second click on it goes back). */
        drill = (bounds: L.LatLngBounds, label: string, value: string) => {
            if (drilled?.value == value) return undrill();
            const filtered = pickFn?.(value) === true;
            drilled = { label, value, filtered };
            bounds.isValid() && map.fitBounds(bounds, { padding: [28, 28], maxZoom: Math.max(fitMax, 6) });
            m.redraw();
        },
        undrill = () => {
            const was = drilled;
            drilled = undefined;
            was?.filtered && pickFn?.(was.value);
            fit();
            m.redraw();
        },
        /**
         * A basemap: its tiles plus, for the grey canvases, an English label layer on top. light / muted share the
         * light canvas (muted a touch darker); dark / navy the dark one (navy tinted blue).
         */
        tileLayer = (kind: string, placeNames = true) => {
            // "none": a plain canvas (the data alone, as Tableau's "None" map)
            if (kind == "none") return L.layerGroup([]);
            const t = $V.maps.tiles,
                source =
                    kind == "terrain"
                        ? t.terrain
                        : kind == "satellite"
                          ? t.satellite
                          : kind == "ocean"
                            ? t.ocean
                            : kind == "streets"
                              ? t.streets
                              : kind == "dark" || kind == "navy" || kind == "muted-dark"
                                ? t.dark
                                : t.light,
                className = kind == "muted" || kind == "navy" || kind == "muted-dark" ? `vp-tiles-${kind}` : undefined,
                group = L.layerGroup([new L.TileLayer(source.url, { ...source.options, className })]);
            placeNames &&
                source.labels &&
                group.addLayer(
                    new L.TileLayer(source.labels, { ...source.options, className, attribution: undefined, zIndex: 2 }),
                );
            return group;
        },
        /** Basemap: auto = light grey in light mode, dark in dark mode (data first, like Databricks/Tableau). */
        setBasemap = (basemap: string, placeNames = true) => {
            tiles && (map.removeLayer(tiles.light), map.removeLayer(tiles.dark));
            // auto and muted follow the theme (muted = the quieter canvas of each); the others are fixed looks
            const light = tileLayer(basemap == "auto" ? "light" : basemap, placeNames),
                dark =
                    basemap == "auto"
                        ? tileLayer("dark", placeNames)
                        : basemap == "muted"
                          ? tileLayer("muted-dark", placeNames)
                          : light;
            tiles = { light, dark };
            ($V.storage.theme_dark ? dark : light).addTo(map);
            $V.maps.instances.set(id, { light, dark, map });
        },
        draw = (option: VPTypeData.MapView | undefined, display: VPTypeBI.MapDisplay | undefined) => {
            const dark = !!$V.storage.theme_dark,
                count = Math.max(1, option?.measures?.length ?? 1),
                style = mapStyle(display, count, option?.layer),
                key = JSON.stringify([
                    style,
                    display?.layer,
                    display?.better,
                    dark,
                    option?.layer,
                    option?.static?.length,
                    option?.static?.[0]?.id,
                    option?.flows?.[0]?.id,
                    option?.regions?.[0]?.id,
                    option?.flows?.length,
                    option?.regions?.length,
                ]);
            if (key == drawn) return;
            const before = drawn ? JSON.parse(drawn)[0] : null,
                basemapChanged = !before || before.basemap != style.basemap || before.placeNames != style.placeNames;
            drawn = key;
            // the board filter was cleared elsewhere (filter bar): the drill is over
            drilled?.filtered && (option?.regions?.length ?? 0) > 1 && (drilled = undefined);
            basemapChanged && setBasemap(style.basemap, style.placeNames);
            // washout: the background fades, the data keeps full strength
            const tilePane = map.getPane("tilePane");
            tilePane && (tilePane.style.opacity = String(1 - style.washout));
            layer.clearLayers();
            markers.length = 0;
            focus = undefined;
            fitMax = 7;
            const ramp = themedRamp(style.color, dark),
                paint = paintFor(option?.measures?.[style.colorBy], ramp, dark, display?.better == "lower"),
                single = style.colorBy < 0 ? (style.color.startsWith("#") ? style.color : ramp[3]) : "",
                stroke = dark ? "rgba(15,18,24,0.85)" : "#ffffff",
                points = [...(option?.static ?? [])].sort(
                    // big markers first so small ones stay on top and clickable
                    (a, b) => (style.sizeBy < 0 ? 0 : valueOf(b, style.sizeBy) - valueOf(a, style.sizeBy)),
                ),
                labelled = new Set(
                    style.labels
                        ? [...points]
                              .sort(
                                  (a, b) =>
                                      valueOf(b, Math.max(0, style.sizeBy)) - valueOf(a, Math.max(0, style.sizeBy)),
                              )
                              .slice(0, 15)
                              .map((p) => p.id)
                        : [],
                );
            // ---- choropleth: shade each region by its value (outlines load once) ----
            if (option?.layer == "regions") {
                const level = style.regionLevel != "auto" ? style.regionLevel : (option.regionLevel ?? "country"),
                    byKey = new Map<string, NonNullable<VPTypeData.MapView["regions"]>[number]>(),
                    // countries also match by ISO-3 code (CZE, USA) and common names ("Czech Republic", "UK")
                    lookup = (p: any) =>
                        byKey.get(regionKey(p.code)) ??
                        byKey.get(regionKey(p.name)) ??
                        byKey.get(regionKey(p.short)) ??
                        (p.iso3 && byKey.get(regionKey(p.iso3))) ??
                        (p.alt as Array<string> | undefined)?.map((a) => byKey.get(regionKey(a))).find(Boolean);
                // world provinces: a short code means different places in different countries (WA = Washington and
                // Western Australia), so only countries where many of the values land count
                let chosen: Map<string, string> | undefined;
                const fkey = (p: any) => `${p.country}|${p.code}`,
                    find = (p: any) => {
                        const r = lookup(p);
                        return r && chosen && chosen.get(r.id) != fkey(p) ? undefined : r;
                    };
                option.regions?.forEach((r) => {
                    r.code && byKey.set(regionKey(r.code), r);
                    r.name && byKey.set(regionKey(r.name), r);
                });
                const ranked = [...(option.regions ?? [])]
                    .sort((a, b) => valueOf(b, Math.max(0, style.colorBy)) - valueOf(a, Math.max(0, style.colorBy)))
                    .slice(0, 15)
                    .map((r) => r.id);
                fitMax = level == "us-zip" ? 11 : level == "us-county" ? 9 : level == "province" ? 8 : 7;
                loadOutlines(level).then((geo) => {
                    if (drawn != key) return;
                    if (level == "province") {
                        // each value lands in exactly one region: the one in the country most of the values land in
                        // a country's weight is how many distinct values land in it (not how many outlines match:
                        // eleven Manchester boroughs share the postal code "MN")
                        const values: Record<string, Set<string>> = {},
                            candidates = new Map<string, Array<any>>();
                        for (const f of geo.features ?? []) {
                            const p = f.properties ?? {},
                                r = lookup(p);
                            if (!r) continue;
                            (values[p.country] ??= new Set()).add(r.id);
                            candidates.set(r.id, [...(candidates.get(r.id) ?? []), p]);
                        }
                        // greedy cover: the country explaining most of the values not yet placed takes them, until all
                        // are placed (Canada takes AB/MB/NS, then the US takes CA/MN/NY rather than British boroughs)
                        const rank = new Map<string, number>(),
                            left = new Set(candidates.keys());
                        while (left.size) {
                            let best = "",
                                gain = 0;
                            for (const [c, v] of Object.entries(values)) {
                                if (rank.has(c)) continue;
                                const g = [...v].filter((id) => left.has(id)).length;
                                if (g > gain || (g == gain && g > 0 && v.size > (values[best]?.size ?? 0)))
                                    ((best = c), (gain = g));
                            }
                            if (!best) break;
                            rank.set(best, rank.size);
                            values[best].forEach((id) => left.delete(id));
                        }
                        const order = (c: string) => rank.get(c) ?? Infinity;
                        chosen = new Map(
                            [...candidates].map(([id, ps]) => [
                                id,
                                fkey([...ps].sort((a, b) => order(a.country) - order(b.country))[0]),
                            ]),
                        );
                        // draw only the countries the data is in (not every province on earth)
                        const kept = new Set([...chosen.values()].map((k) => k.split("|")[0]));
                        geo = {
                            ...geo,
                            features: (geo.features ?? []).filter((f: any) => kept.has(f.properties?.country)),
                        };
                    }
                    // a point map from a place name (geographic role): a bubble at each state / country / county centre
                    if (display?.layer == "points" && level != "us-zip") {
                        const dots = L.featureGroup();
                        for (const feature of geo.features ?? []) {
                            const r = find(feature.properties ?? {}),
                                at = r && centroidOf(feature.geometry);
                            if (!r || !at) continue;
                            const radius =
                                    (style.sizeBy < 0 ? 7 : 4 + 16 * Math.sqrt(Math.max(0, valueOf(r, style.sizeBy)))) *
                                    style.size,
                                dot = L.circleMarker(at, {
                                    radius,
                                    fillColor: single || paint(valueOf(r, style.colorBy)),
                                    fillOpacity: style.opacity,
                                    color: stroke,
                                    weight: 1.5,
                                }),
                                name = feature.properties?.name ?? r.name,
                                tooltip = `<span>${name}<br>${r.note || ""}</span>`;
                            dot.bindTooltip(tooltip);
                            style.labels &&
                                ranked.includes(r.id) &&
                                layer.addLayer(nameLabel(at, String(name), "right", [radius, 0]));
                            dot.on("click", () =>
                                drill(
                                    L.geoJSON(feature).getBounds(),
                                    String(name ?? ""),
                                    String(r.code ?? r.name ?? ""),
                                ),
                            );
                            dots.addLayer(dot);
                        }
                        dots.addTo(layer);
                        focus = dots.getLayers().length ? dots.getBounds() : undefined;
                        markers.push(...(dots.getLayers() as any));
                        fit();
                        return;
                    }
                    // ZIP codes: a shaded point at each ZIP's centre
                    if (level == "us-zip") {
                        const dots = L.featureGroup();
                        option.regions?.forEach((r) => {
                            const at = geo[regionKey(r.code ?? r.name).padStart(5, "0")];
                            if (!at) return;
                            const dot = L.circleMarker(at, {
                                radius: 5 * style.size,
                                fillColor: single || paint(valueOf(r, style.colorBy)),
                                fillOpacity: style.opacity,
                                color: stroke,
                                weight: 1,
                            });
                            const tooltip = `<span>ZIP ${r.code ?? r.name}<br>${r.note || ""}</span>`;
                            dot.bindTooltip(tooltip);
                            style.labels &&
                                ranked.includes(r.id) &&
                                layer.addLayer(nameLabel(at, String(r.code ?? r.name), "right", [5, 0]));
                            dot.on("click", () =>
                                drill(
                                    L.latLngBounds([at, at]).pad(0.02),
                                    `ZIP ${r.code ?? r.name}`,
                                    String(r.code ?? r.name ?? ""),
                                ),
                            );
                            dots.addLayer(dot);
                        });
                        dots.addTo(layer);
                        focus = dots.getLayers().length ? dots.getBounds() : undefined;
                        markers.push(...(dots.getLayers() as any));
                        fit();
                        return;
                    }
                    const shown = L.featureGroup(),
                        lower48 = L.featureGroup();
                    L.geoJSON(geo, {
                        style: (feature) => {
                            const p = feature?.properties ?? {},
                                hit = find(p);
                            return hit
                                ? {
                                      fillColor: single || paint(valueOf(hit, style.colorBy)),
                                      fillOpacity: style.opacity,
                                      color: stroke,
                                      weight: 1,
                                  }
                                : {
                                      // no data: a quiet outline, never a colour from the scale
                                      fillColor: dark ? "#2a2f38" : "#e5e7eb",
                                      fillOpacity: 0.35,
                                      color: dark ? "rgba(255,255,255,0.12)" : "rgba(0,0,0,0.12)",
                                      weight: 0.6,
                                  };
                        },
                        onEachFeature: (feature, shape) => {
                            const p = feature.properties ?? {},
                                hit = find(p);
                            if (!hit) return;
                            const tooltip = `<span>${p.name ?? hit.name}<br>${hit.note || ""}</span>`;
                            // the value on hover, always; the name label (top regions) sits at the region's centre
                            shape.bindTooltip(tooltip, { sticky: true });
                            const centre =
                                style.labels && ranked.includes(hit.id) ? centroidOf(feature.geometry) : undefined;
                            centre && layer.addLayer(nameLabel(centre, String(p.name ?? hit.name ?? ""), "center"));
                            const label = String(p.name ?? hit.name ?? ""),
                                value = String(hit.code ?? hit.name ?? "");
                            shape.on("click", () => drill((shape as L.Polygon).getBounds(), label, value));
                            shown.addLayer(shape);
                            String(p.code).toUpperCase() != "AK" &&
                                String(p.code).toUpperCase() != "HI" &&
                                lower48.addLayer(shape);
                        },
                    }).addTo(layer);
                    focus =
                        level == "us-state" && lower48.getLayers().length
                            ? lower48.getBounds()
                            : shown.getLayers().length
                              ? shown.getBounds()
                              : undefined;
                    markers.push(...(shown.getLayers() as any));
                    fit();
                });
                return;
            }
            // ---- geo graph: a curved line per from -> to pair, width and colour from the measures ----
            const drawnFlows = [...(option?.flows ?? [])]
                // the biggest routes first; only the top N (a hairball of hundreds of lines hides the story)
                .sort((a, b) => valueOf(b, Math.max(0, style.sizeBy)) - valueOf(a, Math.max(0, style.sizeBy)))
                .slice(0, style.top > 0 ? style.top : undefined);
            const ends = new Set(
                drawnFlows.flatMap((f) =>
                    String(f.name ?? "")
                        .split("→")
                        .map((x) => x.trim()),
                ),
            );
            // airports seen at their own longitude, and those only reached across the date line (drawn on the
            // world copy next to the route's origin, so the far-side dot would sit alone and widen the view)
            const atHome = new Set<string>(),
                wrapped = new Set<string>(),
                endName = (flow: any, i: number) =>
                    String(flow.name ?? "")
                        .split("→")
                        [i]?.trim() ?? "";
            if (option?.layer == "flows") {
                drawnFlows.forEach((flow) => {
                    const fLon = flow.from[1],
                        tLon0 = flow.to[1],
                        tLon = tLon0 + 360 * Math.round((fLon - tLon0) / 360);
                    atHome.add(endName(flow, 0));
                    (tLon != tLon0 ? wrapped : atHome).add(endName(flow, 1));
                });
                drawnFlows
                    // wide lines underneath so thin ones stay visible and hoverable
                    .forEach((flow) => {
                        // the short way round: unwrap the destination's longitude across the date line
                        const [fLat, fLon] = flow.from,
                            [tLat, tLon0] = flow.to,
                            tLon = tLon0 + 360 * Math.round((fLon - tLon0) / 360),
                            t = style.sizeBy < 0 ? 0.35 : Math.max(0, valueOf(flow, style.sizeBy)),
                            line = L.polyline(arc([fLat, fLon], [tLat, tLon]) as any, {
                                color: single || paint(valueOf(flow, style.colorBy)),
                                weight: (1.2 + 6 * Math.sqrt(t)) * style.size,
                                // small routes recede, big ones stand out
                                opacity: Math.min(1, style.opacity * (0.45 + 0.6 * t)),
                                lineCap: "round",
                            });
                        line.bindTooltip(`<span>${flow.name}<br>${flow.note || ""}</span>`, { sticky: true });
                        line.on("mouseover", () => line.setStyle({ opacity: 1 }).bringToFront());
                        line.on("mouseout", () =>
                            line.setStyle({ opacity: Math.min(1, style.opacity * (0.45 + 0.6 * t)) }),
                        );
                        layer.addLayer(line);
                        // the end lands on the next world copy: put its dot there too
                        tLon != tLon0 &&
                            layer.addLayer(
                                L.circleMarker([tLat, tLon], {
                                    radius: 3.5,
                                    fillColor: dark ? "#e5e7eb" : "#334155",
                                    fillOpacity: 1,
                                    color: stroke,
                                    weight: 1,
                                }).bindTooltip(
                                    String(flow.name ?? "")
                                        .split("→")
                                        .pop()
                                        ?.trim() ?? "",
                                    {
                                        permanent: style.labels,
                                        direction: "right",
                                        offset: [4, 0],
                                        className: style.labels ? "vp-map-label" : "",
                                    },
                                ),
                            );
                    });
            }
            // density: the points as a heat surface (weight = the size measure), framed on the data
            if (style.density && option?.layer != "flows") {
                const located = points.filter((p: any) => Array.isArray(p.latlon) && !p.endpoint);
                if (located.length) {
                    const weights = located.map((p) =>
                        style.sizeBy < 0 ? 0.5 : Math.max(0, valueOf(p, style.sizeBy)),
                    );
                    const top = Math.max(...weights) || 1;
                    layer.addLayer(
                        new HeatLayer(
                            located.map((p: any, i) => [p.latlon[0], p.latlon[1], weights[i]! / top]),
                            { radius: 22 * style.size, ramp, opacity: Math.min(1, style.opacity + 0.15) },
                        ),
                    );
                    focus = L.latLngBounds(located.map((p: any) => p.latlon));
                    fit();
                    return;
                }
            }
            points.forEach((point) => {
                const { name, latlon, note, extra } = point;
                // flow endpoints: small neutral dots (the lines carry the values)
                if ((point as any).endpoint) {
                    if (!ends.has(String(name ?? "").trim())) return;
                    if (wrapped.has(String(name ?? "").trim()) && !atHome.has(String(name ?? "").trim())) return;
                    const dot = L.circleMarker(latlon as any as L.LatLngExpression, {
                        radius: 3.5,
                        fillColor: dark ? "#e5e7eb" : "#334155",
                        fillOpacity: 1,
                        color: stroke,
                        weight: 1,
                    });
                    dot.bindTooltip(String(name ?? ""));
                    style.labels && layer.addLayer(nameLabel(latlon as any, String(name ?? ""), "right", [4, 0]));
                    layer.addLayer(dot);
                    markers.push(dot as any);
                    return;
                }
                const // area follows the value (radius on the square root), 4..18px before the size multiplier
                    radius =
                        (style.sizeBy < 0 ? 7 : 4 + 14 * Math.sqrt(Math.max(0, valueOf(point, style.sizeBy)))) *
                        style.size,
                    fill = single || paint(valueOf(point, style.colorBy)),
                    tooltip = `<span>${name}<br>${note || ""}${extra?.map((content) => "<br>" + content) || ""}</span>`,
                    marker =
                        style.shape == "circle"
                            ? L.circleMarker(latlon as any as L.LatLngExpression, {
                                  fillColor: fill,
                                  fillOpacity: style.opacity,
                                  color: stroke,
                                  weight: 1.5,
                                  radius,
                              })
                            : L.marker(latlon as any as L.LatLngExpression, {
                                  icon: L.divIcon({
                                      className: "vp-map-shape",
                                      html: shapeSvg(style.shape, radius, fill, stroke, style.opacity),
                                      iconSize: [radius * 2, radius * 2],
                                      iconAnchor: style.shape == "pin" ? [radius, radius * 2] : [radius, radius],
                                  }),
                              });
                // the details on hover, always; a name label beside the biggest ones
                marker.bindTooltip(tooltip);
                labelled.has(point.id) &&
                    layer.addLayer(nameLabel(latlon as any, String(name ?? ""), "right", [radius, 0]));
                layer.addLayer(marker);
                markers.push(marker as any);
            });
        };
    return {
        onremove: () => {
            map.remove();
            $V.maps.instances.delete(id);
            resizeObserver?.disconnect();
        },
        onupdate: ({ attrs: { option, display, onPick } }) => {
            pickFn = onPick;
            if (!map) return;
            const before = markers.length;
            draw(option, display);
            // a new result (filters, refresh) re-frames; a style change keeps the view
            before != markers.length && fit();
        },
        view: ({ attrs: { option, display, onMount, onPick, className = "" } }) => {
            pickFn = onPick;
            option && ((option as any).backgroundColor = "transparent");
            const count = Math.max(1, option?.measures?.length ?? 1),
                style = mapStyle(display, count, option?.layer),
                dark = !!$V.storage.theme_dark,
                colorMeasure = style.colorBy >= 0 ? option?.measures?.[style.colorBy] : undefined,
                sizeMeasure = style.sizeBy >= 0 ? option?.measures?.[style.sizeBy] : undefined,
                ramp = themedRamp(style.color, dark),
                legendPaint = paintFor(colorMeasure, ramp, dark, display?.better == "lower"),
                zero = zeroAt(colorMeasure),
                hasData = !!(option?.static?.length || option?.flows?.length || option?.regions?.length),
                isFlows = option?.layer == "flows",
                isRegions = option?.layer == "regions";
            return (
                <div class={`MapBoard ${className}`.trim()}>
                    <div
                        data-map-canvas
                        oncreate={({ dom }) => {
                            map = new L.Map(dom as HTMLElement, {
                                preferCanvas: true,
                                center: $V.maps.center,
                                zoom: $V.maps.zoom,
                                zoomControl: false,
                                attributionControl: true,
                                // stay on the world tiles (no grey band above/below when zoomed out)
                                minZoom: 1,
                                // wide enough for a flow that crosses the date line onto the next world copy
                                maxBounds: [
                                    [-85, -400],
                                    [85, 400],
                                ],
                                maxBoundsViscosity: 1,
                                worldCopyJump: true,
                            });
                            map.attributionControl?.setPrefix(false);
                            layer.addTo(map);
                            draw(option, display);
                            fit();
                            resizeObserver = new ResizeObserver(async () => {
                                map.invalidateSize();
                                await $U.dom.waitForAnimation(dom.querySelector(".leaflet-zoom-animated"));
                                await $U.dom.nextFrame();
                                fit();
                            });
                            resizeObserver.observe(dom);
                            onMount?.(map);
                        }}
                    ></div>
                    {/** Drill-down: where we are, and the way back */}
                    {drilled && (
                        <div data-map-drill>
                            <button type="button" onclick={undrill}>
                                <i class="vp:i-[tabler--world]" />
                                {$L.l1322}
                            </button>
                            <i class={$A.icons.ui.chevronRight} />
                            <b>{drilled.label}</b>
                            <button type="button" aria-label={$L.l1322} onclick={undrill}>
                                <i class="vp:i-[tabler--x]" />
                            </button>
                        </div>
                    )}
                    {/** Empty: the query ran but found nothing to place */}
                    {option && !hasData && (
                        <div data-map-empty>
                            <i class="vp:i-[tabler--map-2]" />
                            <span>{$L.l1222}</span>
                        </div>
                    )}
                    {/** Legend: what colour and size mean */}
                    {hasData && (colorMeasure || (!isRegions && sizeMeasure)) && (
                        <div data-map-legend tabindex="0">
                            {colorMeasure && (
                                <div>
                                    <b>{colorMeasure.name}</b>
                                    <span data-map-ramp-wrap>
                                        <span
                                            data-map-ramp
                                            style={`background:linear-gradient(90deg,${Array.from({ length: 21 }, (_, k) => `${legendPaint(k / 20)} ${k * 5}%`).join(",")})`}
                                        />
                                        {zero != undefined && (
                                            <i data-map-zero style={`left:${zero * 100}%`}>
                                                0
                                            </i>
                                        )}
                                    </span>
                                    <small>
                                        <span>{colorMeasure.minLabel}</span>
                                        <span>{colorMeasure.maxLabel}</span>
                                    </small>
                                </div>
                            )}
                            {!isRegions && sizeMeasure && sizeMeasure != colorMeasure && (
                                <div>
                                    <b>
                                        {isFlows ? $L.l1233 : $L.l244}: {sizeMeasure.name}
                                    </b>
                                    <small>
                                        <span>{sizeMeasure.minLabel}</span>
                                        <span>{sizeMeasure.maxLabel}</span>
                                    </small>
                                </div>
                            )}
                            {!isRegions && sizeMeasure && sizeMeasure == colorMeasure && (
                                <small>{isFlows ? $L.l1234 : $L.l1203}</small>
                            )}
                            {isFlows && style.top > 0 && (option?.flows?.length ?? 0) > style.top && (
                                <small>
                                    {style.top} / {option?.flows?.length} {$L.l1246}
                                </small>
                            )}
                        </div>
                    )}
                    {/** Controls */}
                    <div data-map-controls class="vp:join vp:join-vertical">
                        {/** Zoom In */}
                        {m(FloatingPopper, {
                            options: { mode: "tooltip", placement: "left" },
                            anchor: (
                                <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm" onclick={zoomIn}>
                                    <i class={$A.icons.ui.zoomIn} />
                                </button>
                            ),
                            content: <p>{$L.l239}</p>,
                        })}
                        {/** Zoom Out */}
                        {m(FloatingPopper, {
                            options: { mode: "tooltip", placement: "left" },
                            anchor: (
                                <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm" onclick={zoomOut}>
                                    <i class={$A.icons.ui.zoomOut} />
                                </button>
                            ),
                            content: <p>{$L.l240}</p>,
                        })}
                        {/** Zoom Reset */}
                        {m(FloatingPopper, {
                            options: { mode: "tooltip", placement: "left" },
                            anchor: (
                                <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm" onclick={fit}>
                                    <i class={$A.icons.ui.zoomReset} />
                                </button>
                            ),
                            content: <p>{$L.l241}</p>,
                        })}
                    </div>
                </div>
            );
        },
    };
};
