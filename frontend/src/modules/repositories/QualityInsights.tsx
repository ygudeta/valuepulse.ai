import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { ChartBoard } from "@elements/ChartBoard";

const integrities = {
    freshness: {
        legened: $L.l661,
        color: "#9ae600",
        stops: [
            [0, "rgba(154, 230, 0, 0.05)"],
            [1, "rgba(154, 230, 0, 0)"],
        ],
        data: [] as Array<number>,
    },
    deviation: {
        legened: $L.l662,
        color: "#00bafe",
        stops: [
            [0, "rgba(0, 186, 254, 0.05)"],
            [1, "rgba(0, 186, 254, 0)"],
        ],
        data: [] as Array<number>,
    },
    stability: {
        legened: $L.l663,
        color: "#fbbf24",
        stops: [
            [0, "rgba(251, 191, 36, 0.1)"],
            [1, "rgba(251, 191, 36, 0)"],
        ],
        data: [] as Array<number>,
    },
};

interface QualityInsights {
    insights: VPTypeRepositories.QualityInsights;
}

export const QualityInsights: m.ClosureComponent<QualityInsights> = () => {
    return {
        view: ({ attrs: { insights } }) => {
            const { counts, integrity, rules, analyzed } = insights;
            integrities.freshness.data = integrity.freshness;
            integrities.deviation.data = integrity.deviation;
            integrities.stability.data = integrity.stability;
            const integritiesValues = Object.values(integrities);
            return (
                <div class="QualityInsights">
                    {/** Analyzed */}
                    <div data-quality-analyzed class="vp:col-span-2">
                        <small>{$L.l660}</small>
                        <ul>
                            {analyzed.map(({ label, value }) => (
                                <li>
                                    <b>{value}</b>
                                    <span>{$A.safe.label("figure", label)}</span>
                                </li>
                            ))}
                        </ul>
                    </div>
                    {/** Definitions count */}
                    <div class="vp:col-span-4 vp:flex vp:flex-col vp:justify-between">
                        <p class="vp:flex vp:justify-between vp:gap-2 vp:px-4 vp:py-2 vp:text-sm vp:text-ash/80">
                            <small class="vp:font-semibold">
                                {$U.text.supplant($L.l657, { items: $A.safe.label("figure", counts.label) })}
                            </small>
                            <small class="vp:font-stretch-ultra-condensed">
                                {$U.date.local(counts.data[0]?.date, "short")} -{" "}
                                {$U.date.local(counts.data.at(-1)?.date, "short")}
                            </small>
                        </p>
                        {m(ChartBoard, {
                            className: "vp:min-h-18! vp:overflow-vissible!",
                            option: {
                                backgroundColor: "transparent",
                                grid: {
                                    left: 16,
                                    right: 16,
                                    top: 0,
                                    bottom: 0,
                                },
                                tooltip: {
                                    trigger: "axis",
                                },
                                xAxis: {
                                    type: "time",
                                    axisLabel: { show: false },
                                    axisTick: { show: false },
                                    axisLine: { show: false },
                                },
                                yAxis: {
                                    type: "value",
                                    show: false,
                                },
                                series: [
                                    {
                                        color: "#a4b6d9",
                                        type: "bar",
                                        data: counts.data.map(({ date, value }) => [date, value]),
                                        barCategoryGap: "50%",
                                        barWidth: "25%",
                                        barMinHeight: 2,
                                        itemStyle: {
                                            borderRadius: [7, 7, 0, 0],
                                        },
                                        showBackground: true,
                                        backgroundStyle: {
                                            borderRadius: [7, 7, 0, 0],
                                        },
                                    },
                                ],
                            } as any,
                        })}
                    </div>
                    {/** Rules Result */}
                    <div class="vp:col-span-2 vp:overflow-auto">
                        <table class="vp:table-pin-rows vp:table vp:table-sm">
                            <thead class="vp:text-xsd vp:text-ash/80">
                                <tr>
                                    <th>{$L.l350}</th>
                                    <th>{$L.l346}</th>
                                    <th>{$L.l347}</th>
                                </tr>
                            </thead>
                            <tbody>
                                {rules.map((rule) => (
                                    <tr>
                                        <td>{rule.label}</td>
                                        <th class="vp:text-success">{$U.number.humanized(rule.result.passed)}</th>
                                        <th class="vp:text-error">{$U.number.humanized(rule.result.failed)}</th>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                    {/** Data Integrity */}
                    <div class="vp:relative vp:col-span-4 vp:pt-1">
                        <p class="vp:absolute vp:pl-4 vp:text-sm vp:text-ash/80">
                            <small class="vp:font-semibold">{$L.l658}</small> -{" "}
                            <small>
                                {integrity.dates.length || 0} {$L.l229}
                            </small>
                        </p>
                        {m(ChartBoard, {
                            option: {
                                color: integritiesValues.map(({ color }) => color),
                                tooltip: { trigger: "axis" },
                                legend: {
                                    data: integritiesValues.map(({ legened }) => legened),
                                    top: "0",
                                    right: "12",
                                    icon: "circle",
                                    itemWidth: 8,
                                    itemGap: 20,
                                    textStyle: {
                                        fontSize: 11,
                                        fontFamily: "RobotoFlex",
                                        color: "#7080a0",
                                    },
                                },
                                grid: { left: 0, right: 0, top: 24, bottom: 4 },
                                yAxis: [{ type: "value", show: false }],
                                xAxis: {
                                    type: "category",
                                    data: integrity.dates,
                                    boundaryGap: false,
                                    axisLabel: { show: false },
                                    axisTick: { show: false },
                                    axisLine: { show: false },
                                },
                                series: integritiesValues.map(({ legened, stops, data }) => ({
                                    data,
                                    name: legened,
                                    type: "line",
                                    smooth: true,
                                    symbolSize: 2,
                                    lineStyle: { width: 1 },
                                    areaStyle: {
                                        color: $U.chart.colorGradient(stops as Array<[number, string]>),
                                    },
                                })),
                            } as any,
                        })}
                    </div>
                </div>
            );
        },
    };
};
