import m from "mithril";
import { $L } from "@core/locales";
import { DataGrid } from "@elements/DataGrid/DataGrid";
import { AutoChart } from "@elements/DataGrid/AutoChart";

/**
 * A query result: the grid (Results) or a chart picked from the data (Visualization). A run that answers a PulseIQ
 * question opens on Visualization, with the chart the question asks for when the data allows it.
 */
export const ResultView: m.ClosureComponent<DataGrid> = () => {
    let tab: "results" | "chart" = "results",
        seen: number | undefined,
        showChartSeen: number | undefined,
        /** the result fills the browser window (wide grids, big charts); Esc returns */
        full = false,
        /** the rows the grid shows (filters, search, calculated columns): the chart draws those */
        shown: { table: string; columns: Array<{ name: string; type: string }>; key: string } | null = null,
        shownFor = "";
    const onKey = (e: KeyboardEvent) => {
        // Esc in a field (formula bar, filter, a menu) closes that first; elsewhere it leaves full screen
        const t = e.target as HTMLElement | null;
        if (t && /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName)) return;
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
            return (
                <div data-result-view data-full={full}>
                    <nav data-result-tabs role="tablist">
                        <button
                            type="button"
                            role="tab"
                            data-active={tab == "results"}
                            onclick={() => (tab = "results")}
                        >
                            <i class="vp:i-[solar--widget-linear]" /> {$L.l2552}
                        </button>
                        <button
                            type="button"
                            role="tab"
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
                            {m(DataGrid, { ...attrs, onShown: (v) => ((shown = v), m.redraw()) })}
                        </div>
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
