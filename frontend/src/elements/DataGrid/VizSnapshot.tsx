import m from "mithril";
import { $U } from "@core/utilities";
import { ChartBoard } from "@elements/ChartBoard";
import { MapBoard } from "@elements/MapBoard";
import type { Rendered } from "@elements/DataGrid/AutoChart";

/**
 * A chart drawn from a query result, kept in the PulseIQ conversation: the answer shows the picture right under the
 * question (as Databricks Genie does), while the full, editable chart stays on the Visualization tab. The data is
 * copied into the snapshot, so a later run doesn't change an earlier answer.
 */
export interface VizSnapshot {
    out: Rendered;
    title?: string;
    caption?: string;
    rows?: number;
    /** opens the result's Visualization tab */
    onOpen?: () => void;
}

/** In the chat column the legend is one scrolling row (PulseBI wraps it for a full-width card). */
const narrow = (option: any) => {
    if (option?.legend && option.legend.show !== false) {
        option.legend = { ...option.legend, type: "scroll", left: 0, right: 0, pageIconSize: 10 };
        if (option.grid && !Array.isArray(option.grid)) option.grid = { ...option.grid, top: 34 };
    }
    return option;
};

export const VizSnapshot: m.ClosureComponent<VizSnapshot> = () => {
    const colorStore = { stop: 0 } as VPTypeApp.ColorStore;
    return {
        view: ({ attrs: { out, title, caption, rows, onOpen } }) => {
            const dark = $U.color.isDark();
            return (
                <li data-viz-snapshot>
                    {(title || onOpen) && (
                        <header>
                            {title && <b>{title}</b>}
                            {onOpen && (
                                <button type="button" onclick={onOpen}>
                                    <i class="vp:i-[solar--chart-2-linear]" /> Edit chart
                                </button>
                            )}
                        </header>
                    )}
                    {out.kind == "kpi" ? (
                        <div data-viz-kpis>
                            {out.tiles.map((k) => (
                                <div>
                                    <small>{k.label}</small>
                                    <b>{k.value}</b>
                                </div>
                            ))}
                        </div>
                    ) : out.kind == "map" ? (
                        // keyed on the theme (a map's tiles and inks are set when it is built), in a fragment of its own:
                        // Mithril does not mix keyed and unkeyed siblings
                        [
                            <div data-viz-map key={`map-${dark}`}>
                                {m(MapBoard, { option: out.view, display: out.display })}
                            </div>,
                        ]
                    ) : out.kind == "chart" ? (
                        out.panels.slice(0, 2).map((p, i) => (
                            <div data-viz-panel key={`${i}-${dark}`} style={`height:${Math.min(p.height, 260)}px`}>
                                {m(ChartBoard, { option: narrow($U.chart.buildOption({ colorStore, view: p.view })) })}
                            </div>
                        ))
                    ) : null}
                    {(caption || rows != null) && (
                        <small>
                            {caption}
                            {caption && rows != null ? " · " : ""}
                            {rows != null ? `${rows.toLocaleString()} row${rows == 1 ? "" : "s"}` : ""}
                        </small>
                    )}
                </li>
            );
        },
    };
};
