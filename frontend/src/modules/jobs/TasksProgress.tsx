import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface TasksProgress {
    run: VPTypeJobs.RunFull;
}

type TaskCounts = {
    total: number;
    succeeded: number;
    running: number;
    queued: number;
    stopped: number;
    failed: number;
};

const SEGMENTS: ReadonlyArray<{ key: keyof Omit<TaskCounts, "total">; color: string; label: string }> = [
    { key: "succeeded", color: $A.colors.flag.succeeded, label: $A.labels.status.succeeded },
    { key: "running", color: $A.colors.flag.running, label: $A.labels.status.running },
    { key: "queued", color: $A.colors.flag.queued, label: $A.labels.status.queued },
    { key: "stopped", color: $A.colors.flag.stopped, label: $A.labels.status.stopped },
    { key: "failed", color: $A.colors.flag.failed, label: $A.labels.status.failed },
];

export const jobStatusSegments = SEGMENTS;

export const countTasks = (tasks: VPTypeJobs.RunFull["tasks"]): TaskCounts => {
    const counts: TaskCounts = { total: tasks.length, succeeded: 0, running: 0, queued: 0, stopped: 0, failed: 0 };
    for (let i = 0, n = tasks.length; i < n; i++) {
        switch (tasks[i].status) {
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
    }
    return counts;
};

/** Share of steps that have finished (succeeded, failed or stopped), 0-100. */
export const percentFinished = (counts: TaskCounts) =>
    counts.total ? Math.floor(((counts.succeeded + counts.failed + counts.stopped) / counts.total) * 100) : 0;

/** Labelled, segmented progress bar for a run: "63% · 920 of 1,477 steps done" plus a per-status legend. */
export const RunProgressBar: m.Component<TasksProgress> = {
    view: ({ attrs: { run } }) => {
        const counts = countTasks(run.tasks ?? []),
            scale = counts.total ? 100 / counts.total : 0,
            fmt = (n: number) => n.toLocaleString();
        return (
            <div class="RunProgressBar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={percentFinished(counts)}>
                <div data-progress-head>
                    <b>
                        {$L.l746} {percentFinished(counts)}%
                    </b>
                    <span>{$L.l747.replace("%done%", fmt(counts.succeeded)).replace("%total%", fmt(counts.total))}</span>
                </div>
                <div data-progress-track>
                    {scale
                        ? SEGMENTS.map(
                              ({ key, color }) =>
                                  counts[key] > 0 && (
                                      <span style={`width: ${counts[key] * scale}%; background-color: var(${color});`} />
                                  ),
                          )
                        : null}
                </div>
                <div data-progress-legend>
                    {SEGMENTS.map(
                        ({ key, color, label }) =>
                            counts[key] > 0 && (
                                <span>
                                    <i style={`background-color: var(${color});`} />
                                    {label} <b>{fmt(counts[key])}</b>
                                </span>
                            ),
                    )}
                </div>
            </div>
        );
    },
};

export const TasksProgress: m.Component<TasksProgress> = {
    view: ({ attrs: { run } }) => {
        const tasks = countTasks(run.tasks ?? []),
            scale = tasks.total ? 100 / tasks.total : 0;
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: "left" },
            anchor: (
                <div class={`TasksProgress`}>
                    <small data-progress-percent>{percentFinished(tasks)}%</small>
                    <div>
                        {scale
                            ? SEGMENTS.map(({ key, color }) => {
                                  const count = tasks[key];
                                  return (
                                      count > 0 && (
                                          <span style={`width: ${count * scale}%; background-color: var(${color});`} />
                                      )
                                  );
                              })
                            : null}
                    </div>
                </div>
            ),
            content: (
                <div class="vp:max-w-64! vp:py-3!">
                    <small class="vp:px-2">{run.name}</small>
                    <table class="vp:table vp:table-xs">
                        <thead>
                            <tr>
                                <td>{$L.l640}</td>
                                <th>{tasks.total}</th>
                            </tr>
                        </thead>
                        <tbody>
                            {SEGMENTS.map(({ key, label, color }) => (
                                <tr style={`color: var(${color});`}>
                                    <td>{label}</td>
                                    <th>{tasks[key]}</th>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                </div>
            ),
        });
    },
};
