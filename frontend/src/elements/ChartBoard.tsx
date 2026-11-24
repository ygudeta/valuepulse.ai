import m from "mithril";
import * as echarts from "echarts";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

interface ChartBoard {
    option: echarts.EChartsInitOpts;
    className?: string;
    onMount?: (chart: echarts.ECharts) => void;
    animateOnResize?: boolean;
}

/** Charts draw on canvas and don't inherit the page font: same face as the interface. */
const CHART_FONT = 'Inter, ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif';

/*
 * Chart themes matching the app's surfaces. "dark" replaces ECharts' built-in one (a purple-navy background and
 * washed-out text) with the app's slate; both get the same quiet tooltip, axes and legend.
 */
const chartTheme = (dark: boolean) => ({
    backgroundColor: "transparent",
    textStyle: { fontFamily: CHART_FONT, color: dark ? "#d5dae3" : "#3b4252" },
    title: { textStyle: { color: dark ? "#e7e9ee" : "#1d2230", fontWeight: 600 } },
    legend: { textStyle: { color: dark ? "#d0d5de" : "#3b4252", fontSize: 12.5 } },
    tooltip: {
        backgroundColor: dark ? "#1e2129" : "#ffffff",
        borderColor: dark ? "#2f343e" : "#e3e6ec",
        borderWidth: 1,
        padding: [8, 10],
        textStyle: { color: dark ? "#e7e9ee" : "#1d2230", fontFamily: CHART_FONT, fontSize: 12 },
        extraCssText: `border-radius:10px;box-shadow:0 8px 24px rgba(15,18,25,${dark ? 0.45 : 0.1});`,
    },
    categoryAxis: {
        axisLine: { lineStyle: { color: dark ? "#3a404b" : "#d9dde4" } },
        axisLabel: { color: dark ? "#a9b1bf" : "#5b6475", fontSize: 12 },
        splitLine: { lineStyle: { color: dark ? "rgba(160,170,190,0.16)" : "rgba(140,150,170,0.22)" } },
    },
    valueAxis: {
        axisLine: { lineStyle: { color: dark ? "#3a404b" : "#d9dde4" } },
        axisLabel: { color: dark ? "#a9b1bf" : "#5b6475", fontSize: 12 },
        splitLine: { lineStyle: { color: dark ? "rgba(160,170,190,0.16)" : "rgba(140,150,170,0.22)" } },
    },
});
echarts.registerTheme("dark", chartTheme(true));
echarts.registerTheme("default", chartTheme(false));

export const ChartBoard: m.ClosureComponent<ChartBoard> = () => {
    let id = $U.random.id(),
        chart: echarts.ECharts,
        resizeObserver: ResizeObserver,
        /** the option the last redraw built (its text colours follow the theme at build time) */
        latest: echarts.EChartsInitOpts,
        /** the theme the chart was last drawn in */
        drawnDark = !!$V.storage.theme_dark;
    return {
        /**
         * Theme switched: the page redraws and builds the option again with the new theme's text colours (axis labels,
         * legend); a chart only took its option when it mounted, so it kept the old colours (dark on dark, light on white).
         */
        onupdate: ({ attrs: { onMount } }) => {
            const dark = !!$V.storage.theme_dark;
            if (!chart || dark == drawnDark) return;
            drawnDark = dark;
            chart.setOption(latest, { notMerge: true });
            onMount?.(chart);
        },
        onremove: () => {
            chart?.dispose();
            $V.charts.delete(id);
            resizeObserver?.disconnect();
        },
        view: ({ attrs: { option, onMount, className = "", animateOnResize } }) => {
            latest = option;
            (option as any).backgroundColor = "transparent";
            (option as any).textStyle = { fontFamily: CHART_FONT, ...((option as any).textStyle ?? {}) };
            return (
                <div
                    class={`ChartBoard ${className}`.trim()}
                    oncreate={({ dom }) => {
                        const canvas = dom.children[0] as HTMLElement,
                            setOption = async () => {
                                await $U.dom.nextFrame(); //Initiaize with empty
                                chart.setOption({}, { notMerge: true, lazyUpdate: true });
                                await $U.dom.nextFrame();
                                setTimeout(() => chart.setOption(option, { notMerge: true, lazyUpdate: true }), 100); //Update for animation, if any
                            };
                        chart = echarts.init(canvas, $V.storage.theme_dark ? "dark" : "default");
                        drawnDark = !!$V.storage.theme_dark;
                        setOption();
                        $V.charts.set(id, chart);
                        resizeObserver = new ResizeObserver(async () => {
                            chart.resize();
                            animateOnResize && (await setOption());
                            const chartTipDom = canvas.querySelector("& > div:last-child") as HTMLElement;
                            chartTipDom && (chartTipDom.style.transform = "translate3d(0px, 0px, 0px)");
                        });
                        resizeObserver.observe(dom);
                        onMount?.(chart);
                    }}
                >
                    {/** Chart canvas */}
                    <div data-chart-canvas></div>
                </div>
            );
        },
    };
};
