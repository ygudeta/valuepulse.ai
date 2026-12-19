import "gridstack/dist/gridstack.min.css";
import { GridStack } from "gridstack";
import * as Marked from "marked";
import DOMPurify from "dompurify";
import m from "mithril";
import { valueColors } from "@modules/bi/BIEditColors";
import { DataStaleBadge, productIdsOf } from "@elements/DataFreshness";
import { KpiCompare,KpiEmptyNote, KpiError, KpiSkeleton, kpiChangeWords, kpiMissing } from "@elements/KpiStates";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { ruleIcon, ruleText } from "@core/boardRules";
import { chartRules, chartRuleSentences, displayBefore, effectiveFormat, goalInDataUnits, isTimeAxis, syncBoardParams } from "@core/chartDisplay";
import { widgetsOnPage } from "@modules/bi/BIBoardPages";
import {
    linkFor,
    markAction,
    marksReachable,
    norm,
    rowSelected,
    selectedRows,
    withMarkSelection,
    type MarkPick,
    type WidgetSelection,
} from "@modules/bi/biSelection";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { MapBoard } from "@elements/MapBoard";
import { SeatMap } from "@elements/SeatMap";
import { EditorText } from "@elements/EditorText";
import { ChartBoard } from "@elements/ChartBoard";
import { ExpanderPanel } from "@elements/ExpanderPanel";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIWidgetProfile } from "@modules/bi/BIWidgetProfile";
import { BIWidgetOptions } from "@modules/bi/BIWidgetOptions";
import { drillActive, drillBar, drillKey, drillOption, onDrillMark, restoreDrill, setDrillContext } from "@modules/bi/BIDrill";
import { mayShowQuery, widgetNumber, widgetProvenance } from "@modules/bi/BIWidgetSource";
import { isMeasureColumn } from "@modules/aichats/TraceableNumber";
import { tableCell } from "@modules/bi/tableRules";
import { prepareChartView, tableCellText, widgetHtmlMarkup } from "@modules/bi/BIWidgetTools";

const SkeletonBIWidget: m.Component<{ widget: VPTypeBI.WidgetCompound }> = {
    view: ({
        attrs: {
            widget: { name, grid, type },
        },
    }) => (
        <div class="grid-stack-item" gs-w={grid.w} gs-h={grid.h} gs-x={grid.x} gs-y={grid.y}>
            <div class="grid-stack-item-content vp:bg-base-100/80!">
                <div data-widget-wrapper>
                    <div class="vp:flex vp:justify-between vp:gap-4">
                        {name ? (
                            <p class="vp:sh-row-profile">{name}</p>
                        ) : (
                            <p class="vp:my-1 vp:h-4 vp:skeleton" style={`width:${$U.random.between(50, 80)}%`}></p>
                        )}
                        <button class="vp:size-7 vp:skeleton"></button>
                    </div>
                    {type == "kpi" ? (
                        m(KpiSkeleton)
                    ) : (
                        <span class="vp:mt-3 vp:block vp:min-h-12 vp:grow vp:skeleton vp:rounded-lg" />
                    )}
                </div>
            </div>
        </div>
    ),
};

export interface BIWidgetsGrid {
    board: VPTypeBI.BoardFull;
    hub?: VPTypeApp.HubInstance;
    session?: string;
    mode?: "view" | "edit";
    active?: string;
    busy?: boolean;
    disabled?: boolean;
    skeleton?: boolean;
    /** the board's queries are still running: a KPI with no saved value yet shows the skeleton */
    loading?: boolean;
    /** the last data run failed: KPI cards show the error with a retry instead of a value for other filters */
    failed?: boolean;
    onRetry?: () => void;
    className?: string;
    actions?: {
        add?: (widget: VPTypeBI.WidgetCompound) => void;
        edit?: (widget: VPTypeBI.WidgetCompound) => void;
        select?: (widget: VPTypeBI.WidgetCompound) => void;
        delete?: (widget: VPTypeBI.WidgetCompound) => void;
    };
    /** Click on a bar / slice / cell: the category clicked, for filtering the board by it. */
    onPick?: (widget: VPTypeBI.WidgetCompound, pick: ChartPick | Array<ChartPick>, additive?: boolean) => boolean | void;
    /** What this widget has selected (its marks dim around it) and the notes for selections it cannot apply. */
    selection?: (widget: VPTypeBI.WidgetCompound) => WidgetSelection;
    notes?: (widget: VPTypeBI.WidgetCompound) => Array<string>;
    /** Escape on a widget: clear the selection made there. */
    onClear?: (widget: VPTypeBI.WidgetCompound) => void;
    /** a widget's "go to page" click action */
    onPage?: (page: string) => void;
    /** Page (tab) shown; the grid holds only that page's widgets. Remount the grid when it changes. */
    page?: string;
    /** the filter values the viewer has on screen (listed in a number's source popover) */
    filters?: Record<string, any>;
    /** shown instead of the default "No widgets" notice (the builder's start and building states) */
    empty?: m.Children;
}

export type ChartPick = MarkPick;

/**
 * The board redraws its widgets after a selection (new data), which would drop the keyboard focus: the mark that was
 * activated is remembered and takes focus again when its widget is drawn.
 */
let keepFocus: string | null = null;
const markKey = (widget: VPTypeBI.WidgetCompound, picks: Array<ChartPick>) =>
        `${widget.id}|${picks.map((p) => `${p.dimension}=${p.value}`).join("&")}`,
    regainFocus = (dom: Element, key: string) => {
        if (keepFocus != key) return;
        keepFocus = null;
        (dom as HTMLElement).focus?.({ preventScroll: true });
    };

/** Ctrl (or Cmd on a Mac) adds to the selection instead of replacing it. */
const additiveKey = (e?: { ctrlKey?: boolean; metaKey?: boolean } | null) => !!(e?.ctrlKey || e?.metaKey);

/**
 * What a mark does when clicked or activated from the keyboard, per the widget's "When a mark is clicked" setting:
 * filter the board (the default), go to a page, open a link with the clicked value, or nothing.
 */
const runMarkAction = (
    widget: VPTypeBI.WidgetCompound,
    picks: Array<ChartPick>,
    additive: boolean,
    on: { onPick?: BIWidgetsGrid["onPick"]; onPage?: BIWidgetsGrid["onPage"] },
) => {
    const action = markAction(widget),
        a = widget.display?.action as any;
    if (action == "none" || !picks.length) return;
    if (action == "page") return a?.page && on.onPage?.(a.page);
    if (action == "url") {
        const url = linkFor(widget, picks[0]!.value);
        url && window.open(url, "_blank", "noopener");
        return;
    }
    on.onPick?.(widget, picks, additive);
};

/** Once the chart has drawn, selects the marks the viewer picked (the outline); the rest stays dimmed. */
const dimMarks = (_widget: any, chart: any, selection: WidgetSelection) => {
    if (!chart || !selection.length) return;
    const once = () => {
        chart.off("finished", once);
        const opt = chart.getOption?.() as any,
            dataIndex = selectedRows(opt, selection);
        if (!dataIndex.length) return;
        ((opt?.series ?? []) as Array<any>).forEach((_s, seriesIndex) =>
            chart.dispatchAction({ type: "select", seriesIndex, dataIndex }),
        );
    };
    chart.on("finished", once);
};

/** A table row's picks: every cell with a value; the board's filters decide which columns count (see resolvePick). */
const rowPicks = (widget: VPTypeBI.WidgetCompound, row: Array<unknown>): Array<ChartPick> => {
    const columns = ((widget as any).option?.columns ?? []) as Array<string>;
    return columns.flatMap((name, c) =>
        row[c] === null || row[c] === undefined || row[c] === ""
            ? []
            : [{ dimension: String(name), value: String(row[c]), exact: typeof row[c] == "number" }],
    );
};

/** The marks a chart draws, as the picks a click on each would make (a heatmap cell has two columns). */
export const marksOf = (widget: VPTypeBI.WidgetCompound, limit = 60): Array<Array<ChartPick>> => {
    const ds = (widget as any).view?.dataset,
        dims = (ds?.dimensions ?? []) as Array<any>,
        source = (ds?.source ?? []) as Array<Array<any>>;
    if (!dims.length || !source.length || dims[0]?.type == "time") return [];
    const cols = widget.type == "heatmap" ? [0, 1] : [0],
        pick = (row: Array<any>, c: number): ChartPick => ({
            dimension: dims[c]?.name,
            displayName: dims[c]?.displayName,
            value: String(row[c] ?? ""),
        }),
        seen = new Set<string>(),
        marks: Array<Array<ChartPick>> = [];
    for (const row of source) {
        const picks = cols.map((c) => pick(row, c)).filter((p) => p.dimension && p.value !== "");
        const key = picks.map((p) => p.value).join("\u0001");
        if (picks.length != cols.length || seen.has(key)) continue;
        seen.add(key);
        marks.push(picks);
        if (marks.length >= limit) break;
    }
    return marks;
};

/**
 * Tooltip that also shows the hovered category in the board's other widgets (Tableau's viz in tooltip, from data
 * already in the browser): hovering "Ferrari" in one chart lists Ferrari's values from the others.
 */
/** The chart's option with the board tooltip, when other widgets share its categories (part of the option itself, so a
 * later full setOption or theme redraw keeps it). */
const withBoardTooltip = (option: any, board: VPTypeBI.BoardFull, widget: VPTypeBI.WidgetCompound) => {
    const tip = boardTooltip(board, widget);
    if (tip && option) option.tooltip = { ...(option.tooltip ?? {}), formatter: tip };
    return option;
};

export const boardTooltip = (board: VPTypeBI.BoardFull, self: VPTypeBI.WidgetCompound) => {
    const sources = (board.widgets ?? [])
        .filter((w) => w !== self && (w as any).view?.dataset?.source?.length)
        .map((w) => ({ w, ds: (w as any).view.dataset }));
    const own = new Set(((self as any).view?.dataset?.source ?? []).map((r: any) => String(r?.[0])));
    const shared = sources.filter(({ ds }) => ds.source.some((r: any) => own.has(String(r?.[0]))));
    if (!shared.length) return null;
    const fmt = (v: any, format?: string) => String($U.number.formatted(Number(v), format) ?? v);
    return (params: any) => {
        const list = Array.isArray(params) ? params : [params],
            name = String(list[0]?.name ?? "");
        const lines = list
            .filter((p: any) => p?.seriesName && !/^(Trend|Forecast|What-if)/.test(p.seriesName))
            .map((p: any) => {
                const i = p.encode?.y?.[0] ?? p.encode?.x?.[0] ?? 1;
                const v = Array.isArray(p.value) ? p.value[i] : p.value;
                const format = ((self as any).view?.dataset?.dimensions ?? [])[i]?.format;
                return `${p.marker ?? ""}${p.seriesName}: <b>${v == null ? "—" : fmt(v, format)}</b>${p.percent != null ? ` (${p.percent}%)` : ""}`;
            });
        const elsewhere = shared
            .map(({ w, ds }) => {
                const row = ds.source.find((r: any) => String(r?.[0]) == name);
                if (!row) return null;
                const d = ds.dimensions?.[1];
                return `${w.name}: <b>${fmt(row[1], d?.format)}</b>`;
            })
            .filter(Boolean)
            .slice(0, 4);
        return (
            `<b>${name}</b><br>${lines.join("<br>")}` +
            (elsewhere.length
                ? `<div style="margin-top:6px;padding-top:4px;border-top:1px solid rgba(128,128,128,.25);font-size:11px;opacity:.75">${$L.l3086}</div><div style="font-size:12px">${elsewhere.join("<br>")}</div>`
                : "")
        );
    };
};

/** The date levels a time chart can be drilled to: finer than the data's own level can't be made up. */

export const grainsOf = (widget: VPTypeBI.WidgetCompound) => {
    if (!["line", "area", "bar", "combo"].includes(widget.type)) return [];
    const rows = ((widget as any).view?.dataset?.source ?? []) as Array<Array<any>>;
    const dates = rows.map((r) => String(r?.[0] ?? "")).filter((l) => /^\d{4}-\d{2}-\d{2}/.test(l));
    if (dates.length < 3 || dates.length != rows.length) return [];
    const monthly = dates.every((l) => l.slice(8, 10) == "01");
    const levels = monthly ? ["month", "quarter", "year"] : ["day", "week", "month", "quarter", "year"];
    const label: Record<string, string> = {
        auto: $L.l1852,
        day: $L.l1718,
        week: $L.l3082,
        month: $L.l3083,
        quarter: $L.l3084,
        year: $L.l3085,
    };
    return ["auto", ...levels].map((id) => ({ id, label: label[id]! }));
};

/**
 * Status line (Tableau's status bar): how many marks the widget draws and the total (or average, for rates) of its
 * first measure, so a reader can check a chart against a number they know.
 */
export const statusLine = (widget: VPTypeBI.WidgetCompound): string | null => {
    const option = widget.option as any;
    if (widget.type == "map") {
        const v = option as VPTypeData.MapView;
        if (v?.layer == "regions") return v.regions?.length ? $L.l1319.replace("%n%", String(v.regions.length)) : null;
        if (v?.layer == "flows") return v.flows?.length ? $L.l1320.replace("%n%", String(v.flows.length)) : null;
        const n = (v?.static ?? []).filter((p: any) => !p?.endpoint).length;
        return n ? $L.l1321.replace("%n%", String(n)) : null;
    }
    if (widget.type == "table") {
        const rows = option?.rows?.length ?? 0,
            cols = option?.columns?.length ?? 0;
        return rows ? $L.l1318.replace("%r%", String(rows)).replace("%c%", String(cols)) : null;
    }
    const full = (widget as any).view as VPTypeData.ChartView | undefined;
    if (!full?.dataset?.source?.length) return null;
    const view = displayBefore(full, widget.display) as any,
        all = full.dataset.source.length,
        rows = view.dataset.source as Array<Array<any>>,
        // a heatmap's two first columns are both categories (day, hour): its measure is the last one
        col = widget.type == "heatmap" ? Math.max(1, (view.dataset.dimensions?.length ?? 2) - 1) : 1,
        measure = view.dataset.dimensions?.[col],
        name = String(measure?.displayName ?? measure?.name ?? ""),
        // forecast and trend rows leave the measure empty: they are not marks of the data
        values = rows
            .filter((r) => r?.[col] != null && r?.[col] !== "")
            .map((r) => Number(r[col]))
            .filter((n) => !isNaN(n)),
        shown = rows.length < all && !isTimeAxis(full.dataset) ? `${rows.length} / ${all}` : String(rows.length),
        marks = $L.l1315.replace("%n%", shown);
    if (!measure || !values.length) return marks;
    const format = String(measure?.format ?? ""),
        // rates and signed differences (vs target, vs average) average; a sum of them means nothing
        rate =
            format.startsWith("percent") ||
            values.some((v) => v < 0) ||
            /avg|average|rate|ratio|pct|percent|per_|_per|_vs_|variance|delta/i.test(String(measure?.name)),
        value = rate ? values.reduce((a, b) => a + b, 0) / values.length : values.reduce((a, b) => a + b, 0);
    return `${marks} · ${rate ? $L.l1317 : $L.l1316} ${name} ${$U.number.formatted(value, measure?.format)}`;
};

/** The widget's comparison, with the "better when" the user set in the widget editor. */
const kpiCompareOf = (widget: VPTypeBI.WidgetCompound) => {
    const compare = (widget.option as any)?.compare;
    return compare && widget.display?.better ? { ...compare, betterWhen: widget.display.better } : compare;
};

/** The card as one sentence for a screen reader: it says up or down only when the card shows that arrow. */
export const widgetKpiSentence = (widget: VPTypeBI.WidgetCompound): string => {
    const option = widget.option as any,
        value = $U.number.kpi(option.value, effectiveFormat(option.format, widget.display, [Number(option.value)])),
        word = (direction?: string) =>
            direction == "up" ? $L.l6786.toLowerCase() : direction == "down" ? $L.l6787.toLowerCase() : "";
    let change = "";
    if (kpiMissing(option.value)) change = $L.l6788;
    else if (!option.compare) change = word(option.trend);
    else if (widget.display?.compare !== false) change = kpiChangeWords(kpiCompareOf(widget), option.format);
    return $U.number.kpiSentence(widget.name, value, "", change);
};

/** Progress to the goal set in the widget editor: "92% of goal (85%)", green once reached (or under, for "lower"). */
const KpiGoal = (value: any, format: string | undefined, display?: VPTypeBI.WidgetDisplay) => {
    const raw = Number(value);
    if (display?.goal === null || display?.goal === undefined || isNaN(raw)) return null;
    const goal = goalInDataUnits(Number(display.goal), format),
        lower = display.better == "lower",
        met = lower ? raw <= goal : raw >= goal,
        share = goal ? Math.max(0, Math.min(1, raw / goal)) : 0;
    return (
        <small data-kpi-goal={met ? "met" : "short"}>
            <span data-bar>
                <span style={`width:${(lower ? (raw ? Math.min(1, goal / raw) : 1) : share) * 100}%`} />
            </span>
            <span>
                {(met ? $L.l1123 : $L.l1124).replace(
                    "%goal%",
                    String($U.number.formatted(goal, effectiveFormat(format, display, [goal]))),
                )}
            </span>
        </small>
    );
};

/**
 * What the colour rules did to a chart, in words: each rule's icon and text with how many marks it matched, and a
 * screen-reader list of the ruled marks ("Revenue 12% below target, West"). Colour is never the only signal (A26).
 */
export const ruleLegend = (widget: VPTypeBI.WidgetCompound) => {
    const display = widget.display,
        full = (widget as any).view as VPTypeData.ChartView | undefined;
    if (!display?.rules?.length || !full?.dataset?.source?.length) return null;
    const view = displayBefore(full, display) as any,
        { out, find } = chartRules(view.dataset, display);
    if (!out.length) return null;
    const total = view.dataset.source.length,
        fmt = (v: any, f?: string | null) => $U.number.formatted(v, f ?? undefined),
        sentences = chartRuleSentences(view.dataset, display, fmt);
    return (
        <div data-rule-legend>
            <ul>
                {out.map(({ rule, col }) => (
                    <li data-tone={rule.tone}>
                        <span aria-hidden="true">{ruleIcon(rule)}</span> {ruleText(rule)}{" "}
                        <small>
                            {String(
                                (view.dataset.source as Array<any>).filter((_: any, i: number) => find(col, i) === rule)
                                    .length,
                            )}
                            {" / "}
                            {String(total)}
                        </small>
                    </li>
                ))}
            </ul>
            <ul class="vp:sr-only" data-rule-sentences>
                {sentences.slice(0, 20).map((s) => (
                    <li>{s}</li>
                ))}
            </ul>
        </div>
    );
};

/** Columns whose every value is a number (1,325 · 83.9% · $1.2K · -4): right-aligned so the digits line up. */
const NUMERIC = /^[-+−]?[$€£]?\s?\d[\d,.]*\s?(%|[KMBkmb]|pts)?$/,
    numericCache = new WeakMap<object, Array<boolean>>(),
    numericColumns = (rows?: Array<Array<any>>) => {
        if (!rows?.length) return [];
        const cached = numericCache.get(rows);
        if (cached) return cached;
        const width = Math.max(...rows.map((r) => r?.length ?? 0)),
            result = Array.from({ length: width }, (_, c) => {
                const values = rows.map((r) => String(r?.[c] ?? "").trim()).filter((v) => v !== "");
                return values.length > 0 && values.every((v) => NUMERIC.test(v));
            });
        numericCache.set(rows, result);
        return result;
    };

const NOOB = {},
    setSafeWidget = (widget: VPTypeBI.WidgetCommon, type?: string, isNew?: boolean) => {
        //Confirm upper series holder exists
        widget.series = widget.series ?? [];
        //Initialize _temp holder
        widget._temp = widget._temp ?? {
            new: isNew,
            series: [], //Current series ids
            option: widget.option,
            type: type || widget.type,
            chart: null,
            stash: null,
            lastGrid: null,
            lastSeries: null,
            lastChart: null,
            updating: false,
            editorHTML: null,
            editorState: null,
            queryHistory: [],
            queryResult: { key: "", table: null },
            ...(widget._temp || {}),
        };
    };

export const BIWidgetsGrid: m.ClosureComponent<BIWidgetsGrid> = ({
    attrs: { actions, board, mode = "view", skeleton, hub, session, onPick, onPage, page, selection, notes, onClear },
}) => {
    const shown = () => (syncBoardParams(board), skeleton ? (board.widgets ?? []) : widgetsOnPage(board, page));
    let gridInstance: null | GridStack,
        widgetsRemoved = [] as Array<string>;
    const isModeView = mode == "view",
        colorStore: VPTypeApp.ColorStore = { stop: 0 },
        widgetsElements = new Map() as Map<string, HTMLElement>,
        widgetsWeakMap = new WeakMap() as WeakMap<object, VPTypeBI.WidgetCompound>,
        syncWidgets = () => {
            const widgetsSaved = board.widgets?.filter((widget) => !widget?._temp?.new);
            if (session && hub?.connected && widgetsSaved?.length) {
                hub.connection?.invoke(
                    $V.api.hub.methods.widgetSync,
                    session,
                    widgetsSaved?.map(({ id, grid }) => ({ id, grid })),
                    widgetsRemoved,
                );
            }
            widgetsSaved?.length && console.log("syncWidgets", Math.random());
            widgetsRemoved.length = 0;
        };
    board._temp = {
        batchRemove: (ids: Array<string>) => {
            gridInstance?.batchUpdate();
            for (const id of ids) {
                const dom = widgetsElements.get(id);
                dom && (dom as any).gridstackNode && gridInstance?.removeWidget(dom, false);
            }
            gridInstance?.batchUpdate(false);
        },
    };
    return {
        onremove: () => gridInstance?.destroy(false),
        oncreate: ({ dom, attrs }) => {
            // a drilled link: every drilled widget in the address goes back to the level it was left at
            if (!skeleton && mode == "view") {
                setDrillContext(board, attrs.filters);
                restoreDrill(board, board.widgets ?? []);
            }
            gridInstance = GridStack.init(
                {
                    margin: "0.625rem",
                    cellHeight: "5rem",
                    resizable: { handles: "n,e,w,s,se,sw,nw,ne" },
                    alwaysShowResizeHandle: false,
                    columnOpts: {
                        layout: "move",
                        breakpoints: [
                            { w: 900, c: 1 },
                            { w: 1200, c: 12 },
                        ],
                    },
                    column: 12,
                    acceptWidgets: true,
                    draggable: {
                        cancel: "[data-widget-content], [data-expander-full], .vp\\:sh-row-profile",
                    },
                },
                dom as HTMLElement,
            );
            //Listen node change
            gridInstance.on("change", (_, nodes) => {
                if (skeleton || !board.widgets?.length) return;
                //Set new widget size & position
                nodes.forEach(({ el, x, y, w, h }) => {
                    const widget = widgetsWeakMap.get(el || NOOB);
                    widget && Object.assign(widget.grid, { x, y, w, h });
                });
                //Update BI Board to server or do any actions
                widgetsRemoved.length || syncWidgets();
                console.log("widgets changed: board", board);
            });
            //Listen node remove
            gridInstance.on("removed", (_, nodes) => {
                if (skeleton) return;
                nodes.forEach(({ el }) => {
                    if (gridInstance?.el.contains(el as HTMLElement)) {
                        const widget = widgetsWeakMap.get(el || NOOB);
                        widget && widgetsRemoved.push(widget.id);
                    }
                });
                widgetsRemoved.length && console.log("widgets removed", widgetsRemoved);
                widgetsRemoved.length && syncWidgets();
            });
            //Listen node dropin
            gridInstance.on("dropped", (_, __, newNode) => {
                if (skeleton) return;
                if (newNode.el) {
                    const type = "kpi",
                        { w = 0, h = 0, x = 0, y = 0 } = newNode,
                        newWidget = {
                            type,
                            id: $U.random.id(),
                            name: $L.l471 + " - " + $U.date.local(new Date(), "longtime"),
                            grid: { w, h, x, y },
                            option: { value: "" },
                            // dropped on the page being shown (none on a single-page board)
                            page: board.pages?.length ? (page ?? board.pages[0].id) : undefined,
                        } as any;
                    setSafeWidget(newWidget, type, true);
                    gridInstance?.removeWidget(newNode.el);
                    board.widgets?.push(newWidget);
                    m.redraw();
                    actions?.edit?.(newWidget);
                    console.log("widget dropped: board", board);
                }
            });
            //Setup the external items to be draggable into the grid
            GridStack.setupDragIn(
                ".new-widget",
                {
                    appendTo: "body",
                    cancel: "",
                    helper: (element) => {
                        const clone = element.cloneNode(true) as HTMLElement;
                        clone.style.background = "var(--color-success)";
                        return clone;
                    },
                },
                //[{ w: 3, h: 2 }],
            );
            isModeView && gridInstance.setStatic(true);
        },
        view: ({ attrs: { busy, active, disabled, className = "", empty, filters, loading, failed, onRetry } }) => {
            // the board's palette; entity -> colour slots are shared by every chart of the board
            colorStore.palette = board.palette;
            colorStore.fixed = valueColors(board);
            setDrillContext(board, filters);
            return (
                <fieldset
                    disabled={disabled}
                    class={`BIWidgetsGrid grid-stack ${className}`.trim()}
                    data-widgets-mode={mode}
                >
                    {/** Empty Notice */}
                    {!isModeView && !shown().length && empty}
                    {!isModeView && !shown().length && !empty && (
                        <div class="vp:sh-empty-notice vp:max-w-86 vp:scale-90">
                            <i class={$A.icons.ui.widget} />
                            <span>
                                {$U.text.supplant($L.l619, {
                                    br: <br />,
                                    widget: (
                                        <b class="vp:rounded-md vp:border vp:border-base-content/7 vp:bg-base-100/50 vp:px-1.5 vp:py-0.5 vp:text-base-content">
                                            {$L.l280}
                                        </b>
                                    ),
                                })}
                            </span>
                        </div>
                    )}
                    {shown().map((widget, index) => {
                        if (skeleton) return m(SkeletonBIWidget, { widget });
                        setSafeWidget(widget);
                        let colorKPI = "";
                        const { id, type, grid, option } = widget,
                            profile = m(BIWidgetProfile, { entity: widget, profile: { avatar: false, mini: true } }),
                            isMap = type == "map",
                            isKPI = type == "kpi",
                            isHTML = type == "html",
                            isTable = type == "table",
                            isChart = $U.data.isChart(type),
                            isEditActive = !isModeView && active == id,
                            // text widgets are written by owners and by the generator: never run scripts or handlers from them
                            htmlValue = isHTML
                                ? DOMPurify.sanitize(
                                      Marked.parse(widgetHtmlMarkup(widget, isEditActive), { async: false }),
                                      {
                                          ADD_ATTR: ["target"],
                                      },
                                  )
                                : "";
                        if (isKPI) {
                            colorKPI =
                                {
                                    positive: " vp:text-success",
                                    negative: " vp:text-error",
                                }[option.sign as string] || "";
                        }
                        const hasQuery = !!((widget as any).query || (widget as any).queryTemplate),
                            kpiState = !isKPI
                                ? ""
                                : widget._temp?.updating || busy || (loading && hasQuery && kpiMissing(option.value))
                                  ? "loading"
                                  : failed && hasQuery
                                    ? "error"
                                    : "";
                        isChart && prepareChartView(widget);
                        // a table's cells share one provenance, built once per render
                        let tableProv: VPTypeAIChats.Provenance | undefined;
                        const tableProvenance = () => (tableProv ??= widgetProvenance(widget, board, filters, !mayShowQuery(board, widget)));
                        return (
                            <div
                                key={id}
                                gs-w={grid.w}
                                gs-h={grid.h}
                                gs-x={grid.x}
                                gs-y={grid.y}
                                class="grid-stack-item"
                                oncreate={({ dom }) => {
                                    widget._temp.new && gridInstance?.makeWidget(dom as HTMLElement);
                                    widgetsWeakMap.set(dom, widget);
                                    widgetsElements.set(widget.id, dom as HTMLElement);
                                }}
                            >
                                <div
                                    class="grid-stack-item-content"
                                    data-widget-active={isEditActive}
                                    data-widget-htmledit={isHTML && isEditActive}
                                    data-widget-type={type}
                                    onclick={() => actions?.select?.(widget)}
                                >
                                    {m(
                                        ExpanderPanel,
                                        { nomax: isKPI },
                                        <div
                                            data-widget-wrapper
                                            class={
                                                // a KPI shows the shared card skeleton instead of a greyed copy
                                                !isKPI && (widget._temp?.updating || busy)
                                                    ? "vp:pointer-events-none vp:skeleton vp:grayscale"
                                                    : undefined
                                            }
                                        >
                                            {/** Top Header */}
                                            <div data-widget-header>
                                                {/* Symbol & Name */}
                                                {/* KPI: label on the left, tinted symbol on the right (options follow) */}
                                                {isKPI ? (
                                                    <>
                                                        <span data-kpi-label>{widget.name}</span>
                                                        <span
                                                            data-kpi-symbol
                                                            style={`--kpi:${option.color || (option.sign == "positive" ? "var(--color-success)" : "var(--color-primary)")};`}
                                                        >
                                                            <i class={option.symbol || $A.icons.ui.trendingUp} />
                                                        </span>
                                                    </>
                                                ) : isHTML ? (
                                                    // a text widget's content is its own heading: no automatic title
                                                    <span data-widget-html-spacer />
                                                ) : (
                                                    profile
                                                )}
                                                {/** Widget Options */}
                                                {m(BIWidgetOptions, {
                                                    entity: widget,
                                                    board,
                                                    index,
                                                    busy,
                                                    actions,
                                                    omit: isModeView
                                                        ? ["modify", "remove"]
                                                        : widget._temp?.new
                                                          ? ["aichat"]
                                                          : undefined,
                                                })}
                                                {/* Move Widget */}
                                                {isModeView ||
                                                    m(FloatingPopper, {
                                                        options: { mode: "tooltip" },
                                                        anchor: (
                                                            <i
                                                                data-widget-move
                                                                class={`${$A.icons.ui.handMove} vp:shrink-0 vp:cursor-grab vp:text-sm vp:hover:text-primary vp:active:text-primary`}
                                                            />
                                                        ),
                                                        content: $L.l620,
                                                    })}
                                            </div>
                                            {/** What the data shows (written by the dashboard analyst) */}
                                            {!isKPI && (widget as any).insight && widget.display?.insight !== false && (
                                                <p data-widget-insight>{(widget as any).insight}</p>
                                            )}
                                            {/** Drill down: breadcrumb, next level and the clicked mark's menu */}
                                            {isChart && drillBar(widget)}
                                            {/** Widget Content */}
                                            <div data-widget-content>
                                                {/** KPI */}
                                                {kpiState == "loading" && m(KpiSkeleton)}
                                                {kpiState == "error" && m(KpiError, { onretry: () => onRetry?.() })}
                                                {isKPI && !kpiState && (
                                                    <div
                                                        data-widget-kpi
                                                        data-kpi-card
                                                        role="group"
                                                        aria-label={widgetKpiSentence(widget)}
                                                    >
                                                        {isModeView && m(DataStaleBadge, { products: productIdsOf(board.sources as any), compact: true })}
                                                        <div data-kpi-value>
                                                            {(() => {
                                                                const shown = $U.number.kpi(
                                                                    option.value as any,
                                                                    effectiveFormat(
                                                                        (option as any).format,
                                                                        widget.display,
                                                                        [Number(option.value)],
                                                                    ),
                                                                );
                                                                // hover, focus or tap: where this number comes from (a missing value has no source)
                                                                return shown == "—" ? (
                                                                    <b>{shown}</b>
                                                                ) : (
                                                                    widgetNumber(widget, board, shown, <b>{shown}</b>, widgetProvenance(widget, board, filters, !mayShowQuery(board, widget)))
                                                                );
                                                            })()}
                                                            {/* a data-backed comparison replaces the model's guessed trend arrow */}
                                                            {!(option as any).compare &&
                                                                ({
                                                                    up: (
                                                                        <i
                                                                            class={`${$A.icons.ui.trendingUp} ${colorKPI}`}
                                                                        />
                                                                    ),
                                                                    down: (
                                                                        <i
                                                                            class={`${$A.icons.ui.trendingDown} ${colorKPI}`}
                                                                        />
                                                                    ),
                                                                }[option.trend as string] ||
                                                                    "")}
                                                            {widget.display?.compare !== false &&
                                                                !kpiMissing(option.value) &&
                                                                KpiCompare(kpiCompareOf(widget), (option as any).format)}
                                                            {kpiMissing(option.value) && m(KpiEmptyNote)}
                                                            {KpiGoal(
                                                                option.value,
                                                                (option as any).format,
                                                                widget.display,
                                                            )}
                                                        </div>
                                                    </div>
                                                )}
                                                {/** Map */}
                                                {type == "seatmap" &&
                                                    m(SeatMap, {
                                                        option: option as any,
                                                        display: widget.display?.seat,
                                                        onChange: (seat) => ((widget.display ??= {}).seat = seat),
                                                    })}
                                                {isMap &&
                                                    m(MapBoard, {
                                                        option: option as VPTypeBI.WidgetMap["option"],
                                                        // the widget's "better when" decides which side of zero is good
                                                        display: widget.display?.better
                                                            ? {
                                                                  ...(widget.display?.map ?? {}),
                                                                  better: widget.display.better,
                                                              }
                                                            : widget.display?.map,
                                                        // drill-down: a region click filters the board by that region
                                                        onPick:
                                                            onPick && (option as VPTypeData.MapView)?.dimension
                                                                ? (value: string) =>
                                                                      onPick(widget, {
                                                                          dimension: (option as VPTypeData.MapView)
                                                                              .dimension!,
                                                                          value,
                                                                      })
                                                                : undefined,
                                                    })}
                                                {/** Table with no rows: the same words as the answer */}
                                                {isTable && (option as any)?.rows?.length === 0 && !loading && (
                                                    <p data-chart-empty>{$L.l6788}</p>
                                                )}
                                                {/** Table */}
                                                {isTable && (
                                                    <table class="vp:table-pin-cols vp:table-pin-rows vp:table vp:table-sm">
                                                        <thead class="vp:text-xs">
                                                            <tr>
                                                                <th class="vp:z-1">
                                                                    <i class="vp:i-[tabler--number]" />
                                                                </th>
                                                                {option?.columns?.map((column, c) => (
                                                                    <td
                                                                        data-num={
                                                                            numericColumns(option?.rows)[c]
                                                                                ? ""
                                                                                : undefined
                                                                        }
                                                                    >
                                                                        {column}
                                                                    </td>
                                                                ))}
                                                            </tr>
                                                        </thead>
                                                        <tbody>
                                                            {option?.rows?.map((row, index) => {
                                                                const picks = rowPicks(widget, row),
                                                                    sel = selection?.(widget) ?? [],
                                                                    on = sel.length > 0 && rowSelected(sel, option?.columns ?? [], row),
                                                                    action = markAction(widget),
                                                                    clickable = picks.length > 0 && (action == "filter" ? !!onPick : action != "none"),
                                                                    act = (e: Event) => runMarkAction(widget, picks, additiveKey(e as MouseEvent), { onPick, onPage });
                                                                return (
                                                                <tr
                                                                    data-mark={sel.length ? (on ? "selected" : "dim") : undefined}
                                                                    {...(clickable
                                                                        ? { "data-pickable": "", onclick: act }
                                                                        : {})}
                                                                >
                                                                    <th>
                                                                        {clickable ? (
                                                                            // the keyboard stop is a real button (a row may not be interactive itself);
                                                                            // its name starts with the visible number and then reads the displayed cells
                                                                            <button
                                                                                type="button"
                                                                                class="vp:cursor-pointer"
                                                                                aria-pressed={on ? "true" : "false"}
                                                                                aria-label={`${index + 1}: ${row
                                                                                    .map((cell, c) =>
                                                                                        tableCellText(
                                                                                            cell,
                                                                                            option?.columns?.[c] ?? "",
                                                                                            (option?.rows ?? []).map((r) => r[c]),
                                                                                        ),
                                                                                    )
                                                                                    .join(", ")}, ${on ? $L.l6921 : $L.l6922}`}
                                                                                onkeydown={(e: KeyboardEvent) => {
                                                                                    if (e.key == "Escape") return onClear?.(widget);
                                                                                    // Enter and Space select; Ctrl or Cmd adds, as on the mark strip. Handled here because the
                                                                                    // click a key makes carries no Ctrl/Cmd, so the row's click would always replace (A12)
                                                                                    if (e.key == "Enter" || e.key == " ") {
                                                                                        e.preventDefault();
                                                                                        e.stopPropagation();
                                                                                        keepFocus = markKey(widget, picks);
                                                                                        runMarkAction(widget, picks, additiveKey(e), { onPick, onPage });
                                                                                    }
                                                                                }}
                                                                                oncreate={({ dom }: { dom: Element }) =>
                                                                                    regainFocus(dom, markKey(widget, picks))
                                                                                }
                                                                            >
                                                                                {index + 1}
                                                                            </button>
                                                                        ) : (
                                                                            index + 1
                                                                        )}
                                                                    </th>
                                                                    {row.map((cell, c) => {
                                                                        const text = tableCellText(
                                                                                cell,
                                                                                option?.columns?.[c] ?? "",
                                                                                (option?.rows ?? []).map((r) => r[c]),
                                                                            ),
                                                                            // measure cells only: numeric columns the widget defines as metrics or aggregates
                                                                            shown =
                                                                                numericColumns(option?.rows)[c] && isMeasureColumn(String(option?.columns?.[c] ?? ""), tableProvenance())
                                                                                    ? widgetNumber(widget, board, text, text, tableProvenance())
                                                                                    : text,
                                                                            ruled = tableCell(widget.display, option?.columns ?? [], option?.rows ?? [], index, c, shown);
                                                                        return (
                                                                            <td
                                                                                data-num={
                                                                                    numericColumns(option?.rows)[c]
                                                                                        ? ""
                                                                                        : undefined
                                                                                }
                                                                                {...ruled.attrs}
                                                                            >
                                                                                {ruled.content}
                                                                            </td>
                                                                        );
                                                                    })}
                                                                </tr>
                                                                );
                                                            })}
                                                        </tbody>
                                                    </table>
                                                )}
                                                {/** Chart */}
                                                {/** keyed per date level (a new level is a new chart), alone in its own layout-neutral
                                                 * wrapper: keyed and unkeyed siblings may not mix */}
                                                {isChart && (
                                                    <div data-chart-key style="display:contents">
                                                        {[
                                                            m(ChartBoard, {
                                                                // a new date level is a new chart (the board sets its option when it mounts)
                                                                key: `chart-${widget.display?.grain ?? "auto"}-${drillKey(widget)}`,
                                                                // a drilled level draws its own bars; otherwise the widget's chart
                                                                option: withMarkSelection(
                                                                    drillOption(widget) ??
                                                                    withBoardTooltip(
                                                                        $U.chart.buildOption({
                                                                            colorStore,
                                                                            view: widget.view,
                                                                            option: option as VPTypeBI.WidgetChart["option"],
                                                                            widget,
                                                                        }),
                                                                        board,
                                                                        widget,
                                                                    ),
                                                                    selection?.(widget) ?? [],
                                                                ),
                                                                //option: option as VPTypeBI.WidgetChart["option"],
                                                                onMount: (chart) => {
                                                                    widget._temp.chart = chart;
                                                                    // the instance on its element: tests and the console reach the chart drawn there
                                                                    (chart.getDom() as any).__vpChart = chart;

                                                                    // highlight action: the hovered category lights up in every chart of the board
                                                                    chart.off("mouseover");
                                                                    chart.off("mouseout");
                                                                    chart.on("mouseover", (params: any) => {
                                                                        const name = params?.name;
                                                                        if (!name) return;
                                                                        for (const w of board.widgets ?? [])
                                                                            w !== widget &&
                                                                                w._temp?.chart?.dispatchAction?.({
                                                                                    type: "highlight",
                                                                                    name,
                                                                                });
                                                                    });
                                                                    chart.on("mouseout", () => {
                                                                        for (const w of board.widgets ?? [])
                                                                            w !== widget &&
                                                                                w._temp?.chart?.dispatchAction?.({
                                                                                    type: "downplay",
                                                                                });
                                                                    });
                                                                    chart.off("click");
                                                                    const markClick = (params: any) => {
                                                                        // drilling: a click opens the mark's menu (drill into the next level, or see its records)
                                                                        if (drillActive(widget)) {
                                                                            onDrillMark(
                                                                                widget,
                                                                                params?.name ??
                                                                                    (Array.isArray(params?.value) ? params.value[0] : undefined),
                                                                            );
                                                                            return;
                                                                        }
                                                                        const action = widget.display?.action,
                                                                            clicked =
                                                                                params?.name ??
                                                                                (Array.isArray(params?.value)
                                                                                    ? params.value[0]
                                                                                    : undefined);
                                                                        // click actions: a page of the board, or a link with what was clicked
                                                                        if (action?.type == "none") return;
                                                                        if (action?.type == "page") {
                                                                            if (action.page) onPage?.(action.page);
                                                                            return;
                                                                        }
                                                                        if (action?.type == "url") {
                                                                            if (clicked == null || clicked === "")
                                                                                return;
                                                                            const url = action.url.replace(
                                                                                /\{value\}/g,
                                                                                encodeURIComponent(String(clicked)),
                                                                            );
                                                                            if (/^https?:\/\//i.test(url))
                                                                                window.open(url, "_blank", "noopener");
                                                                            return;
                                                                        }
                                                                        if (!onPick) return;
                                                                        const dims = (widget as any).view?.dataset
                                                                                ?.dimensions as Array<any> | undefined,
                                                                            x = dims?.[0],
                                                                            plus = additiveKey(params?.event?.event),
                                                                            sourceRows = (chart.getOption?.() as any)?.dataset?.[0]?.source,
                                                                            row = Array.isArray(sourceRows?.[params?.dataIndex])
                                                                                ? (sourceRows[params.dataIndex] as Array<any>)
                                                                                : undefined;
                                                                        if (!x || x.type == "time") return; // months filter via the date filter
                                                                        // a heatmap cell is two columns: it sets both
                                                                        if (widget.type == "heatmap" && Array.isArray(params?.value) && dims?.[1]) {
                                                                            const cell = [0, 1].map((c) => ({
                                                                                dimension: dims[c].name,
                                                                                displayName: dims[c].displayName,
                                                                                value: String(row?.[c] ?? params.value[c] ?? ""),
                                                                            }));
                                                                            if (cell.every((p) => p.value !== "")) onPick(widget, cell, plus);
                                                                            return;
                                                                        }
                                                                        // the clicked mark's own row: right even when the axis reshapes the value (a
                                                                        // season axis is a time axis, its value a timestamp)
                                                                        const value =
                                                                            row?.[0] ??
                                                                            (params?.name || undefined) ??
                                                                            (Array.isArray(params?.value)
                                                                                ? params.value[0]
                                                                                : undefined);
                                                                        if (
                                                                            value === undefined ||
                                                                            value === null ||
                                                                            value === "" ||
                                                                            // a donut's folded "Other (9)" slice isn't a value to filter by
                                                                            (/^(pie|donut)$/.test(widget.type) &&
                                                                                String(value).startsWith(`${$L.l341} (`))
                                                                        )
                                                                            return;
                                                                        onPick(
                                                                            widget,
                                                                            {
                                                                                dimension: x.name,
                                                                                displayName: x.displayName,
                                                                                value: String(value),
                                                                            },
                                                                            plus,
                                                                        );
                                                                    };
                                                                    let fired = false;
                                                                    chart.on("click", (p: any) => ((fired = true), markClick(p)));
                                                                    // a line or area has marks only where its symbols are: a click on the plot
                                                                    // picks the nearest point (the line is a mark too, and symbols can be hidden)
                                                                    const zr = chart.getZr?.(),
                                                                        previous = (widget._temp as any).zrClick;
                                                                    previous && zr?.off("click", previous);
                                                                    const plotClick = (e: any) => {
                                                                        // a data mark was hit and chart.on("click") has it (it runs in the same tick)
                                                                        setTimeout(() => (fired ? (fired = false) : plotPick(e)), 0);
                                                                    };
                                                                    const plotPick = (e: any) => {
                                                                        const opt = chart.getOption?.() as any,
                                                                            rows = opt?.dataset?.[0]?.source as Array<Array<any>> | undefined,
                                                                            pt = [e.offsetX, e.offsetY];
                                                                        if (!rows?.length || !/^(line|area)$/.test(widget.type) || !chart.containPixel?.({ gridIndex: 0 }, pt)) return;
                                                                        let best = -1,
                                                                            gap = Infinity;
                                                                        rows.forEach((r, i) => {
                                                                            const px = chart.convertToPixel({ seriesIndex: 0 }, [r[0], r[1]])?.[0];
                                                                            if (typeof px == "number" && Math.abs(px - pt[0]!) < gap) ((gap = Math.abs(px - pt[0]!)), (best = i));
                                                                        });
                                                                        if (best >= 0 && gap <= 24) markClick({ dataIndex: best, name: "", value: rows[best], event: e });
                                                                    };
                                                                    (widget._temp as any).zrClick = plotClick;
                                                                    zr?.on("click", plotClick);
                                                                    dimMarks(widget, chart, selection?.(widget) ?? []);
                                                                },
                                                                onremove: () =>
                                                                    widget._temp && delete widget._temp.chart,
                                                            }),
                                                        ]}
                                                    </div>
                                                )}
                                                {isChart && ruleLegend(widget)}
                                                {/** Keyboard: the chart's marks as buttons (Tab, Enter/Space selects, Ctrl/Cmd+Enter adds, Esc clears) */}
                                                {isChart && !!onPick && marksReachable(widget) && (
                                                    <div
                                                        data-mark-strip
                                                        role="group"
                                                        aria-label={$L.l6923.replace("%name%", String(widget.name ?? ""))}
                                                        onkeydown={(e: KeyboardEvent) => e.key == "Escape" && onClear?.(widget)}
                                                    >
                                                        {marksOf(widget).map((picks) => {
                                                            const sel = selection?.(widget) ?? [],
                                                                on = sel.length > 0 && picks.every((p) => sel.some((s) => s.values.has(p.value) && norm(s.dimension) == norm(p.dimension)));
                                                            return (
                                                                <button
                                                                    type="button"
                                                                    aria-pressed={on ? "true" : "false"}
                                                                    aria-label={`${picks.map((p) => `${p.displayName || p.dimension}: ${p.value}`).join(", ")}, ${on ? $L.l6921 : $L.l6922}`}
                                                                    onclick={(e: MouseEvent) =>
                                                                        runMarkAction(widget, picks, additiveKey(e), { onPick, onPage })
                                                                    }
                                                                    // Enter and Space select; Ctrl or Cmd adds. Handled here: the page's own key handling
                                                                    // otherwise swallows Enter before the button turns it into a click.
                                                                    onkeydown={(e: KeyboardEvent) => {
                                                                        if (e.key == "Enter" || e.key == " ") {
                                                                            e.preventDefault();
                                                                            e.stopPropagation();
                                                                            keepFocus = markKey(widget, picks);
                                                                            runMarkAction(widget, picks, additiveKey(e), { onPick, onPage });
                                                                        }
                                                                    }}
                                                                    oncreate={({ dom }: { dom: Element }) =>
                                                                        regainFocus(dom, markKey(widget, picks))
                                                                    }
                                                                >
                                                                    {picks.map((p) => p.value).join(" · ")}
                                                                </button>
                                                            );
                                                        })}
                                                    </div>
                                                )}
                                                {/** Selections of other widgets this one cannot apply say so */}
                                                {(notes?.(widget) ?? []).map((note) => (
                                                    <p data-widget-note role="status">
                                                        <i class="vp:i-[hugeicons--filter-remove]" />
                                                        {$L.l6924.replace("%filter%", note)}
                                                    </p>
                                                ))}
                                                {/** HTML */}
                                                {isHTML &&
                                                    (isEditActive ? (
                                                        // the toolbar docks at the top of the text widget (a floating one
                                                        // flipped below the widget, over its neighbours, near the page top)
                                                        m(EditorText, {
                                                            content: htmlValue,
                                                            onMount: (editor) => (widget._temp.editorHTML = editor),
                                                            onUnmount: () => (widget._temp.editorHTML = null),
                                                        })
                                                    ) : (
                                                        <div class="vp:sh-prose" data-widget-text>
                                                            {typeof option.value == "string" && option.value.trim()
                                                                ? m.trust(htmlValue)
                                                                : !isModeView && (
                                                                      <p data-widget-text-empty>{$L.l1193}</p>
                                                                  )}
                                                        </div>
                                                    ))}
                                            </div>
                                            {/** Status line: marks shown and the first measure's total */}
                                            {!isKPI &&
                                                !isHTML &&
                                                type != "seatmap" &&
                                                !skeleton &&
                                                (statusLine(widget) || grainsOf(widget).length > 0) && (
                                                    <p data-widget-status>
                                                        <span>{statusLine(widget)}</span>
                                                        {/** Date drill (Tableau's +/- on a date axis): the level shown, rolled up in the browser */}
                                                        {grainsOf(widget).length > 0 && (
                                                            <span data-grain>
                                                                {grainsOf(widget).map((g) => (
                                                                    <button
                                                                        type="button"
                                                                        data-active={
                                                                            (widget.display?.grain ?? "auto") == g.id
                                                                        }
                                                                        onclick={() =>
                                                                            ((widget.display ??= {}).grain =
                                                                                g.id as any)
                                                                        }
                                                                    >
                                                                        {g.label}
                                                                    </button>
                                                                ))}
                                                            </span>
                                                        )}
                                                    </p>
                                                )}
                                        </div>,
                                    )}
                                </div>
                            </div>
                        );
                    })}
                </fieldset>
            );
        },
    };
};
