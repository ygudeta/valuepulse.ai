import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { ChartBoard } from "@elements/ChartBoard";

type Point = {
    key: string;
    at: string;
    verdict: string;
    rows: number;
    passed: number;
    failed: number;
    blocking: number;
    accepted: number;
    freshnessHours?: number;
    drift: Array<{ kind: string; column?: string; level: string; text: string }>;
};
type Trend = {
    points: Point[];
    categories: Array<{ name: string; values: string[]; series: Array<{ at: string; shares: number[]; other: number }> }>;
    numbers: Array<{ name: string; unit?: string; series: Array<{ at: string; q?: Array<number | null>; mean?: number }> }>;
    blanks: Array<{ name: string; series: Array<{ at: string; pct: number }> }>;
};

/** Okabe–Ito: a categorical palette that stays distinguishable for colour-blind readers. Fixed order, never cycled by rank. */
export const CATEGORICAL = ["#0072B2", "#E69F00", "#009E73", "#CC79A7", "#56B4E9", "#D55E00"];
const OTHER = "#9AA0A6",
    PASS = "#009E73",
    WARN = "#E69F00",
    BLOCK = "#D55E00";

const label = (at: string) => {
    const d = new Date(at);
    return `${d.toLocaleDateString(undefined, { month: "short", day: "numeric" })} ${d.toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit" })}`;
};
const fmt = (v?: number | null) => (v == null ? "–" : Math.abs(v - Math.round(v)) < 1e-9 ? Math.round(v).toLocaleString() : v.toLocaleString(undefined, { maximumFractionDigits: 2 }));
const base = (x: string[]) => ({
    grid: { left: 8, right: 12, top: 28, bottom: 4, containLabel: true },
    xAxis: { type: "category", data: x, axisTick: { show: false }, axisLabel: { fontSize: 10, hideOverlap: true } },
    tooltip: { trigger: "axis", confine: true },
    animationDuration: 300,
});

/**
 * Quality across runs: how the table grew, how its checks held up, and how each category's mix and each number's
 * spread moved. Every chart's x-axis is the reports in order; click a run to open its report.
 */
export const QualityTrends: m.ClosureComponent<{ tableId: any; onOpen: (reportKey: string) => void }> = ({ attrs }) => {
    let trend: Trend | undefined,
        error = "";
    $U.http
        .query({ url: $V.api.endpoints.repository.reportTrend, params: { id: attrs.tableId }, background: true } as any)
        .then((r: any) => (trend = r?.data ?? r))
        .catch(() => (error = $L.l104))
        .finally(() => m.redraw());

    const card = (title: string, sub: string | undefined, option: any, keys: string[], height = "vp:h-44") => (
        <div data-trend-card>
            <b>
                {title} {sub && <small>{sub}</small>}
            </b>
            {m(ChartBoard, {
                option,
                className: height,
                onMount: (chart: any) => chart.on("click", (e: any) => keys[e.dataIndex] && attrs.onOpen(keys[e.dataIndex])),
            } as any)}
        </div>
    );

    return {
        view: () => {
            if (error) return <p data-checks-error>{error}</p>;
            if (!trend) return <span class="vp:loading vp:loading-dots vp:loading-sm" />;
            const p = trend.points;
            if (p.length < 2) return <p data-checks-empty>{$L.l1740}</p>;
            const x = p.map((r) => label(r.at)),
                keys = p.map((r) => r.key),
                first = p[0],
                last = p[p.length - 1],
                growth = first.rows ? ((last.rows - first.rows) / first.rows) * 100 : 0,
                rate = (r: Point) => (r.passed + r.failed ? (100 * r.passed) / (r.passed + r.failed) : 100),
                events = p.flatMap((r) => r.drift.map((d) => ({ ...d, at: r.at, key: r.key })));

            // rows per run, with the change from the run before
            const rowsOption = {
                ...base(x),
                yAxis: { type: "value", scale: true, axisLabel: { fontSize: 10 }, splitLine: { lineStyle: { opacity: 0.4 } } },
                tooltip: {
                    trigger: "axis",
                    confine: true,
                    formatter: (ps: any) => {
                        const i = ps[0].dataIndex,
                            d = i ? p[i].rows - p[i - 1].rows : 0;
                        return `${x[i]}<br/><b>${p[i].rows.toLocaleString()}</b> ${$L.l1693}${i ? ` (${d >= 0 ? "+" : "−"}${Math.abs(d).toLocaleString()})` : ""}`;
                    },
                },
                // a line, not bars: on a zoomed axis a dip to the minimum would draw as an empty bar
                series: [
                    {
                        type: "line",
                        data: p.map((r) => r.rows),
                        symbolSize: 7,
                        lineStyle: { width: 2, color: CATEGORICAL[0] },
                        itemStyle: { color: CATEGORICAL[0] },
                        areaStyle: { color: CATEGORICAL[0], opacity: 0.08 },
                    },
                ],
            };
            // checks per run: passing, accepted, warnings failing, blocking failing
            const checksOption = {
                ...base(x),
                legend: { top: 0, right: 0, itemWidth: 10, itemHeight: 10, textStyle: { fontSize: 10 } },
                yAxis: { type: "value", minInterval: 1, axisLabel: { fontSize: 10 }, splitLine: { lineStyle: { opacity: 0.4 } } },
                series: [
                    { name: $L.l1741, type: "bar", stack: "c", data: p.map((r) => r.passed), itemStyle: { color: PASS }, barMaxWidth: 28 },
                    { name: $L.l1742, type: "bar", stack: "c", data: p.map((r) => r.accepted), itemStyle: { color: OTHER } },
                    { name: $L.l1743, type: "bar", stack: "c", data: p.map((r) => r.failed - r.blocking), itemStyle: { color: WARN } },
                    { name: $L.l1744, type: "bar", stack: "c", data: p.map((r) => r.blocking), itemStyle: { color: BLOCK, borderRadius: [4, 4, 0, 0] } },
                ],
            };
            const freshnessOption = {
                ...base(x),
                yAxis: { type: "value", axisLabel: { fontSize: 10, formatter: (v: number) => (v >= 48 ? `${Math.round(v / 24)}d` : `${v}h`) }, splitLine: { lineStyle: { opacity: 0.4 } } },
                series: [{ type: "line", data: p.map((r) => r.freshnessHours ?? null), symbolSize: 6, lineStyle: { width: 2, color: CATEGORICAL[0] }, itemStyle: { color: CATEGORICAL[0] } }],
            };

            return (
                <div data-trends>
                    {/** the period in one line */}
                    <p data-trend-summary>
                        {$L.l1745.replace("%n%", String(p.length)).replace("%d%", label(first.at))}{" "}
                        <b>
                            {$L.l1746
                                .replace("%a%", first.rows.toLocaleString())
                                .replace("%b%", last.rows.toLocaleString())
                                .replace("%g%", `${growth >= 0 ? "+" : "−"}${Math.abs(growth).toFixed(1)}%`)}
                        </b>{" "}
                        · {$L.l1747.replace("%a%", rate(first).toFixed(0)).replace("%b%", rate(last).toFixed(0))} ·{" "}
                        {events.length ? $L.l1748.replace("%n%", String(events.length)) : $L.l1749}
                    </p>

                    <div data-trend-grid>
                        {card($L.l1750, $L.l1751, rowsOption, keys)}
                        {card($L.l1752, undefined, checksOption, keys)}
                        {p.some((r) => r.freshnessHours != null) && card($L.l1753, $L.l1754, freshnessOption, keys)}
                        {trend.blanks.length > 0 &&
                            card(
                                $L.l1755,
                                undefined,
                                {
                                    ...base(x),
                                    legend: { top: 0, right: 0, itemWidth: 10, itemHeight: 10, textStyle: { fontSize: 10 } },
                                    yAxis: { type: "value", axisLabel: { fontSize: 10, formatter: "{value}%" }, splitLine: { lineStyle: { opacity: 0.4 } } },
                                    series: trend.blanks.slice(0, 6).map((b, i) => ({
                                        name: b.name,
                                        type: "line",
                                        data: b.series.map((s) => s.pct),
                                        lineStyle: { width: 2, color: CATEGORICAL[i % 6] },
                                        itemStyle: { color: CATEGORICAL[i % 6] },
                                    })),
                                },
                                keys,
                            )}
                    </div>

                    {/** how each category's mix moved: one 100% bar per run */}
                    {trend.categories.length > 0 && (
                        <section data-report-section>
                            <h5>{$L.l1756}</h5>
                            <div data-trend-grid>
                                {trend.categories.map((c) =>
                                    card(
                                        c.name,
                                        undefined,
                                        {
                                            ...base(x),
                                            legend: { top: 0, right: 0, type: "scroll", itemWidth: 10, itemHeight: 10, textStyle: { fontSize: 10 } },
                                            tooltip: { trigger: "axis", confine: true, valueFormatter: (v: number) => `${v.toFixed(1)}%` },
                                            // one line per value: a small value creeping (4% → 9%) is visible, which it isn't as a sliver of a stacked bar
                                            yAxis: { type: "value", axisLabel: { fontSize: 10, formatter: "{value}%" }, splitLine: { lineStyle: { opacity: 0.4 } } },
                                            series: [
                                                ...c.values.map((v, i) => ({
                                                    name: v,
                                                    type: "line",
                                                    data: c.series.map((s) => s.shares[i]),
                                                    symbolSize: 6,
                                                    lineStyle: { width: 2, color: CATEGORICAL[i % 6] },
                                                    itemStyle: { color: CATEGORICAL[i % 6] },
                                                })),
                                                ...(c.series.some((s) => s.other > 0.05)
                                                    ? [{ name: $L.l1757, type: "line", data: c.series.map((s) => s.other), symbolSize: 4, lineStyle: { width: 1, type: "dashed", color: OTHER }, itemStyle: { color: OTHER } }]
                                                    : []),
                                            ],
                                        },
                                        keys,
                                    ),
                                )}
                            </div>
                        </section>
                    )}

                    {/** how each number's spread moved: median, middle half, and 90% band */}
                    {trend.numbers.length > 0 && (
                        <section data-report-section>
                            <h5>{$L.l1758}</h5>
                            <small data-trend-key>
                                <i data-k="median" /> {$L.l1759} <i data-k="band" /> {$L.l1760} <i data-k="outer" /> {$L.l1761}
                            </small>
                            <div data-trend-grid>
                                {trend.numbers.map((n) => {
                                    const q = (i: number) => n.series.map((s) => s.q?.[i] ?? null),
                                        lo = q(1),
                                        hi = q(3);
                                    return card(
                                        n.name,
                                        n.unit,
                                        {
                                            ...base(x),
                                            tooltip: {
                                                trigger: "axis",
                                                confine: true,
                                                formatter: (ps: any) => {
                                                    const i = ps[0].dataIndex,
                                                        s = n.series[i].q ?? [];
                                                    return `${x[i]}<br/>${$L.l1759} <b>${fmt(s[2])}</b>${n.unit ? " " + n.unit : ""}<br/>${$L.l1760} ${fmt(s[1])}–${fmt(s[3])}<br/>${$L.l1761} ${fmt(s[0])}–${fmt(s[4])}`;
                                                },
                                            },
                                            yAxis: { type: "value", scale: true, axisLabel: { fontSize: 10 }, splitLine: { lineStyle: { opacity: 0.4 } } },
                                            series: [
                                                { type: "line", data: q(0), symbol: "none", lineStyle: { width: 1, type: "dashed", color: OTHER } },
                                                { type: "line", data: q(4), symbol: "none", lineStyle: { width: 1, type: "dashed", color: OTHER } },
                                                // the middle half as a band: an invisible base at p25, then p75−p25 stacked on it
                                                { type: "line", data: lo, stack: "band", symbol: "none", lineStyle: { opacity: 0 } },
                                                {
                                                    type: "line",
                                                    data: hi.map((h, i) => (h == null || lo[i] == null ? null : (h as number) - (lo[i] as number))),
                                                    stack: "band",
                                                    symbol: "none",
                                                    lineStyle: { opacity: 0 },
                                                    areaStyle: { color: CATEGORICAL[0], opacity: 0.18 },
                                                },
                                                { type: "line", data: q(2), symbolSize: 6, lineStyle: { width: 2, color: CATEGORICAL[0] }, itemStyle: { color: CATEGORICAL[0] } },
                                            ],
                                        },
                                        keys,
                                    );
                                })}
                            </div>
                        </section>
                    )}

                    {/** every change that was flagged, newest first */}
                    {events.length > 0 && (
                        <section data-report-section>
                            <h5>{$L.l1762}</h5>
                            <ul data-drift>
                                {[...events].reverse().map((e) => (
                                    <li data-level={e.level}>
                                        <span>{e.level == "drifted" ? $L.l1662 : $L.l1663}</span>
                                        <button type="button" data-link onclick={() => attrs.onOpen(e.key)}>
                                            {label(e.at)}
                                        </button>
                                        {e.text}
                                    </li>
                                ))}
                            </ul>
                        </section>
                    )}
                </div>
            );
        },
    };
};
