import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { MAP_RAMPS, rampAt } from "@elements/MapBoard";

/**
 * Aircraft seat maps, drawn top-down (nose on the left) from each type's cabin layout, every seat shaded by its
 * cabin's value. Layouts follow Delta Air Lines' published seat maps for the type (cabin order, seats across with
 * the aisles, seat letters, row ranges); row counts are rounded to whole rows, so a cabin can differ from the
 * airline's exact count by a seat or two. Values come per aircraft type and fare class: each fare sells in one cabin.
 */

type CabinId = "d1" | "first" | "ps" | "cplus" | "main";
type Cabin = { id: CabinId; rows: [number, number]; seats: string };
type Layout = { name: string; wide: boolean; cabins: Array<Cabin>; note?: string };

const CABIN_NAMES: Record<CabinId, string> = {
    d1: "Delta One",
    first: "First Class",
    ps: "Premium Select",
    cplus: "Comfort+",
    main: "Main Cabin",
};
/** Relative seat pitch: premium cabins are drawn roomier, as on the aircraft. */
const PITCH: Record<CabinId, number> = { d1: 1.9, first: 1.45, ps: 1.3, cplus: 1.08, main: 1 };

const narrow = (
    first: [number, number],
    cplus: [number, number],
    main: [number, number],
    f = "AB-CD",
): Array<Cabin> => [
    { id: "first", rows: first, seats: f },
    { id: "cplus", rows: cplus, seats: "ABC-DEF" },
    { id: "main", rows: main, seats: "ABC-DEF" },
];

/** Cabin layouts per aircraft type (Delta configurations; "-" is an aisle). */
export const SEAT_LAYOUTS: Array<{ match: RegExp; layout: Layout }> = [
    {
        match: /a220-?100|a221|cs100/i,
        layout: {
            name: "Airbus A220-100",
            wide: false,
            cabins: [
                { id: "first", rows: [1, 3], seats: "AC-DF" },
                { id: "cplus", rows: [10, 12], seats: "AC-DEF" },
                { id: "main", rows: [14, 30], seats: "AC-DEF" },
            ],
        },
    },
    {
        match: /a220-?300|a223|cs300/i,
        layout: {
            name: "Airbus A220-300",
            wide: false,
            cabins: [
                { id: "first", rows: [1, 3], seats: "AC-DF" },
                { id: "cplus", rows: [10, 15], seats: "AC-DEF" },
                { id: "main", rows: [16, 33], seats: "AC-DEF" },
            ],
        },
    },
    {
        match: /a321\s*neo|a21n/i,
        layout: { name: "Airbus A321neo", wide: false, cabins: narrow([1, 5], [10, 16], [17, 38]) },
    },
    { match: /a321/i, layout: { name: "Airbus A321-200", wide: false, cabins: narrow([1, 5], [10, 14], [15, 38]) } },
    { match: /a320/i, layout: { name: "Airbus A320", wide: false, cabins: narrow([1, 4], [10, 12], [13, 30]) } },
    { match: /a319/i, layout: { name: "Airbus A319", wide: false, cabins: narrow([1, 3], [10, 12], [13, 26]) } },
    {
        match: /737-?900|739/i,
        layout: { name: "Boeing 737-900ER", wide: false, cabins: narrow([1, 5], [10, 13], [14, 35]) },
    },
    {
        match: /737-?800|738/i,
        layout: { name: "Boeing 737-800", wide: false, cabins: narrow([1, 4], [10, 15], [16, 33]) },
    },
    {
        match: /757-?300|753/i,
        layout: { name: "Boeing 757-300", wide: false, cabins: narrow([1, 6], [10, 15], [16, 44]) },
    },
    { match: /757/i, layout: { name: "Boeing 757-200", wide: false, cabins: narrow([1, 5], [10, 14], [15, 39]) } },
    {
        match: /767-?400|764/i,
        layout: {
            name: "Boeing 767-400ER",
            wide: true,
            cabins: [
                { id: "d1", rows: [1, 10], seats: "A-DG-K" },
                { id: "ps", rows: [20, 23], seats: "AC-E-HK" },
                { id: "cplus", rows: [30, 33], seats: "AC-DEF-HK" },
                { id: "main", rows: [34, 55], seats: "AC-DEF-HK" },
            ],
        },
    },
    {
        match: /767/i,
        layout: {
            name: "Boeing 767-300ER",
            wide: true,
            cabins: [
                { id: "d1", rows: [1, 9], seats: "A-DG-K" },
                { id: "ps", rows: [20, 23], seats: "AC-E-HK" },
                { id: "cplus", rows: [30, 33], seats: "AC-DEF-HK" },
                { id: "main", rows: [34, 52], seats: "AC-DEF-HK" },
            ],
        },
    },
    {
        match: /a330-?900|a339/i,
        layout: {
            name: "Airbus A330-900neo",
            wide: true,
            cabins: [
                { id: "d1", rows: [1, 7], seats: "A-DG-K" },
                { id: "ps", rows: [20, 23], seats: "AC-DEF-HK" },
                { id: "cplus", rows: [30, 36], seats: "AC-DEFG-HK" },
                { id: "main", rows: [37, 57], seats: "AC-DEFG-HK" },
            ],
        },
    },
    {
        match: /a330-?300|a333/i,
        layout: {
            name: "Airbus A330-300",
            wide: true,
            cabins: [
                { id: "d1", rows: [1, 9], seats: "A-DG-K" },
                { id: "ps", rows: [20, 22], seats: "AC-DEF-HK" },
                { id: "cplus", rows: [30, 32], seats: "AC-DEFG-HK" },
                { id: "main", rows: [33, 58], seats: "AC-DEFG-HK" },
            ],
        },
    },
    {
        match: /a330/i,
        layout: {
            name: "Airbus A330-200",
            wide: true,
            cabins: [
                { id: "d1", rows: [1, 9], seats: "A-DG-K" },
                { id: "ps", rows: [20, 22], seats: "AC-DEF-HK" },
                { id: "cplus", rows: [30, 33], seats: "AC-DEFG-HK" },
                { id: "main", rows: [34, 50], seats: "AC-DEFG-HK" },
            ],
        },
    },
    {
        match: /a350|a359/i,
        layout: {
            name: "Airbus A350-900",
            wide: true,
            cabins: [
                { id: "d1", rows: [1, 8], seats: "A-DG-K" },
                { id: "ps", rows: [20, 25], seats: "AC-DEFG-HK" },
                { id: "cplus", rows: [30, 33], seats: "ABC-DEF-GHJ" },
                { id: "main", rows: [34, 54], seats: "ABC-DEF-GHJ" },
            ],
        },
    },
    {
        match: /777|77l|77w|772/i,
        layout: {
            name: "Boeing 777-200",
            wide: true,
            cabins: [
                { id: "d1", rows: [1, 7], seats: "A-DG-K" },
                { id: "ps", rows: [20, 25], seats: "AC-DEFG-HK" },
                { id: "cplus", rows: [30, 32], seats: "ABC-DEF-GHJ" },
                { id: "main", rows: [33, 53], seats: "ABC-DEF-GHJ" },
            ],
        },
    },
];

/** A type that isn't in the catalogue: a generic single-aisle layout, flagged as such. */
const GENERIC: Layout = {
    name: "Generic single-aisle",
    wide: false,
    cabins: narrow([1, 4], [10, 13], [14, 33]),
    note: "generic",
};

export const layoutFor = (type: string) => SEAT_LAYOUTS.find(({ match }) => match.test(type))?.layout ?? GENERIC;

const seatCount = (cabin: Cabin) => (cabin.rows[1] - cabin.rows[0] + 1) * cabin.seats.replace(/-/g, "").length;

/** The cabin a fare is sold in, on this layout. */
export const cabinOf = (fare: string, layout: Layout): CabinId => {
    const has = (id: CabinId) => layout.cabins.some((c) => c.id == id),
        f = fare.toLowerCase();
    if (/delta.?one|business|suite/.test(f)) return has("d1") ? "d1" : "first";
    if (/first/.test(f)) return has("first") ? "first" : "d1";
    if (/premium/.test(f)) return has("ps") ? "ps" : "cplus";
    if (/comfort|plus|extra|preferred/.test(f)) return has("cplus") ? "cplus" : "main";
    return "main";
};

type SeatOption = {
    aircraft?: Array<{ type: string; fares: Array<{ fare: string; values: Array<number | null> }> }>;
    measures?: Array<{ name: string; format?: string; additive?: boolean }>;
};

const formatValue = (v: number | undefined, format?: string) => {
    if (v == undefined || Number.isNaN(v)) return "–";
    const compact = (n: number) =>
        new Intl.NumberFormat("en-US", {
            notation: Math.abs(n) >= 10000 ? "compact" : "standard",
            maximumFractionDigits: 1,
        }).format(n);
    if (format == "percent") return `${(v * 100).toFixed(1)}%`;
    if (format == "percent100") return `${v.toFixed(1)}%`;
    if (format == "currency")
        return `$${new Intl.NumberFormat("en-US", { notation: Math.abs(v) >= 10000 ? "compact" : "standard", maximumFractionDigits: Math.abs(v) >= 10000 ? 1 : 0 }).format(v)}`;
    return compact(v);
};

interface SeatMap {
    option: SeatOption;
    display?: VPTypeBI.SeatDisplay;
    /** the reader changed the aircraft / measure / per-seat: keep it on the widget */
    onChange?: (display: VPTypeBI.SeatDisplay) => void;
}

export const SeatMap: m.ClosureComponent<SeatMap> = () => {
    let hover: { seat: string; cabin: string; value: string } | undefined;
    return {
        view: ({ attrs: { option, display = {}, onChange } }) => {
            const aircraft = [...(option?.aircraft ?? [])].sort((a, b) => a.type.localeCompare(b.type)),
                measures = option?.measures ?? [],
                set = (patch: Partial<VPTypeBI.SeatDisplay>) => {
                    Object.assign(display, patch);
                    onChange?.({ ...display });
                };
            if (!aircraft.length)
                return (
                    <div class="SeatMap" data-seat-empty>
                        <i class="vp:i-[tabler--plane]" />
                        <span>{$L.l1235}</span>
                    </div>
                );
            const current = aircraft.find((a) => a.type == display.aircraft) ?? aircraft[0],
                layout = layoutFor(current.type),
                mi = Math.min(Math.max(0, display.measure ?? 0), Math.max(0, measures.length - 1)),
                measure = measures[mi],
                additive = measure?.additive !== false,
                perSeat = additive && display.perSeat !== false,
                dark = !!$V.storage.theme_dark,
                ramp = (() => {
                    const r = MAP_RAMPS[display.color ?? "blue"] ?? MAP_RAMPS.blue;
                    return dark ? [...r].reverse() : r;
                })(),
                // each cabin's value: the fares it sells, summed (additive) or averaged
                cabins = layout.cabins.map((cabin) => {
                    const fares = current.fares.filter((f) => cabinOf(f.fare, layout) == cabin.id),
                        vals = fares.map((f) => f.values?.[mi]).filter((v): v is number => typeof v == "number"),
                        total = vals.length
                            ? additive
                                ? vals.reduce((a, b) => a + b, 0)
                                : vals.reduce((a, b) => a + b, 0) / vals.length
                            : undefined,
                        count = seatCount(cabin),
                        value = total == undefined ? undefined : perSeat ? total / count : total;
                    return { ...cabin, fares: fares.map((f) => f.fare.replace(/_/g, " ")), count, total, value };
                }),
                known = cabins.map((c) => c.value).filter((v): v is number => v != undefined),
                lo = Math.min(...known),
                hi = Math.max(...known),
                tOf = (v?: number) => (v == undefined ? undefined : hi > lo ? (v - lo) / (hi - lo) : 0.6),
                // ---- geometry (units; the SVG scales to the widget) ----
                u = 10,
                across = Math.max(...layout.cabins.map((c) => c.seats.length)),
                bodyH = (across + 1.6) * u,
                noseL = bodyH * 1.15,
                tailL = bodyH * 1.6,
                gap = 1.1 * u,
                xs: Array<{ x: number; cabin: (typeof cabins)[number]; row: number; pitch: number }> = [];
            let x = noseL + 0.6 * u;
            cabins.forEach((cabin, ci) => {
                const pitch = PITCH[cabin.id] * u * (layout.wide ? 1 : 1.05);
                for (let r = cabin.rows[0]; r <= cabin.rows[1]; r++) {
                    xs.push({ x, cabin, row: r, pitch });
                    x += pitch;
                }
                ci < cabins.length - 1 && (x += gap);
            });
            const bodyEnd = x + 0.6 * u,
                W = bodyEnd + tailL,
                // text in drawing units that renders near 11px whatever the aircraft's length
                fs = Math.max(7, W / 90),
                valueText = (cabin: (typeof cabins)[number]) =>
                    cabin.value == undefined
                        ? $L.l1240
                        : `${formatValue(cabin.value, measure?.format)}${perSeat ? " / seat" : ""}`,
                labelH = fs * 0.6,
                wingSpan = bodyH * (layout.wide ? 1.6 : 1.3),
                H = labelH + bodyH + wingSpan * 0.4,
                top = labelH + wingSpan * 0.2,
                mid = top + bodyH / 2,
                wingX = noseL + (bodyEnd - noseL) * 0.38,
                wingRoot = (bodyEnd - noseL) * 0.22,
                body = `M0,${mid} C0,${top + bodyH * 0.1} ${noseL * 0.45},${top} ${noseL},${top} L${bodyEnd},${top} L${W - u * 0.8},${mid - bodyH * 0.12} Q${W},${mid} ${W - u * 0.8},${mid + bodyH * 0.12} L${bodyEnd},${top + bodyH} L${noseL},${top + bodyH} C${noseL * 0.45},${top + bodyH} 0,${top + bodyH * 0.9} 0,${mid} Z`,
                wing = (dir: 1 | -1) =>
                    `M${wingX},${mid + dir * bodyH * 0.45} L${wingX + wingRoot * 0.95},${mid + dir * (bodyH * 0.45 + wingSpan * 0.55)} L${wingX + wingRoot * 1.35},${mid + dir * (bodyH * 0.45 + wingSpan * 0.55)} L${wingX + wingRoot},${mid + dir * bodyH * 0.45} Z`,
                stab = (dir: 1 | -1) =>
                    `M${bodyEnd + tailL * 0.45},${mid + dir * bodyH * 0.2} L${bodyEnd + tailL * 0.78},${mid + dir * bodyH * 0.95} L${bodyEnd + tailL * 0.9},${mid + dir * bodyH * 0.95} L${bodyEnd + tailL * 0.8},${mid + dir * bodyH * 0.15} Z`,
                neutral = dark ? "#3a404b" : "#e5e7eb";
            return (
                <div class="SeatMap">
                    {/** Controls: aircraft, measure, per seat */}
                    <div data-seat-tools>
                        <select
                            class="vp:select vp:select-xs"
                            aria-label={$L.l1236}
                            onchange={(e: Event) => set({ aircraft: (e.target as HTMLSelectElement).value })}
                        >
                            {aircraft.map((a) => (
                                <option value={a.type} selected={a.type == current.type}>
                                    {a.type}
                                </option>
                            ))}
                        </select>
                        {measures.length > 1 && (
                            <select
                                class="vp:select vp:select-xs"
                                aria-label={$L.l1231}
                                onchange={(e: Event) => set({ measure: Number((e.target as HTMLSelectElement).value) })}
                            >
                                {measures.map((ms, i) => (
                                    <option value={i} selected={i == mi}>
                                        {ms.name}
                                    </option>
                                ))}
                            </select>
                        )}
                        {additive && (
                            <label data-toggle>
                                <input
                                    type="checkbox"
                                    class="vp:toggle vp:toggle-primary vp:toggle-xs"
                                    checked={perSeat}
                                    onchange={(e: Event) => set({ perSeat: (e.target as HTMLInputElement).checked })}
                                />
                                {$L.l1237}
                            </label>
                        )}
                        <small data-seat-hover>
                            {hover ? (
                                <>
                                    <b>{hover.seat}</b> · {hover.cabin} · {hover.value}
                                </>
                            ) : (
                                <>
                                    {layout.name}
                                    {layout.note ? ` (${$L.l1238})` : ""} · {cabins.reduce((a, c) => a + c.count, 0)}{" "}
                                    {$L.l1239}
                                </>
                            )}
                        </small>
                    </div>
                    {/** Cabins at a glance: the numbers, readable at any size (the drawing only shades) */}
                    <ul data-seat-cabins>
                        {cabins.map((cabin) => (
                            <li>
                                <i
                                    style={`background:${tOf(cabin.value) == undefined ? neutral : rampAt(ramp, tOf(cabin.value)!)}`}
                                />
                                <div>
                                    <b>{CABIN_NAMES[cabin.id]}</b>
                                    <strong>{valueText(cabin)}</strong>
                                    <small>
                                        {cabin.count} {$L.l1239}
                                        {perSeat &&
                                            cabin.total != undefined &&
                                            ` · ${formatValue(cabin.total, measure?.format)} ${$L.l1267}`}
                                    </small>
                                </div>
                            </li>
                        ))}
                    </ul>
                    {/** The aircraft */}
                    <svg
                        viewBox={`0 0 ${W.toFixed(1)} ${H.toFixed(1)}`}
                        preserveAspectRatio="xMidYMid meet"
                        role="img"
                        aria-label={`${layout.name} seat map`}
                        onmouseleave={() => (hover = undefined)}
                    >
                        <path d={wing(-1)} data-seat-wing />
                        <path d={wing(1)} data-seat-wing />
                        <path d={stab(-1)} data-seat-wing />
                        <path d={stab(1)} data-seat-wing />
                        <path d={body} data-seat-body />
                        {/* seats: across the fuselage, aisles as gaps; premium cabins spread to the full width */}
                        {xs.map(({ x: sx, cabin, row, pitch }) => {
                            const letters = cabin.seats,
                                slots = letters.length,
                                slot = (bodyH - 1.2 * u) / slots,
                                t = tOf(cabin.value),
                                fill = t == undefined ? neutral : rampAt(ramp, t),
                                label = `${CABIN_NAMES[cabin.id]}${cabin.fares.length ? ` (${cabin.fares.join(", ")})` : ""}`,
                                value =
                                    cabin.value == undefined
                                        ? $L.l1240
                                        : `${measure?.name ?? ""}: ${formatValue(cabin.value, measure?.format)}${perSeat ? " per seat" : ""}`;
                            return [...letters].map((letter, i) =>
                                letter == "-" ? null : (
                                    <rect
                                        x={(sx + pitch * 0.1).toFixed(1)}
                                        y={(top + 0.6 * u + i * slot + slot * 0.08).toFixed(1)}
                                        width={(pitch * 0.8).toFixed(1)}
                                        height={(slot * 0.84).toFixed(1)}
                                        rx={cabin.id == "d1" || cabin.id == "first" ? 2.4 : 1.6}
                                        fill={fill}
                                        data-seat
                                        onmouseenter={() => (hover = { seat: `${row}${letter}`, cabin: label, value })}
                                    >
                                        <title>{`${row}${letter} · ${label} · ${value}`}</title>
                                    </rect>
                                ),
                            );
                        })}
                        {/* row numbers: each cabin's first row */}
                        {cabins.map((cabin) => {
                            const first = xs.find((s) => s.cabin.id == cabin.id);
                            return (
                                first && (
                                    <text
                                        x={first.x + first.pitch / 2}
                                        y={top + bodyH + fs * 1.2}
                                        style={`font-size:${fs * 0.75}px`}
                                        data-seat-row
                                    >
                                        {cabin.rows[0]}
                                    </text>
                                )
                            );
                        })}
                    </svg>
                    {/** Legend: the scale */}
                    {known.length > 1 && (
                        <div data-seat-legend>
                            <span>
                                {measure?.name}
                                {perSeat ? ` ${$L.l1266}` : ""}
                            </span>
                            <span>{formatValue(lo, measure?.format)}</span>
                            <span
                                data-seat-ramp
                                style={`background:linear-gradient(90deg,${[0, 0.25, 0.5, 0.75, 1].map((t) => rampAt(ramp, t)).join(",")})`}
                            />
                            <span>{formatValue(hi, measure?.format)}</span>
                        </div>
                    )}
                </div>
            );
        },
    };
};
