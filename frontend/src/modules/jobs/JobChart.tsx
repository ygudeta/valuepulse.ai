import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { ChartBoard } from "@elements/ChartBoard";
import type { ECharts, EChartsOption } from "echarts";
import { jobStatusSegments } from "@modules/jobs/TasksProgress";

type StatusKey = "succeeded" | "running" | "queued" | "stopped" | "failed";
type StatusCounts = Record<StatusKey, number>;
type StatusRgb = Record<StatusKey, string>;

/** Chart rgb tuned to flag semantics, readable gradients in light & dark theme */
const STATUS_RGB = {
    light: {
        succeeded: "21, 184, 130",
        running: "59, 124, 245",
        queued: "109, 40, 217",
        stopped: "100, 116, 139",
        failed: "237, 97, 135",
    },
    dark: {
        succeeded: "52, 211, 153",
        running: "96, 165, 250",
        queued: "167, 139, 250",
        stopped: "148, 163, 184",
        failed: "251, 113, 133",
    },
} satisfies Record<"light" | "dark", StatusRgb>;

const countStatuses = (runs: VPTypeJobs.JobFull["runs"], tasks = false): StatusCounts => {
    const counts: StatusCounts = { succeeded: 0, running: 0, queued: 0, stopped: 0, failed: 0 };
    const incrementStatus = (status: VPTypeJobs.Operation["status"]) => {
        switch (status) {
            case "completed":
            case "succeeded":
                counts.succeeded++;
                break;
            case "started":
            case "running":
                counts.running++;
                break;
            case "queued":
                counts.queued++;
                break;
            case "stopped":
                counts.stopped++;
                break;
            case "failed":
                counts.failed++;
                break;
        }
    };
    for (let index = 0, total = runs.length; index < total; index++) {
        if (tasks) for (const { status } of runs[index].tasks ?? []) incrementStatus(status);
        else incrementStatus(runs[index].status);
    }
    return counts;
};

const statusGradient = (key: StatusKey, muted = false) => {
    const rgb = STATUS_RGB[$V.storage.theme_dark ? "dark" : "light"][key];
    return $U.chart.colorGradient(
        muted
            ? [
                  [0, `rgba(${rgb},0.5)`],
                  [0.5, `rgba(${rgb},0.85)`],
                  [1, `rgba(${rgb},0.5)`],
              ]
            : [
                  [0, `rgba(${rgb},0.6)`],
                  [0.5, `rgba(${rgb},1)`],
                  [1, `rgba(${rgb},0.6)`],
              ],
    );
};

/**
 * Slice labels come from `jobStatusSegments` (TasksProgress.tsx):
 * key "succeeded" → $A.labels.status.succeeded, "running" → …, etc.
 */
const toPieData = (counts: StatusCounts, scope: string, muted = false) =>
    jobStatusSegments.flatMap(({ key, label }) => {
        const value = counts[key as StatusKey];
        return value > 0
            ? [
                  {
                      name: `${scope} · ${label}`,
                      value,
                      itemStyle: { color: statusGradient(key as StatusKey, muted), borderRadius: 2 },
                  },
              ]
            : [];
    });

const buildOption = (runs: VPTypeJobs.JobFull["runs"]): EChartsOption => {
    const runData = toPieData(countStatuses(runs), $L.l641, true),
        taskData = toPieData(countStatuses(runs, true), $L.l640),
        hasData = runData.length + taskData.length > 0,
        pieSeries = {
            type: "pie" as const,
            top: 0,
            left: 0,
            right: 0,
            bottom: 0,
            center: ["50%", "50%"] as [string, string],
            padAngle: hasData ? 2 : 0,
            label: { show: false },
            labelLine: { show: false },
            emphasis: {
                focus: "none" as const,
                scale: false,
                itemStyle: { shadowBlur: 8, shadowOffsetY: 1, shadowColor: "rgba(0,0,0,0.12)" },
            },
            blur: { itemStyle: { opacity: 1 } },
        };
    return {
        backgroundColor: "transparent",
        animation: true,
        animationEasing: "cubicOut",
        animationDurationUpdate: 0,
        legend: { show: false },
        tooltip: {
            trigger: "item",
            confine: true,
            textStyle: { fontSize: 12 },
            formatter: ({ name, value, percent, seriesName }: any) => {
                const statusLabel = String(name).split(" · ").slice(1).join(" · ");
                return `${seriesName}\n${statusLabel}:<br><b>${$U.number.humanized(value)} (${percent}%)</b>`;
            },
        },
        series: [
            { ...pieSeries, name: $L.l641, radius: [0, "42%"], data: runData },
            { ...pieSeries, name: $L.l640, radius: ["78%", "92%"], data: taskData },
        ],
    };
};

interface JobChart {
    runs: VPTypeJobs.JobFull["runs"];
    tick: number;
}

export const JobChart: m.ClosureComponent<JobChart> = () => {
    let chart: ECharts,
        lastTick = -1;
    const syncChart = (runs: VPTypeJobs.JobFull["runs"]) =>
        chart?.setOption(buildOption(runs), { notMerge: true, lazyUpdate: true });
    return {
        onupdate: ({ attrs: { runs, tick: nextTick } }) => {
            if (nextTick === lastTick) return;
            lastTick = nextTick;
            syncChart(runs);
        },
        view: ({ attrs: { runs } }) =>
            m(ChartBoard, {
                option: buildOption(runs) as any,
                onMount: (mountedChart) => (chart = mountedChart),
            }),
    };
};
