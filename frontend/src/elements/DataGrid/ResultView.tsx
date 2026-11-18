import m from "mithril";
import { $L } from "@core/locales";
import { DataGrid } from "@elements/DataGrid/DataGrid";
import { AutoChart } from "@elements/DataGrid/AutoChart";

/** A query result: the grid (Results) or a chart picked from the data (Visualization). */
export const ResultView: m.ClosureComponent<DataGrid> = () => {
    let tab: "results" | "chart" = "results";
    return {
        view: ({ attrs }) => (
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
                            {m(AutoChart, { table: attrs.table, columns: attrs.columns, run: attrs.run })}
                        </div>
                    )}
                </div>
            </div>
        ),
    };
};
