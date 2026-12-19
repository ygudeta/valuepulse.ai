import m from "mithril";
import { ColorPicker } from "@elements/ColorPicker";
import { BIEditColors } from "@modules/bi/BIEditColors";
import { BICalcEditor, calcAsField, removeCalc, replaceCalc, type BoardCalculation } from "@modules/bi/BICalcEditor";
import { MAP_BASEMAPS, MAP_RAMPS, MAP_SHAPES, REGION_LEVELS, mapStyle, shapeSvg } from "@elements/MapBoard";
import { semanticGroup, semanticOptions } from "@modules/bi/BIBoardPages";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FormInput } from "@elements/FormInput";
import { ListSplice } from "@elements/ListSplice";
import { FormSelect } from "@elements/FormSelect";
import { FormTextarea } from "@elements/FormTextarea";
import { SymbolSelect } from "@elements/SymbolSelect";
import { RequiredField } from "@elements/RequiredField";
import { FloatingPopper } from "@elements/FloatingPopper";
import { SemanticProfile } from "@elements/SemanticProfile";
import {
    chartShape,
    materializeIncoming,
    prepareChartView,
    restoreIncoming,
    stashOutgoing,
} from "@modules/bi/BIWidgetTools";
import { boardParams, chartFit, isTimeAxis } from "@core/chartDisplay";
import { pageOf } from "@modules/bi/BIBoardPages";
import { rememberApplied } from "@modules/bi/widgetApply";
import { BIRulesPanel } from "@modules/bi/BIRulesPanel";

const boardTypes = Object.entries($A.labels.dashboards).map(([id, name]) => ({
        id: id as VPTypeData.DashboardType,
        name,
        icon: $A.safe.icon("dashboards", id, $A.icons.dashboards.combo),
    })),
    widgetEmpties = {
        table: { columns: [], rows: [] } as VPTypeData.TableView,
        kpi: { value: 0, sign: "positive" } as VPTypeData.KPIView,
        html: { value: "" },
        map: { static: [] } as VPTypeData.MapView,
    },
    tryChartUpdate = async (widget: VPTypeBI.WidgetCompound, nextType?: VPTypeData.DashboardType) => {
        const { _temp } = widget,
            from = _temp?.type as VPTypeData.DashboardType,
            to = nextType ?? widget.type,
            applyChart = () => {
                if (!_temp.chart || !$U.data.isChart(widget.type)) return;
                prepareChartView(widget);
                try {
                    _temp.chart.setOption(
                        $U.chart.buildOption({
                            view: widget.view,
                            option: widget.option as VPTypeBI.WidgetChart["option"],
                            widget,
                        }),
                        { notMerge: true, lazyUpdate: true },
                    );
                } catch {}
            };
        if (!_temp || !from) return;
        if (from === to) return applyChart();
        const fromShape = chartShape(from);
        chartShape(from) == "grid" && (_temp.lastGrid ??= from as VPTypeData.ChartType);
        (from == "boxplot" || from == "candle" || from == "gauge") &&
            (_temp.lastSeries ??= from as VPTypeData.ChartType);
        stashOutgoing(widget, from);
        widget.type = _temp.type = to;
        _temp.editorHTML = null;
        restoreIncoming(widget, to) || materializeIncoming(widget, to, from, widgetEmpties);
        if (!$U.data.isChart(to)) widget.view = undefined;
        m.redraw();
        if ($U.data.isChart(to)) {
            await $U.dom.nextFrame();
            if (_temp.chart && fromShape != chartShape(to)) {
                try {
                    _temp.chart.setOption({}, { notMerge: true, lazyUpdate: true });
                } catch {}
                await $U.dom.nextFrame();
            }
            applyChart();
        }
    };

const LAT = /(^|[\s·_])(lat|latitude)$/i,
    LON = /(^|[\s·_])(lon|lng|long|longitude)$/i;

/**
 * Longitude (x) and Latitude (y) of a map, when the owner hasn't picked them: a pair from the widget's dataset that
 * belongs together ("Airport · Longitude" with "Airport · Latitude"), preferring the lookup of a field already chosen.
 */
export const fillMapCoordinates = (board: VPTypeBI.BoardFull, widget: VPTypeBI.WidgetCompound) => {
    const metrics = widget.metrics!,
        semantic = board.semantics?.find(({ id }) => id == widget.semantic);
    if (!semantic || (metrics.x?.length && metrics.y?.length)) return;
    const fields = [...(semantic.dimensions ?? []), ...(semantic.columns ?? [])],
        prefix = (f: VPTypeData.SemanticView) => String(f.name ?? "").split(" · ")[0],
        label = (f: VPTypeData.SemanticView) => String(f.name ?? f.id ?? ""),
        lats = fields.filter((f) => LAT.test(label(f)) || LAT.test(String(f.id ?? ""))),
        lons = fields.filter((f) => LON.test(label(f)) || LON.test(String(f.id ?? "")));
    if (!lats.length || !lons.length) return;
    const chosen = [...(metrics.single ?? []), ...(metrics.x ?? []), ...(metrics.y ?? [])].map(prefix),
        pick = (list: Array<VPTypeData.SemanticView>) =>
            list.find((f) => chosen.includes(prefix(f)) && String(f.name).includes(" · ")) ??
            list.find((f) => lons.some((o) => prefix(o) == prefix(f)) && lats.some((a) => prefix(a) == prefix(f))) ??
            list[0];
    const lat = pick(lats),
        lon = lons.find((f) => prefix(f) == prefix(lat)) ?? pick(lons);
    metrics.x?.length || (metrics.x = [{ ...lon, flag: "dimension" } as VPTypeData.SemanticView]);
    metrics.y?.length || (metrics.y = [{ ...lat, flag: "dimension" } as VPTypeData.SemanticView]);
};

/**
 * Put a map's or seat map's fields back in their slots. The server answers with its own grouping (every breakdown
 * under X, every measure under Y), which would put a measure under "To" and coordinates under "From".
 */
export const normalizeGeoSlots = (widget: VPTypeBI.WidgetCompound, kind: "points" | "regions" | "flows" | "seat") => {
    const ms = (widget.metrics ??= {}),
        seen = new Set<string>(),
        all = [...(ms.x ?? []), ...(ms.y ?? []), ...(ms.single ?? [])].filter(
            (f) => f && !seen.has(String(f.id)) && !!seen.add(String(f.id)),
        ),
        label = (f: VPTypeData.SemanticView) => [String(f.name ?? ""), String(f.id ?? "")],
        isLat = (f: VPTypeData.SemanticView) => label(f).some((s) => LAT.test(s)),
        isLon = (f: VPTypeData.SemanticView) => label(f).some((s) => LON.test(s)),
        isMeasure = (f: VPTypeData.SemanticView) => f.flag == "measure",
        dims = all.filter((f) => !isMeasure(f) && !isLat(f) && !isLon(f)),
        measures = all.filter(isMeasure),
        text = (f: VPTypeData.SemanticView) => `${f.name ?? ""} ${f.id ?? ""}`;
    if (kind == "points") {
        ms.x = all.filter(isLon).slice(0, 1);
        ms.y = all.filter(isLat).slice(0, 1);
        ms.single = [...measures, ...dims];
    } else if (kind == "regions") {
        ms.x = dims.slice(0, 1);
        ms.y = [];
        ms.single = measures;
    } else if (kind == "flows") {
        ms.x = dims.slice(0, 1);
        ms.y = dims.slice(1, 2);
        ms.single = measures;
    } else {
        const aircraft = dims.filter((f) => /aircraft|equipment|fleet/i.test(text(f))),
            rest = dims.filter((f) => !aircraft.includes(f));
        ms.x = aircraft.slice(0, 1);
        ms.y = (
            rest.filter((f) => /fare|cabin|class/i.test(text(f))).length
                ? rest.filter((f) => /fare|cabin|class/i.test(text(f)))
                : rest
        ).slice(0, 1);
        ms.single = measures;
    }
};

/** A seat map's aircraft type (x) and fare class (y), when the owner hasn't picked them. */
export const fillSeatFields = (board: VPTypeBI.BoardFull, widget: VPTypeBI.WidgetCompound) => {
    const metrics = (widget.metrics ??= {}),
        semantic = board.semantics?.find(({ id }) => id == widget.semantic),
        fields = [...(semantic?.dimensions ?? []), ...(semantic?.columns ?? [])],
        text = (f: VPTypeData.SemanticView) => `${f.name ?? ""} ${f.id ?? ""}`,
        dim = (f?: VPTypeData.SemanticView) => (f ? [{ ...f, flag: "dimension" } as VPTypeData.SemanticView] : []);
    metrics.x?.length ||
        (metrics.x = dim(fields.find((f) => /aircraft.?type|aircraft_model|equipment/i.test(text(f)))));
    metrics.y?.length || (metrics.y = dim(fields.find((f) => /fare.?class|cabin.?class|cabin/i.test(text(f)))));
};

/** Pre-fill a map's fields for its layer: a state/country for regions, an origin and a destination for flows. */
export const fillMapLayer = (board: VPTypeBI.BoardFull, widget: VPTypeBI.WidgetCompound, layer: string) => {
    const metrics = (widget.metrics ??= {}),
        semantic = board.semantics?.find(({ id }) => id == widget.semantic),
        fields = [...(semantic?.dimensions ?? []), ...(semantic?.columns ?? [])],
        text = (f: VPTypeData.SemanticView) => `${f.name ?? ""} ${f.id ?? ""}`,
        dim = (f?: VPTypeData.SemanticView) => (f ? [{ ...f, flag: "dimension" } as VPTypeData.SemanticView] : []);
    if (layer == "regions") {
        metrics.x = dim(fields.find((f) => /state\b/i.test(text(f))) ?? fields.find((f) => /country\b/i.test(text(f))));
        metrics.y = [];
    } else if (layer == "flows") {
        // the codes the lookups join on (origin_airport / destination_airport), not a looked-up attribute
        const end = (re: RegExp) =>
            fields.find((f) => re.test(text(f)) && !String(f.name).includes(" · ")) ??
            fields.find((f) => re.test(text(f)));
        metrics.x = dim(end(/(origin|departure|from)[_ ]?(airport|code)?/i));
        metrics.y = dim(end(/(destination|arrival|to)[_ ]?(airport|code)/i));
    } else {
        metrics.x = [];
        metrics.y = [];
        fillMapCoordinates(board, widget);
    }
};

const SemanticItem: m.Component<{
    flag: "column" | "measure" | "dimension";
    metrics?: Array<VPTypeData.SemanticView>;
    semantic: VPTypeData.SemanticView;
}> = {
    view: ({ attrs: { metrics, semantic, flag } }) => {
        return (
            <li
                class={
                    !!metrics?.find((metric) => metric.flag == flag && metric.id == semantic.id)
                        ? "vp:menu-disabled"
                        : undefined
                }
                onclick={() => {
                    metrics?.push(semantic);
                    document.body.click();
                }}
            >
                {m(SemanticProfile, { entity: semantic, profile: { small: true } })}
            </li>
        );
    },
};

/** What a slot takes: only breakdowns or only measures, the fields that fit it first, and a one-line hint. */
type SlotSpec = { accept?: "dimension" | "measure"; suggest?: RegExp; hint?: string };

const MetricsList: m.Component<{
    board: VPTypeBI.BoardFull;
    widget: VPTypeBI.WidgetCompound;
    metrics?: Array<VPTypeData.SemanticView>;
    title?: string;
    slot?: SlotSpec;
}> = {
    view: ({ attrs: { board, widget, metrics, title, slot } }) => {
        const semantic = board.semantics?.find(({ id }) => id == widget.semantic),
            fits = (f: VPTypeData.SemanticView) =>
                !!slot?.suggest?.test(`${f.name ?? ""} ${f.label ?? ""} ${f.id ?? ""}`),
            measures = slot?.accept == "dimension" ? [] : semantic?.measures,
            columns = slot?.accept == "measure" ? [] : semantic?.columns,
            dimensions = slot?.accept == "measure" ? [] : semantic?.dimensions,
            // calculated fields written on this board for this dataset (a slot that takes only measures gets only measures)
            calcs = (((board as any).calculations ?? []) as Array<BoardCalculation>).filter(
                (c) => c.semantic == widget.semantic && (!slot?.accept || slot.accept == c.kind),
            ),
            editCalc = (c: BoardCalculation) => {
                document.body.click();
                $U.dialog.open(BICalcEditor, {
                    board,
                    semantic: c.semantic,
                    calc: c,
                    onSave: (next: BoardCalculation) => {
                        const users = replaceCalc(board, next);
                        // this widget's own list (it may not be on the board yet)
                        metrics?.forEach((f, i, arr) => f.id == next.id && (arr[i] = calcAsField(next)));
                        $U.toast.open({
                            type: "success",
                            message: users.length ? $L.l5438.replace("%names%", users.join(", ")) : $L.l5370,
                        });
                        m.redraw();
                    },
                });
            },
            deleteCalc = (c: BoardCalculation) => {
                document.body.click();
                const { removed, usedBy } = removeCalc(board, c.id);
                $U.toast.open(
                    removed
                        ? { type: "success", message: $L.l5439.replace("%name%", c.name) }
                        : { type: "warning", message: $L.l5440.replace("%name%", c.name).replace("%names%", usedBy.join(", ")) },
                );
                m.redraw();
            },
            newCalc = () => {
                document.body.click();
                if (!widget.semantic) return;
                $U.dialog.open(BICalcEditor, {
                    board,
                    semantic: widget.semantic,
                    onSave: (c: BoardCalculation) => {
                        ((board as any).calculations ??= []).push(c);
                        if (!slot?.accept || slot.accept == c.kind) metrics?.push(calcAsField(c));
                        m.redraw();
                    },
                });
            },
            suggested = [
                ...(dimensions ?? []).filter(fits).map((f) => ({ f, flag: "dimension" as const })),
                ...(columns ?? []).filter(fits).map((f) => ({ f, flag: "column" as const })),
                ...(measures ?? []).filter(fits).map((f) => ({ f, flag: "measure" as const })),
            ].slice(0, 6);
        return (
            <div>
                {slot?.hint && <small data-slot-hint>{slot.hint}</small>}
                {!!metrics?.length && (
                    <ul>
                        {metrics.map((metric, index) => (
                            <li key={metric.id + metric.name + metric.flag + metric.type + metric.description}>
                                {m(SemanticProfile, {
                                    entity: metric,
                                    profile: { alternate: true, small: true },
                                })}
                                {m(ListSplice, {
                                    index,
                                    small: true,
                                    list: metrics,
                                    name: metric.name,
                                    placement: "right-start",
                                })}
                            </li>
                        ))}
                    </ul>
                )}
                {m(FloatingPopper, {
                    options: { arrow: true },
                    anchor: (
                        <button class="vp:btn vp:btn-block vp:btn-sm">
                            <i class={$A.icons.ui.plus} />
                            {$L.l046}
                            {title ? " " + title : ""}
                        </button>
                    ),
                    content: (
                        <ul class="vp:sh-menu">
                            {/** The fields that fit this slot */}
                            {!!suggested.length && (
                                <>
                                    <li data-menu-title>{$L.l1255}</li>
                                    {suggested.map(({ f, flag }) => m(SemanticItem, { metrics, semantic: f, flag }))}
                                </>
                            )}
                            {/** Calculated fields on this board, and a new one */}
                            {!!widget.semantic && (
                                <>
                                    <li data-menu-title>{$L.l5426}</li>
                                    {calcs.map((c) => {
                                        const f = calcAsField(c),
                                            added = !!metrics?.find((x) => x.id == c.id);
                                        return (
                                            <li data-calc-item class={added ? "vp:menu-disabled" : undefined}>
                                                <div>
                                                    <button
                                                        type="button"
                                                        data-calc-add
                                                        title={c.formula}
                                                        onclick={() => {
                                                            if (added) return;
                                                            metrics?.push(f);
                                                            document.body.click();
                                                        }}
                                                    >
                                                        {m(SemanticProfile, { entity: f, profile: { small: true } })}
                                                    </button>
                                                    <button type="button" data-calc-edit title={$L.l044} onclick={(e: Event) => (e.stopPropagation(), editCalc(c))}>
                                                        <i class="vp:i-[hugeicons--pencil-edit-02]" />
                                                    </button>
                                                    <button type="button" data-calc-delete title={$L.l045} onclick={(e: Event) => (e.stopPropagation(), deleteCalc(c))}>
                                                        <i class="vp:i-[hugeicons--delete-02]" />
                                                    </button>
                                                </div>
                                            </li>
                                        );
                                    })}
                                    <li data-new-calc>
                                        <button type="button" onclick={newCalc}>
                                            <i class="vp:i-[hugeicons--function]" />
                                            {$L.l5427}
                                        </button>
                                    </li>
                                </>
                            )}
                            {/** Columns */}
                            {!!columns?.length && (
                                <>
                                    <li data-menu-title>{$L.l147}</li>
                                    {columns?.map((column) =>
                                        m(SemanticItem, { metrics, semantic: column, flag: "column" }),
                                    )}
                                </>
                            )}
                            {/** Measures */}
                            {!!measures?.length && (
                                <>
                                    <li data-menu-title>{$L.l443}</li>
                                    {measures?.map((measure) =>
                                        m(SemanticItem, { metrics, semantic: measure, flag: "measure" }),
                                    )}
                                </>
                            )}

                            {/** Dimensions */}
                            {!!dimensions?.length && (
                                <>
                                    <li data-menu-title>{$L.l442}</li>
                                    {dimensions?.map((dimension) =>
                                        m(SemanticItem, { metrics, semantic: dimension, flag: "dimension" }),
                                    )}
                                </>
                            )}
                            {/** Select semantic! Notice. */}
                            {(columns?.length || 0) + (dimensions?.length || 0) + (dimensions?.length || 0) == 0 && (
                                <li data-menu-title class="vp:max-w-52">
                                    {$L.l644}
                                </li>
                            )}
                        </ul>
                    ),
                })}
            </div>
        );
    },
};

interface BIWidgetModify {
    board: VPTypeBI.BoardFull;
    widget?: VPTypeBI.WidgetCompound;
    /** Re-run the widget (chart type, metrics or an AI instruction changed). */
    apply?: () => void;
    busy?: boolean;
    /** The widget moved to another page: show that page. */
    onPageChange?: (page: string) => void;
}

/** The types most business dashboards use, as tiles; the rest open under "More charts". */
const COMMON_TYPES: Array<VPTypeData.DashboardType> = ["kpi", "bar", "line", "area", "combo", "donut", "table", "map"];

const Segmented = <T extends string>(
    value: T | undefined,
    options: Array<{ id: T; label: string }>,
    onchange: (id: T) => void,
) => (
    <div class="vp:join" data-segmented>
        {options.map((o) => (
            <button
                type="button"
                class="vp:join-item vp:btn vp:btn-xs"
                aria-pressed={(value ?? options[0].id) == o.id ? "true" : "false"}
                onclick={() => onchange(o.id)}
            >
                {o.label}
            </button>
        ))}
    </div>
);

const Section: m.Component<{ title: string; note?: string }> = {
    view: ({ attrs: { title, note }, children }) => (
        <section data-inspector-section>
            <h4>
                {title}
                {note && <small>{note}</small>}
            </h4>
            {children}
        </section>
    ),
};

/** Picker: common types as tiles with "Best fit" for what the data suits and a reason when a type would mislead. */
/** Maps are three chart types, as in Databricks: one tile each, drawn by the same map with a different layer. */
const MAP_TILES: Array<{ layer: "points" | "regions" | "flows"; name: string; icon: string }> = [
    { layer: "points", name: $L.l1243, icon: "vp:i-[tabler--map-pin]" },
    { layer: "regions", name: $L.l1244, icon: "vp:i-[tabler--map-2]" },
    { layer: "flows", name: $L.l1245, icon: "vp:i-[tabler--route]" },
];

type ChartTile = (typeof boardTypes)[number] & { layer?: "points" | "regions" | "flows" };

/** Chart types whose marks can be styled, and the names of the point shapes. */
const MARK_TYPES = [
    "bar",
    "line",
    "area",
    "combo",
    "scatter",
    "bubble",
    "radar",
    "pie",
    "donut",
    "heatmap",
    "treemap",
    "sunburst",
];
const MARK_SHAPE_LABELS: Record<string, string> = {
    auto: "Automatic",
    circle: "Circle",
    square: "Square",
    diamond: "Diamond",
    triangle: "Triangle",
    none: "Line only",
};

/** What each visual needs, shown when a tile is hovered (Tableau's "Show Me" requirements). */
const NEEDS: Record<string, string> = {
    kpi: "1 measure",
    html: "text, links and images",
    bar: "1 breakdown + 1 or more measures",
    line: "a date (or ordered field) + 1-3 measures",
    area: "a date + 1-3 measures",
    combo: "a date + 2 or more measures",
    pie: "1 breakdown with up to 8 values + 1 additive measure",
    donut: "1 breakdown with up to 8 values + 1 additive measure",
    gauge: "1 measure, best a rate or percentage",
    chord: "2 breakdowns of the same kind (from, to) + 1 measure",
    sunburst: "2-3 nested breakdowns + 1 additive measure",
    radar: "1 breakdown + 3 or more measures",
    scatter: "an entity + 2 measures, more than 12 entities",
    bubble: "an entity + 3 measures (x, y, size), more than 12 entities",
    sankey: "2 or more breakdowns (source -> target) + 1 measure",
    funnel: "ordered stages + 1 measure",
    tree: "2-4 nested breakdowns + 1 measure",
    candle: "a date + open, close, low and high values",
    graph: "2 breakdowns that link (from, to) + 1 measure",
    treemap: "1-2 nested breakdowns + 1 positive measure",
    boxplot: "1 breakdown + 1 measure with many rows each",
    heatmap: "2 breakdowns (e.g. weekday x hour) + 1 measure",
    "map:points": "a place (latitude/longitude, or a country, state, province, county or ZIP) + measures",
    "map:regions": "a country, state, province, US county or ZIP + 1 measure",
    "map:flows": "an origin place and a destination place + 1 measure",
    seatmap: "a fare class (the aircraft is joined for you) + revenue or bookings",
    table: "any fields",
};

export const ChartPicker: m.ClosureComponent<{ widget: VPTypeBI.WidgetCompound; board: VPTypeBI.BoardFull }> = () => {
    let more = false,
        hovered: ChartTile | undefined;
    return {
        view: ({ attrs: { widget, board } }) => {
            const fit = chartFit(widget, {
                    noCoords: $L.l1162,
                    timeNoSlices: $L.l1163,
                    tooMany: $L.l1164,
                    rates: $L.l1165,
                    lineNeedsOrder: $L.l1166,
                }),
                current = widget.type,
                layer = widget.display?.map?.layer ?? (widget.option as VPTypeData.MapView)?.layer ?? "points",
                key = (t: { id: string; layer?: string }) => (t.id == "map" ? `map:${t.layer}` : t.id),
                currentKey = current == "map" ? `map:${layer}` : current,
                // the map tile becomes Point / Choropleth / Path map
                tiles = boardTypes.flatMap((t): Array<ChartTile> =>
                    t.id == "map" ? MAP_TILES.map((m) => ({ ...t, name: m.name, icon: m.icon, layer: m.layer })) : [t],
                ),
                shown = more
                    ? tiles
                    : tiles.filter(
                          (t) =>
                              (COMMON_TYPES.includes(t.id) && (t.id != "map" || t.layer == "points")) ||
                              key(t) == currentKey,
                      ),
                pick = (t: (typeof tiles)[number]) => {
                    if (key(t) == currentKey) return;
                    if (t.id == "map") {
                        // a different kind of map asks for different fields (coordinates, a region, an origin and destination)
                        current != "map" && tryChartUpdate(widget, "map");
                        ((widget.display ??= {}).map ??= {}).layer = t.layer;
                        fillMapLayer(board, widget, t.layer!);
                        return;
                    }
                    tryChartUpdate(widget, t.id);
                },
                tile = (t: (typeof tiles)[number]) => {
                    const { id, name, icon } = t,
                        active = key(t) == currentKey,
                        best = fit.best.includes(id),
                        warn = fit.warn[id];
                    return (
                        <button
                            type="button"
                            data-chart-tile
                            data-active={active ? "true" : "false"}
                            data-warn={warn && !active ? "true" : "false"}
                            title={warn || name}
                            onclick={() => pick(t)}
                            onmouseenter={() => (hovered = t)}
                            onfocus={() => (hovered = t)}
                            onmouseleave={() => (hovered = undefined)}
                        >
                            <i class={icon} />
                            <span>{name}</span>
                            {best && <b data-best>{$L.l1134}</b>}
                        </button>
                    );
                };
            const shownTile = hovered ?? tiles.find((t) => key(t) == currentKey),
                need = shownTile ? (NEEDS[key(shownTile)] ?? NEEDS[shownTile.id]) : undefined,
                bestTile = tiles.find(
                    (t) => fit.best.includes(t.id) && key(t) != currentKey && (t.id != "map" || t.layer == "points"),
                );
            return (
                <div class="BIChartPicker">
                    <div data-tiles>{shown.map(tile)}</div>
                    {/* what the hovered (or current) visual needs, and a one-click best fit */}
                    <div data-needs>
                        {shownTile && need && (
                            <span>
                                <b>{shownTile.name}</b> {$L.l1302} {need}
                                {fit.warn[shownTile.id] && <em> · {fit.warn[shownTile.id]}</em>}
                            </span>
                        )}
                        {bestTile && (
                            <button type="button" onclick={() => pick(bestTile)} title={bestTile.name}>
                                <i class={$A.icons.ui.sparkleFill} />
                                {$L.l1303}
                            </button>
                        )}
                    </div>
                    {fit.warn[current] && (
                        <p data-fit-warning>
                            <i class="vp:i-[hugeicons--alert-02]" />
                            {fit.warn[current]}
                        </p>
                    )}
                    <button type="button" data-more onclick={() => (more = !more)}>
                        {more ? $L.l1136 : $L.l1135}
                        <i class={more ? $A.icons.ui.chevronUp : $A.icons.ui.chevronDown} />
                    </button>
                </div>
            );
        },
    };
};

/** The business definition behind each metric in the widget (Databricks shows MEASURE(on_time_rate)). */
const Definitions = (widget: VPTypeBI.WidgetCompound) => {
    const used = [...(widget.metrics?.y ?? []), ...(widget.metrics?.single ?? []), ...(widget.metrics?.x ?? [])].filter(
        (m, i, all) => m && all.findIndex((x) => x?.id == m.id) == i,
    );
    if (!used.length) return null;
    return (
        <ul class="BIWidgetDefinitions">
            {used.map((metric) => {
                const isMeasure = metric.flag == "measure",
                    saved = String(metric.id ?? "").startsWith("kpi_");
                return (
                    <li>
                        <header>
                            <b>{metric.label || metric.name}</b>
                            <small data-kind={saved ? "kpi" : isMeasure ? "metric" : "breakdown"}>
                                {saved ? $L.l1170 : isMeasure ? $L.l1171 : $L.l1172}
                            </small>
                        </header>
                        {metric.description ? <p>{metric.description}</p> : isMeasure && <p data-missing>{$L.l1168}</p>}
                        {/* the formula, when there is one (a plain column adds nothing) */}
                        {metric.expression && /[(\s+\-*/]/.test(metric.expression) && <code>{metric.expression}</code>}
                    </li>
                );
            })}
        </ul>
    );
};

/** Which side of zero is good, for diverging colour on signed values (a delay: lower; on-time vs target: higher). */
const GoodWhen = (display: VPTypeBI.WidgetDisplay, onChange: (v: "higher" | "lower") => void) => (
    <div data-field title={$L.l1348}>
        <span>{$L.l1146}</span>
        {Segmented(
            display.better ?? "higher",
            [
                { id: "higher", label: $L.l1147 },
                { id: "lower", label: $L.l1148 },
            ],
            (id) => onChange(id as "higher" | "lower"),
        )}
    </div>
);

export const BIWidgetModify: m.Component<BIWidgetModify> = {
    view: ({ attrs: { board, widget, apply, onPageChange } }) => {
        /** Empty widget notice */
        if (!widget) {
            return (
                <div class="vp:flex vp:grow vp:flex-col">
                    {/** Intro */}
                    <p class="vp:text-xs vp:opacity-60">{$L.l617}</p>
                    <div class="vp:sh-empty-notice vp:scale-85">
                        <i class={$A.icons.ui.cursorAdd} />
                        <span>{$L.l624}</span>
                    </div>
                </div>
            );
        }
        /** Fallback Semantic */
        // a new widget starts on a source that has rows (an empty table can never show anything)
        if (!widget.semantic && board.semantics?.length) {
            widget.semantic = (board.semantics.find((s: any) => !s.empty) ?? board.semantics[0]).id;
        }
        const { type, option, insight, series, metrics } = widget,
            isMap = type == "map",
            isSeat = type == "seatmap",
            isKPI = type == "kpi",
            isHTML = type == "html",
            isTable = type == "table",
            isPoint = type == "scatter" || type == "bubble",
            isPolar = type == "pie" || type == "donut" || type == "gauge" || type == "sunburst",
            isFunnel = type == "funnel",
            isChart = $U.data.isChart(type),
            isCartesian = ["bar", "line", "area", "combo", "scatter"].includes(type),
            categorical = ["bar", "pie", "donut", "funnel", "combo"].includes(type),
            timeAxis = isTimeAxis((widget as any).view?.dataset),
            display = (widget.display ??= {}),
            set = <K extends keyof VPTypeBI.WidgetDisplay>(key: K, value: VPTypeBI.WidgetDisplay[K]) => {
                display[key] = value;
                tryChartUpdate(widget);
            },
            mapLayer = (isMap && (widget.display?.map?.layer ?? (option as VPTypeData.MapView)?.layer)) || "points",
            titles = {
                x: isSeat
                    ? $L.l1236 //Aircraft
                    : isMap
                      ? ({ regions: $L.l1228, flows: $L.l1229 }[mapLayer as string] ?? $L.l462) //Longitude
                      : isFunnel
                        ? $L.l506 //Stage
                        : $L.l434, //X-Axis
                y: isSeat
                    ? $L.l1242 //Fare class
                    : isMap
                      ? ({ flows: $L.l1230 }[mapLayer as string] ?? $L.l461) //Latitude
                      : isFunnel
                        ? $L.l352 //Value
                        : $L.l435, //Y-Axis
                single: isTable
                    ? $L.l255 //Column
                    : isPolar
                      ? $L.l505 //Angle
                      : isSeat || (isMap && mapLayer != "points")
                        ? $L.l1231 //Value
                        : isMap || isPoint
                          ? $L.l244 //Size
                          : $L.l436, //Metrics
            };
        // what each slot takes, with a hint (maps and seat maps: the slots aren't axes)
        const geo = isSeat ? "seat" : isMap ? mapLayer : "",
            dim = "dimension" as const,
            measure = "measure" as const,
            slots: Record<"x" | "y" | "single", SlotSpec | undefined> =
                geo == "points"
                    ? {
                          x: { accept: dim, suggest: LON, hint: $L.l1256 },
                          y: { accept: dim, suggest: LAT, hint: $L.l1256 },
                          single: { hint: $L.l1257 },
                      }
                    : geo == "regions"
                      ? {
                            x: {
                                accept: dim,
                                suggest: /state|country|county|fips|zip|postal|region|province/i,
                                hint: $L.l1258,
                            },
                            y: undefined,
                            single: { accept: measure, hint: $L.l1259 },
                        }
                      : geo == "flows"
                        ? {
                              x: { accept: dim, suggest: /origin|departure|from|source/i, hint: $L.l1260 },
                              y: { accept: dim, suggest: /destination|arrival|\bto\b|target/i, hint: $L.l1261 },
                              single: { accept: measure, hint: $L.l1262 },
                          }
                        : geo == "seat"
                          ? {
                                x: { accept: dim, suggest: /aircraft|equipment|fleet/i, hint: $L.l1263 },
                                y: { accept: dim, suggest: /fare|cabin|class/i, hint: $L.l1264 },
                                single: { accept: measure, suggest: /revenue|booking/i, hint: $L.l1265 },
                            }
                          : { x: undefined, y: undefined, single: undefined };
        widget.metrics || (widget.metrics = {});
        metrics?.x || (widget.metrics.x = []);
        metrics?.y || (widget.metrics.y = []);
        metrics?.single || (widget.metrics.single = []);
        // a map is drawn from coordinates: fill Longitude / Latitude from the dataset when they are empty
        isMap && normalizeGeoSlots(widget, mapLayer as "points" | "regions" | "flows");
        isSeat && normalizeGeoSlots(widget, "seat");
        isMap && mapLayer == "points" && fillMapCoordinates(board, widget);
        isSeat && fillSeatFields(board, widget);
        // before the user's first edit: what Apply compares against
        rememberApplied(widget);
        return (
            <div class="BIWidgetModify">
                {/** What the data shows */}
                {insight && <p data-widget-callout>{insight}</p>}

                {/** Widget */}
                {m(
                    Section,
                    { title: $L.l1125 },
                    m(FormInput, {
                        title: $L.l064,
                        target: widget,
                        field: "name",
                        required: true,
                        className: "vp:[&_label]:input-sm",
                    }),
                    !!board.pages?.length && (
                        <div data-field data-page-field>
                            <span>{$L.l1183}</span>
                            <select
                                class="vp:select vp:select-sm"
                                onchange={(e: Event) => {
                                    const page = (e.target as HTMLSelectElement).value;
                                    widget.page = page;
                                    onPageChange?.(page);
                                }}
                            >
                                {board.pages.map((p) => (
                                    <option value={p.id} selected={pageOf(board, widget) == p.id}>
                                        {p.name}
                                    </option>
                                ))}
                            </select>
                        </div>
                    ),
                    isHTML ||
                        m(FormTextarea, {
                            title: $L.l069,
                            target: widget,
                            field: "note",
                            className: "vp:[&_textarea]:textarea-sm",
                        }),
                    !isKPI && !isHTML && insight && (
                        <label data-toggle-row>
                            <span>{$L.l1149}</span>
                            <input
                                type="checkbox"
                                class="vp:toggle vp:toggle-primary vp:toggle-sm"
                                checked={display.insight !== false}
                                onchange={(e: Event) => set("insight", (e.target as HTMLInputElement).checked)}
                            />
                        </label>
                    ),
                )}

                {/** Visualization */}
                {m(Section, { title: $L.l1126 }, m(ChartPicker, { widget, board }))}

                {/** Data */}
                {isHTML ? (
                    <div class="FormControl">
                        <span>
                            {$L.l627} {m(RequiredField)}
                        </span>
                        <small>{$L.l626}</small>
                    </div>
                ) : (
                    m(
                        Section,
                        { title: $L.l1127, note: $L.l1167 },
                        m(FormSelect, {
                            title: $L.l470,
                            target: widget,
                            field: "semantic",
                            options: [...semanticOptions(board.semantics)].sort(
                                (a: any, b: any) => Number(!!a.empty) - Number(!!b.empty),
                            ),
                            group: (o: any) => (o.empty ? $L.l1375 : semanticGroup(o)),
                            name: (o: any) => (o.empty ? `${o.name} — ${$L.l1374}` : o.name),
                            required: true,
                            className: "vp:[&_select]:select-sm",
                        }),
                        !(isPolar || isKPI || isTable) && [
                            <div class="FormControl" data-widget-metrics>
                                <span>
                                    {titles.x}
                                    {!(isSeat && !widget.metrics?.x?.length) && m(RequiredField)}
                                    <b>{widget.metrics?.x?.length || (isSeat ? 1 : 0)}</b>
                                </span>
                                {/* a seat map without an aircraft field: say plainly that it is joined for you, and how */}
                                {isSeat && !widget.metrics?.x?.length && (
                                    <div data-auto-field>
                                        <i class="vp:i-[tabler--plane]" />
                                        <div>
                                            <b>{$L.l1268}</b>
                                            <small>{$L.l1269}</small>
                                        </div>
                                    </div>
                                )}
                                {m(MetricsList, {
                                    board,
                                    widget,
                                    metrics: widget.metrics?.x,
                                    title: titles.x,
                                    slot: slots.x,
                                })}
                            </div>,
                            !(isMap && mapLayer == "regions") && (
                                <div class="FormControl" data-widget-metrics>
                                    <span>
                                        {titles.y}
                                        {m(RequiredField)}
                                        <b>{widget.metrics?.y?.length || 0}</b>
                                    </span>
                                    {m(MetricsList, {
                                        board,
                                        widget,
                                        metrics: widget.metrics?.y,
                                        title: titles.y,
                                        slot: slots.y,
                                    })}
                                </div>
                            ),
                        ],
                        // a chart with a second breakdown: the server draws it as colours (one bar per value) and keeps it here
                        !(isTable || isPolar || isMap || isSeat || isPoint || isKPI) && !!widget.metrics?.single?.length && (
                            <div class="FormControl" data-widget-metrics data-split-by>
                                <span>
                                    {$L.l5446}
                                    <b>{widget.metrics.single.length}</b>
                                </span>
                                <small data-slot-hint>{$L.l5447}</small>
                                {m(MetricsList, {
                                    board,
                                    widget,
                                    metrics: widget.metrics.single,
                                    title: $L.l5446,
                                    slot: { accept: "dimension" },
                                })}
                            </div>
                        ),
                        (isTable || isPolar || isMap || isSeat || isPoint || isKPI) && (
                            <div class="FormControl" data-widget-metrics>
                                <span>
                                    {titles.single}
                                    {m(RequiredField)}
                                    <b>{widget.metrics?.single?.length || 0}</b>
                                </span>
                                {m(MetricsList, {
                                    board,
                                    widget,
                                    metrics: widget.metrics?.single,
                                    title: titles.single,
                                    slot: slots.single,
                                })}
                            </div>
                        ),
                    )
                )}

                {/** Display: drawn instantly, no query re-run (a table gets its rules, cell styles and click action) */}
                {(isChart || isKPI || isTable) &&
                    m(
                        Section,
                        { title: $L.l1128 },
                        <div data-display-grid>
                            {isChart && [
                                <label data-toggle-row>
                                    <span>{$L.l1137}</span>
                                    <input
                                        type="checkbox"
                                        class="vp:toggle vp:toggle-primary vp:toggle-sm"
                                        checked={!!display.labels}
                                        onchange={(e: Event) => set("labels", (e.target as HTMLInputElement).checked)}
                                    />
                                </label>,
                                <div data-field>
                                    <span>{$L.l1138}</span>
                                    {Segmented(
                                        display.legend ?? "auto",
                                        [
                                            { id: "auto", label: $L.l1150 },
                                            { id: "bottom", label: $L.l1152 },
                                            { id: "none", label: $L.l1153 },
                                        ],
                                        (id) => set("legend", id),
                                    )}
                                </div>,
                            ]}
                            {categorical &&
                                !timeAxis && [
                                    <div data-field>
                                        <span>{$L.l1139}</span>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) =>
                                                set("sort", (e.target as HTMLSelectElement).value as any)
                                            }
                                        >
                                            {[
                                                ["auto", $L.l1150],
                                                ["desc", $L.l1154],
                                                ["asc", $L.l1155],
                                                ["label", $L.l1156],
                                            ].map(([id, label]) => (
                                                <option value={id} selected={(display.sort ?? "auto") == id}>
                                                    {label}
                                                </option>
                                            ))}
                                        </select>
                                    </div>,
                                    <div data-field>
                                        <span>{$L.l1140}</span>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) => {
                                                const n = Number((e.target as HTMLSelectElement).value);
                                                set("top", n || null);
                                            }}
                                        >
                                            {[0, 5, 10, 15, 20].map((n) => (
                                                <option value={n} selected={(display.top ?? 0) == n}>
                                                    {n ? $L.l1157.replace("%n%", String(n)) : $L.l1098}
                                                </option>
                                            ))}
                                        </select>
                                    </div>,
                                ]}
                            {!isTable && [
                            <div data-field>
                                <span>{$L.l1141}</span>
                                {Segmented(
                                    display.format ?? "auto",
                                    [
                                        { id: "auto", label: $L.l1150 },
                                        { id: "number", label: $L.l1158 },
                                        { id: "percent", label: "%" },
                                        { id: "currency", label: "$" },
                                        { id: "compact", label: $L.l1161 },
                                    ],
                                    (id) => set("format", id),
                                )}
                            </div>,
                            <div data-field>
                                <span>{$L.l1142}</span>
                                {Segmented(
                                    display.decimals === null || display.decimals === undefined
                                        ? "auto"
                                        : String(display.decimals),
                                    [
                                        { id: "auto", label: $L.l1150 },
                                        { id: "0", label: "0" },
                                        { id: "1", label: "0.0" },
                                        { id: "2", label: "0.00" },
                                    ],
                                    (id) => set("decimals", id == "auto" ? null : Number(id)),
                                )}
                            </div>,
                            ]}
                            {(type == "bar" || type == "heatmap") && GoodWhen(display, (v) => set("better", v))}
                            {(isKPI || isCartesian) && (
                                <div data-field data-goal>
                                    <span>{isKPI ? $L.l1122 : $L.l1143}</span>
                                    <div>
                                        <input
                                            type="number"
                                            class="vp:input vp:input-xs"
                                            placeholder="—"
                                            value={display.goal ?? ""}
                                            onchange={(e: Event) => {
                                                const v = (e.target as HTMLInputElement).value;
                                                set("goal", v === "" ? null : Number(v));
                                            }}
                                        />
                                        {isCartesian && (
                                            <input
                                                type="text"
                                                class="vp:input vp:input-xs"
                                                placeholder={$L.l1122}
                                                value={display.goalLabel ?? ""}
                                                onchange={(e: Event) =>
                                                    set("goalLabel", (e.target as HTMLInputElement).value)
                                                }
                                            />
                                        )}
                                    </div>
                                </div>
                            )}
                            {/** Targets and colour rules: extends the goal, "better when" and analytics settings (A26) */}
                            {(isChart || isTable) && m(BIRulesPanel, { widget, display, set })}
                            {/** Quick table calculation, analytics pane, click action and what-if (Tableau's) */}
                            {["bar", "line", "area", "combo"].includes(type) && [
                                <div data-field>
                                    <span>{$L.l3053}</span>
                                    <select
                                        class="vp:select vp:select-xs"
                                        onchange={(e: Event) =>
                                            set("calc", (e.target as HTMLSelectElement).value as any)
                                        }
                                    >
                                        {(
                                            [
                                                ["none", $L.l2676],
                                                ["running", $L.l2680],
                                                ["pctTotal", $L.l3054],
                                                ["diff", $L.l3055],
                                                ["pctDiff", $L.l3056],
                                                ["movingAvg", $L.l3057],
                                                ["rank", $L.l2681],
                                                ["index", $L.l3058],
                                            ] as const
                                        ).map(([id, label]) => (
                                            <option value={id} selected={(display.calc ?? "none") == id}>
                                                {label}
                                            </option>
                                        ))}
                                    </select>
                                </div>,
                                <div data-field data-analytics>
                                    <span>{$L.l3059}</span>
                                    <div>
                                        {(
                                            [
                                                ["average", $L.l1799],
                                                ["median", $L.l2659],
                                                ["quartiles", $L.l3060],
                                                ["minmax", $L.l3061],
                                            ] as const
                                        ).map(([k, label]) => (
                                            <label>
                                                <input
                                                    type="checkbox"
                                                    class="vp:checkbox vp:checkbox-xs"
                                                    checked={!!(display.analytics as any)?.[k]}
                                                    onchange={(e: Event) =>
                                                        set("analytics", {
                                                            ...(display.analytics ?? {}),
                                                            [k]: (e.target as HTMLInputElement).checked,
                                                        })
                                                    }
                                                />
                                                {label}
                                            </label>
                                        ))}
                                    </div>
                                </div>,
                                <div data-field>
                                    <span>{$L.l3062}</span>
                                    {Segmented(
                                        display.analytics?.trend ?? "none",
                                        [
                                            { id: "none", label: $L.l2676 },
                                            { id: "linear", label: $L.l3063 },
                                            { id: "exponential", label: $L.l3064 },
                                        ],
                                        (id) => set("analytics", { ...(display.analytics ?? {}), trend: id as any }),
                                    )}
                                </div>,
                                timeAxis && (
                                    <div data-field>
                                        <span>{$L.l3080}</span>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) =>
                                                set("grain", (e.target as HTMLSelectElement).value as any)
                                            }
                                        >
                                            {(
                                                [
                                                    ["auto", $L.l3081],
                                                    ["day", $L.l1718],
                                                    ["week", $L.l3082],
                                                    ["month", $L.l3083],
                                                    ["quarter", $L.l3084],
                                                    ["year", $L.l3085],
                                                ] as const
                                            ).map(([id, label]) => (
                                                <option value={id} selected={(display.grain ?? "auto") == id}>
                                                    {label}
                                                </option>
                                            ))}
                                        </select>
                                    </div>
                                ),
                                timeAxis && (
                                    <div data-field>
                                        <span>{$L.l3065}</span>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) =>
                                                set("analytics", {
                                                    ...(display.analytics ?? {}),
                                                    forecast: Number((e.target as HTMLSelectElement).value),
                                                })
                                            }
                                        >
                                            {[0, 3, 6, 12].map((n) => (
                                                <option value={n} selected={(display.analytics?.forecast ?? 0) == n}>
                                                    {n ? `${n} ${$L.l3066}` : $L.l2676}
                                                </option>
                                            ))}
                                        </select>
                                    </div>
                                ),
                                <div data-field>
                                    <span>{$L.l3067}</span>
                                    <div>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) => {
                                                const v = (e.target as HTMLSelectElement).value;
                                                set("analytics", {
                                                    ...(display.analytics ?? {}),
                                                    constantParam: v == "" ? null : v,
                                                });
                                            }}
                                        >
                                            <option value="" selected={!display.analytics?.constantParam}>
                                                {$L.l3068}
                                            </option>
                                            {(board.parameters ?? []).map((p) => (
                                                <option
                                                    value={p.id}
                                                    selected={display.analytics?.constantParam == p.id}
                                                >
                                                    {$L.l3069}: {p.name}
                                                </option>
                                            ))}
                                        </select>
                                        {!display.analytics?.constantParam && (
                                            <input
                                                type="number"
                                                class="vp:input vp:input-xs"
                                                placeholder="—"
                                                value={display.analytics?.constant ?? ""}
                                                onchange={(e: Event) => {
                                                    const v = (e.target as HTMLInputElement).value;
                                                    set("analytics", {
                                                        ...(display.analytics ?? {}),
                                                        constant: v === "" ? null : Number(v),
                                                    });
                                                }}
                                            />
                                        )}
                                        <input
                                            type="text"
                                            class="vp:input vp:input-xs"
                                            placeholder={$L.l1942}
                                            value={display.analytics?.constantLabel ?? ""}
                                            onchange={(e: Event) =>
                                                set("analytics", {
                                                    ...(display.analytics ?? {}),
                                                    constantLabel: (e.target as HTMLInputElement).value,
                                                })
                                            }
                                        />
                                    </div>
                                </div>,
                                <div data-field data-whatif>
                                    <span>{$L.l3070}</span>
                                    <div>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) => {
                                                const v = (e.target as HTMLSelectElement).value;
                                                if (v == "__new") {
                                                    const p: VPTypeBI.BoardParameter = {
                                                        id: `p${Date.now().toString(36)}`,
                                                        name: $L.l3071,
                                                        value: 10,
                                                        min: -50,
                                                        max: 50,
                                                        step: 5,
                                                        format: "percent",
                                                    };
                                                    (board.parameters ??= []).push(p);
                                                    boardParams[p.id] = { name: p.name, value: p.value };
                                                    set("whatIf", { param: p.id, mode: "percent" });
                                                } else
                                                    set(
                                                        "whatIf",
                                                        v
                                                            ? { param: v, mode: display.whatIf?.mode ?? "percent" }
                                                            : null,
                                                    );
                                            }}
                                        >
                                            <option value="" selected={!display.whatIf}>
                                                {$L.l2676}
                                            </option>
                                            {(board.parameters ?? []).map((p) => (
                                                <option value={p.id} selected={display.whatIf?.param == p.id}>
                                                    {p.name}
                                                </option>
                                            ))}
                                            <option value="__new">{$L.l3072}</option>
                                        </select>
                                        {display.whatIf &&
                                            Segmented(
                                                display.whatIf.mode,
                                                [
                                                    { id: "percent", label: "+%" },
                                                    { id: "multiply", label: "×" },
                                                    { id: "add", label: "+" },
                                                ],
                                                (id) => set("whatIf", { ...display.whatIf!, mode: id as any }),
                                            )}
                                    </div>
                                    {/** the chosen parameter: its name, range and starting value (the viewer moves it with a slider) */}
                                    {(() => {
                                        const p = (board.parameters ?? []).find((x) => x.id == display.whatIf?.param);
                                        if (!p) return null;
                                        const field = (k: "name" | "min" | "max" | "step" | "value", label: string) => (
                                            <label>
                                                <small>{label}</small>
                                                <input
                                                    type={k == "name" ? "text" : "number"}
                                                    class="vp:input vp:input-xs"
                                                    value={(p as any)[k]}
                                                    onchange={(e: Event) => {
                                                        const raw = (e.target as HTMLInputElement).value;
                                                        (p as any)[k] = k == "name" ? raw : Number(raw);
                                                        boardParams[p.id] = { name: p.name, value: p.value };
                                                        tryChartUpdate(widget);
                                                    }}
                                                />
                                            </label>
                                        );
                                        return (
                                            <div data-param-edit>
                                                {field("name", $L.l1964)}
                                                {field("value", $L.l3073)}
                                                {field("min", $L.l2655)}
                                                {field("max", $L.l2656)}
                                                {field("step", $L.l1309)}
                                            </div>
                                        );
                                    })()}
                                </div>,
                            ]}
                            {/** On click: filter the board (default), open a page, or a link with the clicked value */}
                            {(isTable || (isChart && type != "gauge" && type != "sunburst")) && (
                                <div data-field data-action>
                                    <span>{$L.l3074}</span>
                                    <div>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) => {
                                                const v = (e.target as HTMLSelectElement).value;
                                                set(
                                                    "action",
                                                    v == "page"
                                                        ? { type: "page", page: board.pages?.[0]?.id ?? "" }
                                                        : v == "url"
                                                          ? {
                                                                type: "url",
                                                                url: "https://www.google.com/search?q={value}",
                                                            }
                                                          : v == "none"
                                                            ? { type: "none" }
                                                            : null,
                                                );
                                            }}
                                        >
                                            <option
                                                value=""
                                                selected={!display.action || display.action.type == "filter"}
                                            >
                                                {$L.l3075}
                                            </option>
                                            {(board.pages?.length ?? 0) > 1 && (
                                                <option value="page" selected={display.action?.type == "page"}>
                                                    {$L.l3076}
                                                </option>
                                            )}
                                            <option value="url" selected={display.action?.type == "url"}>
                                                {$L.l3077}
                                            </option>
                                            <option value="none" selected={display.action?.type == "none"}>
                                                {$L.l3078}
                                            </option>
                                        </select>
                                        {display.action?.type == "page" && (
                                            <select
                                                class="vp:select vp:select-xs"
                                                onchange={(e: Event) =>
                                                    set("action", {
                                                        type: "page",
                                                        page: (e.target as HTMLSelectElement).value,
                                                    })
                                                }
                                            >
                                                {(board.pages ?? []).map((pg) => (
                                                    <option
                                                        value={pg.id}
                                                        selected={(display.action as any).page == pg.id}
                                                    >
                                                        {pg.name}
                                                    </option>
                                                ))}
                                            </select>
                                        )}
                                        {display.action?.type == "url" && (
                                            <input
                                                type="text"
                                                class="vp:input vp:input-xs"
                                                title={$L.l3079}
                                                value={(display.action as any).url}
                                                onchange={(e: Event) =>
                                                    set("action", {
                                                        type: "url",
                                                        url: (e.target as HTMLInputElement).value,
                                                    })
                                                }
                                            />
                                        )}
                                    </div>
                                </div>
                            )}
                            {isKPI && [
                                <label data-toggle-row>
                                    <span>{$L.l1145}</span>
                                    <input
                                        type="checkbox"
                                        class="vp:toggle vp:toggle-primary vp:toggle-sm"
                                        checked={display.compare !== false}
                                        onchange={(e: Event) => set("compare", (e.target as HTMLInputElement).checked)}
                                    />
                                </label>,
                                <div data-field>
                                    <span>{$L.l1146}</span>
                                    {Segmented(
                                        display.better ?? (option as any)?.compare?.betterWhen ?? "higher",
                                        [
                                            { id: "higher", label: $L.l1147 },
                                            { id: "lower", label: $L.l1148 },
                                        ],
                                        (id) => set("better", id),
                                    )}
                                </div>,
                                <div data-field>
                                    <span>{$L.l508}</span>
                                    {m(SymbolSelect, {
                                        target: widget.option,
                                        anchor: (
                                            <button
                                                class="vp:mask vp:grid vp:size-8! vp:cursor-pointer vp:place-items-center vp:mask-squircle vp:text-lg vp:hover:animate-pulse"
                                                style={`background-color:${option.color || (option.sign == "positive" ? "var(--color-success)" : "var(--color-primary)")}; color:white;`}
                                            >
                                                <i class={`${option.symbol || $A.icons.ui.trendingUp}`} />
                                            </button>
                                        ),
                                    })}
                                </div>,
                            ]}
                        </div>,
                    )}

                {/** Marks: size, shape, opacity and line style (Tableau's Marks card), drawn instantly */}
                {isChart &&
                    !isMap &&
                    MARK_TYPES.includes(type) &&
                    (() => {
                        const marks = (display.marks ??= {}),
                            setMark = <K extends keyof VPTypeBI.MarksDisplay>(
                                key: K,
                                value: VPTypeBI.MarksDisplay[K],
                            ) => {
                                marks[key] = value;
                                tryChartUpdate(widget);
                            },
                            pointed = ["line", "area", "combo", "scatter", "bubble", "radar"].includes(type),
                            lined = ["line", "area", "combo"].includes(type),
                            barred = ["bar", "combo"].includes(type),
                            sized = !["pie", "donut", "heatmap", "treemap", "sunburst"].includes(type);
                        return m(
                            Section,
                            { title: $L.l1305 },
                            <div data-display-grid data-map-style data-marks>
                                {sized && (
                                    <label data-field>
                                        <span>{$L.l1314}</span>
                                        <input
                                            type="range"
                                            class="vp:range vp:range-primary vp:range-xs"
                                            min="0.5"
                                            max="2"
                                            step="0.1"
                                            value={marks.size ?? 1}
                                            oninput={(e: Event) =>
                                                setMark("size", Number((e.target as HTMLInputElement).value))
                                            }
                                        />
                                    </label>
                                )}
                                {pointed && (
                                    <div data-field>
                                        <span>{$L.l1205}</span>
                                        <div data-map-shapes>
                                            {(
                                                [
                                                    "auto",
                                                    "circle",
                                                    "square",
                                                    "diamond",
                                                    "triangle",
                                                    ...(lined ? ["none"] : []),
                                                ] as const
                                            ).map((shape) => (
                                                <button
                                                    type="button"
                                                    title={MARK_SHAPE_LABELS[shape]}
                                                    aria-label={MARK_SHAPE_LABELS[shape]}
                                                    aria-pressed={(marks.shape ?? "auto") == shape ? "true" : "false"}
                                                    onclick={() =>
                                                        setMark("shape", shape as VPTypeBI.MarksDisplay["shape"])
                                                    }
                                                >
                                                    {shape == "auto" ? (
                                                        <small>A</small>
                                                    ) : shape == "none" ? (
                                                        <i class="vp:i-[tabler--line]" />
                                                    ) : (
                                                        m.trust(
                                                            shapeSvg(
                                                                {
                                                                    square: "square",
                                                                    diamond: "diamond",
                                                                    triangle: "triangle",
                                                                }[shape as string] ?? ("circle" as any),
                                                                7,
                                                                "currentColor",
                                                                "currentColor",
                                                                1,
                                                            ),
                                                        )
                                                    )}
                                                </button>
                                            ))}
                                        </div>
                                    </div>
                                )}
                                {lined && (
                                    <div data-field>
                                        <span>{$L.l1306}</span>
                                        {Segmented(
                                            marks.line ?? "auto",
                                            [
                                                { id: "auto", label: $L.l1150 },
                                                { id: "smooth", label: $L.l1307 },
                                                { id: "straight", label: $L.l1308 },
                                                { id: "step", label: $L.l1309 },
                                            ],
                                            (id) => setMark("line", id as VPTypeBI.MarksDisplay["line"]),
                                        )}
                                    </div>
                                )}
                                {barred && (
                                    <div data-field>
                                        <span>{$L.l1310}</span>
                                        {Segmented(
                                            marks.corners ?? "round",
                                            [
                                                { id: "round", label: $L.l1311 },
                                                { id: "square", label: $L.l1312 },
                                            ],
                                            (id) => setMark("corners", id as VPTypeBI.MarksDisplay["corners"]),
                                        )}
                                    </div>
                                )}
                                <label data-field>
                                    <span>{$L.l1210}</span>
                                    <input
                                        type="range"
                                        class="vp:range vp:range-primary vp:range-xs"
                                        min="0.2"
                                        max="1"
                                        step="0.05"
                                        value={marks.opacity ?? 1}
                                        oninput={(e: Event) =>
                                            setMark("opacity", Number((e.target as HTMLInputElement).value))
                                        }
                                    />
                                </label>
                                {Object.keys(marks).length > 0 && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:justify-self-start vp:btn-ghost vp:btn-xs"
                                        onclick={() => {
                                            display.marks = {};
                                            tryChartUpdate(widget);
                                        }}
                                    >
                                        <i class={$A.icons.ui.reload} />
                                        {$L.l1313}
                                    </button>
                                )}
                            </div>,
                        );
                    })()}

                {/** Map style: markers and basemap, drawn instantly */}
                {isMap &&
                    (() => {
                        const measures = (option as VPTypeData.MapView)?.measures ?? [],
                            mapDisplay = (display.map ??= {}),
                            style = mapStyle(mapDisplay, Math.max(1, measures.length), (option as VPTypeData.MapView)?.layer),
                            setMap = <K extends keyof VPTypeBI.MapDisplay>(key: K, value: VPTypeBI.MapDisplay[K]) => {
                                mapDisplay[key] = value;
                                m.redraw();
                            },
                            measureSelect = (value: number, key: "sizeBy" | "colorBy", none: string) => (
                                <select
                                    class="vp:select vp:select-xs"
                                    onchange={(e: Event) => setMap(key, Number((e.target as HTMLSelectElement).value))}
                                >
                                    <option value="-1" selected={value < 0}>
                                        {none}
                                    </option>
                                    {measures.map((measure, i) => (
                                        <option value={i} selected={value == i}>
                                            {measure.name}
                                        </option>
                                    ))}
                                </select>
                            );
                        return m(
                            Section,
                            { title: $L.l1204 },
                            <div data-display-grid data-map-style>
                                {/* signed colour measure: which side of zero is good */}
                                {(measures[style.colorBy]?.min ?? 0) < 0 &&
                                    (measures[style.colorBy]?.max ?? 0) > 0 &&
                                    GoodWhen(display, (v) => ((display.better = v), m.redraw()))}
                                {mapLayer == "points" && (
                                    <div data-field>
                                        <span>{$L.l1205}</span>
                                        <div data-map-shapes>
                                            {MAP_SHAPES.map((shape) => (
                                                <button
                                                    type="button"
                                                    title={shape}
                                                    aria-label={shape}
                                                    aria-pressed={style.shape == shape ? "true" : "false"}
                                                    onclick={() => setMap("shape", shape)}
                                                >
                                                    {m.trust(shapeSvg(shape, 7, "currentColor", "currentColor", 1))}
                                                </button>
                                            ))}
                                        </div>
                                    </div>
                                )}
                                {mapLayer != "regions" && (
                                    <label data-field>
                                        <span>{mapLayer == "flows" ? $L.l1233 : $L.l1206}</span>
                                        <input
                                            type="range"
                                            class="vp:range vp:range-primary vp:range-xs"
                                            min="0.5"
                                            max="2.5"
                                            step="0.1"
                                            value={style.size}
                                            oninput={(e: Event) =>
                                                setMap("size", Number((e.target as HTMLInputElement).value))
                                            }
                                        />
                                    </label>
                                )}
                                {measures.length > 0 && mapLayer != "regions" && (
                                    <label data-field>
                                        <span>{$L.l1207}</span>
                                        {measureSelect(style.sizeBy, "sizeBy", $L.l1209)}
                                    </label>
                                )}
                                {measures.length > 0 && (
                                    <label data-field>
                                        <span>{$L.l1208}</span>
                                        {measureSelect(style.colorBy, "colorBy", $L.l1209)}
                                    </label>
                                )}
                                <div data-field>
                                    <span>{$L.l1217}</span>
                                    <div data-map-ramps>
                                        {style.colorBy >= 0
                                            ? Object.entries(MAP_RAMPS).map(([id, ramp]) => (
                                                  <button
                                                      type="button"
                                                      title={id}
                                                      aria-label={id}
                                                      aria-pressed={style.color == id ? "true" : "false"}
                                                      style={`background:linear-gradient(90deg,${ramp.join(",")})`}
                                                      onclick={() => setMap("color", id)}
                                                  />
                                              ))
                                            : [...$U.color.palette(board.palette)]
                                                  .map((hex) => (
                                                      <button
                                                          type="button"
                                                          data-swatch
                                                          title={hex}
                                                          aria-label={hex}
                                                          aria-pressed={style.color == hex ? "true" : "false"}
                                                          style={`background:${hex}`}
                                                          onclick={() => setMap("color", hex)}
                                                      />
                                                  ))
                                                  .concat(
                                                      <span data-custom title={$L.l1218}>
                                                          {m(ColorPicker, {
                                                              value: style.color.startsWith("#")
                                                                  ? style.color
                                                                  : (MAP_RAMPS[style.color] ?? MAP_RAMPS.blue)[3],
                                                              palette: [...$U.color.palette(board.palette)],
                                                              title: $L.l1218,
                                                              onChange: (hex: string) => (setMap("color", hex), m.redraw()),
                                                          })}
                                                      </span>,
                                                  )}
                                    </div>
                                </div>
                                <label data-field>
                                    <span>{$L.l1210}</span>
                                    <input
                                        type="range"
                                        class="vp:range vp:range-primary vp:range-xs"
                                        min="0.2"
                                        max="1"
                                        step="0.05"
                                        value={style.opacity}
                                        oninput={(e: Event) =>
                                            setMap("opacity", Number((e.target as HTMLInputElement).value))
                                        }
                                    />
                                </label>
                                <label data-toggle-row>
                                    <span>{$L.l1211}</span>
                                    <input
                                        type="checkbox"
                                        class="vp:toggle vp:toggle-primary vp:toggle-sm"
                                        checked={style.labels}
                                        onchange={(e: Event) =>
                                            setMap("labels", (e.target as HTMLInputElement).checked)
                                        }
                                    />
                                </label>
                                {mapLayer == "regions" && (
                                    <label data-field>
                                        <span>{$L.l1247}</span>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) =>
                                                setMap("regionLevel", (e.target as HTMLSelectElement).value as any)
                                            }
                                        >
                                            {REGION_LEVELS.map((id) => (
                                                <option value={id} selected={style.regionLevel == id}>
                                                    {
                                                        {
                                                            auto: $L.l1248,
                                                            country: $L.l1249,
                                                            province: $L.l1304,
                                                            "us-state": $L.l1250,
                                                            "us-county": $L.l1251,
                                                            "us-zip": $L.l1252,
                                                        }[id]
                                                    }
                                                </option>
                                            ))}
                                        </select>
                                    </label>
                                )}
                                {mapLayer == "flows" && (
                                    <label data-field>
                                        <span>{$L.l1253}</span>
                                        <select
                                            class="vp:select vp:select-xs"
                                            onchange={(e: Event) =>
                                                setMap("top", Number((e.target as HTMLSelectElement).value))
                                            }
                                        >
                                            {[10, 20, 30, 50, 100, 0].map((n) => (
                                                <option value={n} selected={style.top == n}>
                                                    {n ? String(n) : $L.l1254}
                                                </option>
                                            ))}
                                        </select>
                                    </label>
                                )}
                                <div data-field>
                                    <span>{$L.l1212}</span>
                                    <select
                                        class="vp:select vp:select-xs"
                                        onchange={(e: Event) =>
                                            setMap(
                                                "basemap",
                                                (e.target as HTMLSelectElement).value as VPTypeBI.MapDisplay["basemap"],
                                            )
                                        }
                                    >
                                        {MAP_BASEMAPS.map((id) => (
                                            <option value={id} selected={style.basemap == id}>
                                                {
                                                    {
                                                        auto: $L.l1213,
                                                        light: $L.l1219,
                                                        muted: $L.l1214,
                                                        dark: $L.l1216,
                                                        navy: $L.l1220,
                                                        streets: $L.l1215,
                                                        terrain: $L.l1221,
                                                        satellite: $L.l3094,
                                                        ocean: $L.l3095,
                                                        none: $L.l3096,
                                                    }[id]
                                                }
                                            </option>
                                        ))}
                                    </select>
                                </div>
                                {/** Washout (Tableau's map washout): fades the background so the data reads first */}
                                <label data-field>
                                    <span>{$L.l3097}</span>
                                    <input
                                        type="range"
                                        class="vp:range vp:range-xs"
                                        min="0"
                                        max="0.9"
                                        step="0.1"
                                        value={style.washout}
                                        onchange={(e: Event) =>
                                            setMap("washout", Number((e.target as HTMLInputElement).value))
                                        }
                                    />
                                </label>
                                <label data-toggle-row>
                                    <span>{$L.l3098}</span>
                                    <input
                                        type="checkbox"
                                        class="vp:toggle vp:toggle-primary vp:toggle-sm"
                                        checked={style.placeNames}
                                        onchange={(e: Event) =>
                                            setMap("placeNames", (e.target as HTMLInputElement).checked)
                                        }
                                    />
                                </label>
                                {/** Density (heat) instead of marks: points layers only */}
                                {mapLayer == "points" && (
                                    <label data-toggle-row>
                                        <span>{$L.l3099}</span>
                                        <input
                                            type="checkbox"
                                            class="vp:toggle vp:toggle-primary vp:toggle-sm"
                                            checked={style.density}
                                            onchange={(e: Event) =>
                                                setMap("density", (e.target as HTMLInputElement).checked)
                                            }
                                        />
                                    </label>
                                )}
                            </div>,
                        );
                    })()}

                {/** Colors */}
                {isChart &&
                    !!series?.length &&
                    m(
                        Section,
                        { title: $L.l1129 },
                        // Tableau's Edit Colors: every value of the chart at once, kept by the board for all its charts
                        <button
                            type="button"
                            class="vp:btn vp:justify-self-start vp:btn-xs"
                            data-edit-colors-open
                            onclick={() =>
                                $U.dialog.open(BIEditColors, {
                                    board,
                                    widget,
                                    onApply: (touched: Array<any>) => {
                                        touched.forEach((w) => tryChartUpdate(w));
                                        m.redraw();
                                    },
                                })
                            }
                        >
                            <i class="vp:i-[hugeicons--colors]" />
                            {$L.l5459}
                        </button>,
                        series.some((item) => item?.custom) && (
                            <button
                                type="button"
                                class="vp:btn vp:justify-self-start vp:btn-ghost vp:btn-xs"
                                onclick={() => {
                                    series.forEach((item) => item && (item.custom = false));
                                    tryChartUpdate(widget);
                                }}
                            >
                                <i class="vp:i-[hugeicons--paint-board]" />
                                {$L.l1196}
                            </button>
                        ),
                        <div data-widget-colors>
                            {(
                                (isMap
                                    ? series
                                    : widget?._temp?.series?.map((name: string) =>
                                          series.find(({ id }) => id == name),
                                      )) as VPTypeBI.WidgetCommon["series"]
                            )?.map(
                                (item) =>
                                    item && (
                                        m(
                                            ColorPicker,
                                            {
                                                value: String(item.color ?? "#999999"),
                                                palette: [...$U.color.palette(board.palette)],
                                                onChange: (hex: string) => {
                                                    item.color = hex;
                                                    item.rgb = $U.color.hexToRgbRaw(item.color);
                                                    // picked: kept when the board's palette changes, and after reload
                                                    item.custom = true;
                                                    tryChartUpdate(widget);
                                                    m.redraw();
                                                },
                                                label: String(
                                                    ((widget as any).view?.dataset?.dimensions ?? []).find(
                                                        (d: any) => d?.name == item.name || d?.name == item.id,
                                                    )?.displayName ??
                                                        item.name ??
                                                        "",
                                                ),
                                            },
                                        )
                                    ),
                            )}
                        </div>,
                    )}

                {/** How it's calculated */}
                {!isHTML && Definitions(widget) && m(Section, { title: $L.l1130 }, Definitions(widget))}

                {/** Ask AI to change this widget */}
                {!isHTML &&
                    apply &&
                    m(
                        Section,
                        { title: $L.l1131 },
                        <div class="BIWidgetAsk">
                            <textarea
                                class="vp:textarea vp:w-full vp:textarea-sm"
                                rows={2}
                                placeholder={$L.l1132}
                                value={widget.instruction ?? ""}
                                oninput={(e: Event) => (widget.instruction = (e.target as HTMLTextAreaElement).value)}
                                onkeydown={(e: KeyboardEvent) => {
                                    // a block, not an expression: a handler returning false cancels the keystroke in Mithril
                                    if (e.key == "Enter" && (e.metaKey || e.ctrlKey) && widget.instruction?.trim())
                                        apply();
                                }}
                            />
                            <small data-ask-hint>{$L.l1223}</small>
                        </div>,
                    )}
            </div>
        );
    },
};
