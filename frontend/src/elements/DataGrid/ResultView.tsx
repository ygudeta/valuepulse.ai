import m from "mithril";
import { $L } from "@core/locales";
import { DataGrid, type GridSteps } from "@elements/DataGrid/DataGrid";
import { AutoChart } from "@elements/DataGrid/AutoChart";
import { Pivot } from "@elements/DataGrid/Pivot";
import type { PivotLayout } from "@elements/DataGrid/pivotModel";

const blankSteps = (): GridSteps => ({
    v: 1,
    computed: [],
    lookups: [],
    aiCols: [],
    sorts: [],
    filters: {},
    search: "",
    hidden: [],
    widths: {},
    labels: {},
    formats: {},
    casts: {},
    highlights: {},
    group: { by: [], aggs: {}, collapsed: [] },
});

/**
 * A query result: the grid (Results), a pivot over the result (Pivot) or a chart picked from the data (Visualization).
 * A run that answers a PulseIQ question opens on Visualization, with the chart the question asks for when the data allows it.
 */
export const ResultView: m.ClosureComponent<DataGrid> = () => {
    let tab: "results" | "pivot" | "chart" = "results",
        seen: number | undefined,
        showChartSeen: number | undefined,
        /** the result fills the browser window (wide grids, big charts); Esc returns */
        full = false,
        /** the rows the grid shows (filters, search, calculated columns): the chart draws those */
        shown: { table: string; columns: Array<{ name: string; type: string }>; key: string } | null = null,
        shownFor = "",
        /** the pivot layout saved with the query: undefined while the saved steps are being read, null when none */
        pivot: PivotLayout | null | undefined = undefined,
        pivotFor = "",
        /** the latest steps of the grid (the pivot layout is saved inside them) */
        lastSteps: GridSteps | null = null,
        saveTimer = 0;
    const onKey = (e: KeyboardEvent) => {
        // Esc in a field (formula bar, filter, a menu) closes that first; elsewhere it leaves full screen
        const t = e.target as HTMLElement | null;
        if (t && /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName)) return;
        if (t?.closest("[data-pivot-drill]")) return;
        if (e.key == "Escape" && full) {
            full = false;
            m.redraw();
        }
    };
    return {
        oncreate: () => document.addEventListener("keydown", onKey),
        onremove: () => document.removeEventListener("keydown", onKey),
        view: ({ attrs }) => {
            if (attrs.run != seen) {
                seen = attrs.run;
                if (attrs.ask) tab = "chart";
            }
            if (attrs.showChart != showChartSeen) {
                showChartSeen = attrs.showChart;
                if (showChartSeen) tab = "chart";
            }
            // a new result: the grid publishes its view of it again
            if (shownFor != attrs.table) ((shownFor = attrs.table), (shown = null));
            // the saved layout is read once per result table, when the query's saved steps have arrived
            if (pivotFor != attrs.table && attrs.steps !== undefined) {
                pivotFor = attrs.table;
                lastSteps = attrs.steps;
                pivot = attrs.steps?.pivot ?? null;
                // a saved layout opens the query on its pivot
                if (pivot && pivot.values.length && tab == "results") tab = "pivot";
            }
            const gridAttrs = {
                ...attrs,
                onShown: (v: typeof shown) => ((shown = v), m.redraw()),
                // the grid's steps are saved with the pivot layout inside them
                onSteps: (st: GridSteps) => {
                    lastSteps = st;
                    attrs.onSteps?.(pivot ? { ...st, pivot } : st);
                },
            };
            return (
                <div data-result-view data-full={full}>
                    <nav data-result-tabs role="tablist">
                        <button
                            type="button"
                            role="tab"
                            aria-selected={tab == "results" ? "true" : "false"}
                            data-active={tab == "results"}
                            onclick={() => (tab = "results")}
                        >
                            <i class="vp:i-[solar--widget-linear]" /> {$L.l2552}
                        </button>
                        <button
                            type="button"
                            role="tab"
                            data-result-pivot
                            aria-selected={tab == "pivot" ? "true" : "false"}
                            data-active={tab == "pivot"}
                            onclick={() => (tab = "pivot")}
                        >
                            <i class="vp:i-[solar--chart-square-linear]" /> {$L.l13001}
                        </button>
                        <button
                            type="button"
                            role="tab"
                            aria-selected={tab == "chart" ? "true" : "false"}
                            data-active={tab == "chart"}
                            disabled={attrs.loading}
                            onclick={() => (tab = "chart")}
                        >
                            <i class="vp:i-[solar--chart-2-linear]" /> {$L.l2553}
                        </button>
                        <button
                            type="button"
                            data-result-full
                            title={full ? $L.l2783 : $L.l2782}
                            aria-label={full ? $L.l2783 : $L.l2782}
                            aria-pressed={full ? "true" : "false"}
                            onclick={() => (full = !full)}
                        >
                            <i
                                class={
                                    full
                                        ? "vp:i-[solar--minimize-square-linear]"
                                        : "vp:i-[solar--maximize-square-linear]"
                                }
                            />
                            {full ? $L.l2783 : ""}
                        </button>
                    </nav>
                    <div data-result-body>
                        <div data-result-pane hidden={tab != "results"}>
                            {m(DataGrid, gridAttrs)}
                        </div>
                        {tab == "pivot" && (
                            <div data-result-pane>
                                {m(Pivot, {
                                    table: attrs.table,
                                    columns: attrs.columns,
                                    loaded: attrs.loaded,
                                    capped: attrs.capped,
                                    loading: attrs.loading,
                                    run: attrs.run,
                                    remote: attrs.remote,
                                    sourceSql: attrs.sourceSql,
                                    layout: pivot,
                                    name: attrs.table,
                                    onLayout: (l: PivotLayout) => {
                                        pivot = l;
                                        clearTimeout(saveTimer);
                                        saveTimer = window.setTimeout(
                                            () => attrs.onSteps?.({ ...(lastSteps ?? blankSteps()), pivot: l }),
                                            600,
                                        );
                                    },
                                })}
                            </div>
                        )}
                        {tab == "chart" && !attrs.loading && (
                            <div data-result-pane>
                                {m(AutoChart, {
                                    table: shown?.table ?? attrs.table,
                                    columns: shown?.columns ?? attrs.columns,
                                    rowsKey: shown?.key,
                                    run: attrs.run,
                                    ask: attrs.ask,
                                    onChart: attrs.onChart,
                                })}
                            </div>
                        )}
                    </div>
                </div>
            );
        },
    };
};
