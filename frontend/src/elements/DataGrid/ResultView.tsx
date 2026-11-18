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
        shown: number | undefined;
    return {
        view: ({ attrs }) => {
            if (attrs.run != seen) {
                seen = attrs.run;
                if (attrs.ask) tab = "chart";
            }
            if (attrs.showChart != shown) {
                shown = attrs.showChart;
                if (shown) tab = "chart";
            }
            return (
                <div data-result-view>
                    <nav data-result-tabs role="tablist">
                        <button type="button" role="tab" data-active={tab == "results"} onclick={() => (tab = "results")}>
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
                    </nav>
                    <div data-result-body>
                        <div data-result-pane hidden={tab != "results"}>
                            {m(DataGrid, attrs)}
                        </div>
                        {tab == "chart" && !attrs.loading && (
                            <div data-result-pane>
                                {m(AutoChart, {
                                    table: attrs.table,
                                    columns: attrs.columns,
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
