import m from "mithril";
import { utc } from "@modules/jobs/serverTime";
import { ScheduleStatus } from "@elements/ScheduleStatus";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { JobChart } from "@modules/jobs/JobChart";
import { RunProfile } from "@modules/jobs/RunProfile";
import { EntityProfile } from "@elements/EntityProfile";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { UserProfile } from "@modules/users/UserProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { CopyText } from "@elements/CopyText";
import { RunProgressBar, TasksProgress } from "@modules/jobs/TasksProgress";
import { RunTablesView } from "@modules/jobs/RunTablesView";

interface JobDetails {
    entity: VPTypeJobs.JobLight;
    state: VPTypeApp.ArchetypeState<VPTypeJobs.JobFull>;
    dialog: VPTypeApp.DialogAttributes;
}

export const JobDetails: m.ClosureComponent<JobDetails> = ({ attrs }) => {
    let alive = true,
        timeout: ReturnType<typeof setTimeout>,
        chartTick = 0;
    /** Failed tasks whose technical details are expanded (kept across background reloads). */
    const openDetails = new Set<string>();
    const formatLogs = (task: VPTypeJobs.TaskCommon) =>
        (task.logs ?? [])
            .map((log) => `[${$U.date.local(utc(log.time))}]${log.event ? " " + log.event : ""}\n${log.message}`)
            .join("\n\n");
    const { state, dialog } = attrs,
        stop = () => {
            alive = false;
            clearTimeout(timeout);
            state.xhr?.abort();
        },
        reloadAfterAWhile = () => {
            if (!alive || !$V.dialogs.list.has(dialog._screen?.id as string)) return;
            clearTimeout(timeout);
            timeout = setTimeout(() => {
                if (!alive) return;
                load(true);
            }, $V.sizes.pool.normal);
        },
        load = (silent?: boolean) => {
            if (!alive || !$V.dialogs.list.has(dialog._screen?.id as string)) return;
            const runsExpanded = state.data?.runs.filter((run) => run._expanded).map(({ id }) => id);
            state
                .get(silent ? { delegate: false, options: { background: true } } : undefined)
                .then((job) => {
                    if (!alive || !$V.dialogs.list.has(dialog._screen?.id as string)) return;
                    runsExpanded
                        ? job.runs.forEach((run) => runsExpanded.includes(run.id) && (run._expanded = true))
                        : job.runs[0] && (job.runs[0]._expanded = true);
                    chartTick++;
                    $U.dom.redraw();
                })
                .finally(() => {
                    if (!alive || !$V.dialogs.list.has(dialog._screen?.id as string)) return;
                    reloadAfterAWhile();
                });
        };
    state.touched ? reloadAfterAWhile() : load();
    return {
        onbeforeremove: stop,
        onremove: stop,
        view: () => {
            const job = state.data,
                isBusy = dialog._status?.busy;
            if (!state.touched) return m(SkeletonRecord);
            if (!job) return m(NoData, { state });
            const { source, owner, runs, created } = job;
            return (
                <fieldset disabled={isBusy} class="JobDetails vp:sh-record-grid">
                    <div class="vp:flex vp:justify-between vp:gap-4">
                        <table class="vp:sh-stats-table">
                            <tbody>
                                {/** Source */}
                                <tr>
                                    <th>{$L.l268}</th>
                                    <td>{m(EntityProfile, { source })}</td>
                                </tr>
                                {/** Owner */}
                                <tr>
                                    <th>{$L.l088}</th>
                                    <td>{m(UserProfile, { entity: owner })}</td>
                                </tr>
                                {/** Created */}
                                <tr>
                                    <th>{$L.l089}</th>
                                    <td>{$U.date.local(utc(created))}</td>
                                </tr>
                                {/** Schedule */}
                                <tr>
                                    <th>{$L.l333}</th>
                                    <td>
                                        {m(ScheduleStatus, {
                                            item: job,
                                            // Pause / Resume saves the schedules through the job's own update
                                            save: $U.auth.can($A.permissions.jobUpdate, $A.scopes.jobs, job)
                                                ? (schedules) =>
                                                      $U.http.query({
                                                          method: "PUT",
                                                          url: $V.api.endpoints.jobs.document,
                                                          params: { id: job.id },
                                                          body: { schedules },
                                                          background: true,
                                                      } as any)
                                                : undefined,
                                        })}
                                    </td>
                                </tr>
                            </tbody>
                        </table>
                        {/** Chart */}
                        <div data-job-chart>
                            <div data-job-chart-body>{m(JobChart, { runs, tick: chartTick })}</div>
                            <div data-job-chart-labels>
                                <span>
                                    <i class={$A.icons.ui.circleRing} /> {$L.l640}
                                </span>
                                <span>
                                    <i class={$A.icons.ui.circleFilled} /> {$L.l641}
                                </span>
                            </div>
                        </div>
                    </div>
                    <div class="vp:sh-stats-sticky vp:[&_b]:sh-status-badge">
                        {/** Total Runs */}
                        <span>
                            <b style="--color: var(--color-ash);">{runs.length || 0}</b>
                            {$L.l641}
                        </span>
                        {/** Total Completed */}
                        <span>
                            <b style={`--color: var(${$A.colors.flag.completed});`}>
                                {runs.filter(({ status }) => status == "completed" || status == "succeeded").length ||
                                    0}
                            </b>
                            {$L.l634}
                        </span>
                        {/** Total Started(Running) */}
                        <span>
                            <b style={`--color: var(${$A.colors.flag.started});`}>
                                {runs.filter(({ status }) => status == "started" || status == "running").length || 0}
                            </b>
                            {$L.l630}
                        </span>
                        {/** Total Queued */}
                        <span>
                            <b style={`--color: var(${$A.colors.flag.queued});`}>
                                {runs.filter(({ status }) => status == "queued").length || 0}
                            </b>
                            {$L.l631}
                        </span>
                        {/** Total Failed */}
                        <span>
                            <b style={`--color: var(${$A.colors.flag.failed});`}>
                                {runs.filter(({ status }) => status == "failed").length || 0}
                            </b>
                            {$L.l633}
                        </span>
                        {/** Total Stopped */}
                        <span>
                            <b style={`--color: var(${$A.colors.flag.stopped});`}>
                                {runs.filter(({ status }) => status == "stopped").length || 0}
                            </b>
                            {$L.l632}
                        </span>
                        {/** Run now */}
                        {$U.auth.can($A.permissions.jobRun, $A.scopes.jobs, job) && (
                            <button
                                class="vp:btn vp:ml-auto vp:border-primary/50 vp:btn-soft vp:btn-primary vp:btn-sm"
                                onclick={() =>
                                    $U.http
                                        .query({
                                            body: { schedule: null },
                                            method: "POST",
                                            url: $V.api.endpoints.jobs.run,
                                            params: {
                                                id: job.id,
                                            },
                                            status: dialog._status,
                                        })
                                        .then(() => {
                                            $U.toast.open({
                                                type: "success",
                                                message: job.name + " : " + $L.l106,
                                            });
                                            state?.get();
                                            document.body.click();
                                        })
                                }
                            >
                                <i class={`${isBusy ? $A.icons.ui.spinnerRing : $A.icons.ui.play} vp:text-sm`} />
                                {$L.l642}
                            </button>
                        )}
                    </div>
                    <ul class="vp:sh-list-data">
                        {runs.map((run) => (
                            <li>
                                <div data-list-header>
                                    {m(RunProfile, { run })}
                                    <span class="vp:mr-auto vp:sh-row-info">
                                        <b>{run.name}</b>
                                        <small>{run.note}</small>
                                    </span>
                                    {m(TasksProgress, { run })}
                                    {/* Paly/Pause & Expand/Collapse */}
                                    <div class="vp:join">
                                        {
                                            /** Start/Pause (temporarily disabled) */
                                            false &&
                                                (run.status == "running" || run.status == "started"
                                                    ? /** Pause */
                                                      m(FloatingPopper, {
                                                          options: { mode: "tooltip", placement: "left" },
                                                          anchor: (
                                                              <button class="vp:btn vp:join-item vp:btn-square vp:btn-sm">
                                                                  <i class={$A.icons.ui.pauseCircle} />
                                                              </button>
                                                          ),
                                                          content: $L.l639,
                                                      })
                                                    : /** Start */
                                                      m(FloatingPopper, {
                                                          options: { mode: "tooltip", placement: "left" },
                                                          anchor: (
                                                              <button class="vp:btn vp:join-item vp:btn-square vp:btn-sm">
                                                                  <i class={$A.icons.ui.playCircle} />
                                                              </button>
                                                          ),
                                                          content: $L.l483,
                                                      }))
                                        }
                                        {/** Expand / Collapse */}
                                        {m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: (
                                                <button
                                                    class="vp:btn vp:join-item vp:btn-square vp:btn-sm"
                                                    onclick={() => (run._expanded = !run._expanded)}
                                                >
                                                    <i
                                                        class={
                                                            run._expanded
                                                                ? $A.icons.ui.chevronUp
                                                                : $A.icons.ui.chevronDown
                                                        }
                                                    />
                                                </button>
                                            ),
                                            content: run._expanded ? $L.l489 : $L.l488,
                                        })}
                                    </div>
                                </div>
                                {run._expanded && (
                                    <div data-list-details>
                                        {m(RunProgressBar, { run })}
                                        {run.tasks?.some((t) => t.target) ? (
                                            <div>
                                                {/* Run summary line */}
                                                <div data-run-meta>
                                                    <b class="vp:uppercase">{run.launch == "auto" ? $L.l209 : $L.l635}</b>
                                                    {run.started && (
                                                        <span>
                                                            {$L.l647}: {$U.date.local(utc(run.started))}
                                                        </span>
                                                    )}
                                                    {run.duration ? (
                                                        <span>
                                                            {$L.l637}: {$U.date.duration(run.duration, true)}
                                                        </span>
                                                    ) : null}
                                                    <small
                                                        class="vp:sh-status-badge"
                                                        style={`--color: var(${$A.safe.color("flag", run.status)});`}
                                                    >
                                                        {$A.safe.label("status", run.status)}
                                                    </small>
                                                </div>
                                                {m(RunTablesView, { run })}
                                            </div>
                                        ) : (
                                        <div data-list-table>
                                            <table>
                                                <thead>
                                                    <tr>
                                                        <td>
                                                            {$L.l250} / {$L.l640}
                                                            <span
                                                                class="vp:ml-2 vp:sh-status-badge"
                                                                style="--color: var(--color-base-content);"
                                                            >
                                                                {run.tasks?.length || 0}
                                                            </span>
                                                        </td>
                                                        <td>{$L.l647}</td>
                                                        <td>{$L.l634}</td>
                                                        <td>{$L.l637}</td>
                                                        <td>{$L.l040}</td>
                                                    </tr>
                                                </thead>
                                                <tbody>
                                                    <tr class="vp:bg-info/3 vp:text-info">
                                                        <td>
                                                            <b class="vp:uppercase">
                                                                {run.launch == "auto" ? $L.l209 : $L.l635}
                                                            </b>{" "}
                                                            - {$L.l628}
                                                        </td>
                                                        <td>{run.started && $U.date.local(utc(run.started))}</td>
                                                        <td>{run.finished && $U.date.local(utc(run.finished))}</td>
                                                        <td>{run.duration && $U.date.duration(run.duration, true)}</td>
                                                        <td>
                                                            <small
                                                                class="vp:sh-status-badge"
                                                                style={`--color: var(${$A.safe.color("flag", run.status)});`}
                                                            >
                                                                {$A.safe.label("status", run.status)}
                                                            </small>
                                                        </td>
                                                    </tr>
                                                    {run.tasks?.map((task) => (
                                                        <tr>
                                                            <td>
                                                                <div class="vp:sh-row-info">
                                                                    <b>{task.name}</b>
                                                                    <small>{task.note}</small>
                                                                </div>
                                                                {task.status == "failed" && (
                                                                    <div>
                                                                        <button
                                                                            type="button"
                                                                            class="vp:btn vp:btn-ghost vp:btn-xs vp:px-1 vp:text-error"
                                                                            aria-expanded={openDetails.has(task.id)}
                                                                            onclick={() =>
                                                                                openDetails.has(task.id)
                                                                                    ? openDetails.delete(task.id)
                                                                                    : openDetails.add(task.id)
                                                                            }
                                                                        >
                                                                            <i
                                                                                class={
                                                                                    openDetails.has(task.id)
                                                                                        ? $A.icons.ui.chevronUp
                                                                                        : $A.icons.ui.chevronDown
                                                                                }
                                                                            />
                                                                            {openDetails.has(task.id) ? $L.l749 : $L.l748}
                                                                        </button>
                                                                        {openDetails.has(task.id) && (
                                                                            <div data-task-details>
                                                                                <pre>{formatLogs(task) || $L.l750}</pre>
                                                                                {!!task.logs?.length &&
                                                                                    m(CopyText, { value: formatLogs(task) })}
                                                                            </div>
                                                                        )}
                                                                    </div>
                                                                )}
                                                            </td>
                                                            <td>{task.started && $U.date.local(utc(task.started))}</td>
                                                            <td>{task.finished && $U.date.local(utc(task.finished))}</td>
                                                            <td>
                                                                {task.duration && $U.date.duration(task.duration, true)}
                                                            </td>
                                                            <td>
                                                                <small
                                                                    class="vp:sh-status-badge"
                                                                    style={`--color: var(${$A.safe.color("flag", task.status)});`}
                                                                >
                                                                    {$A.safe.label("status", task.status)}
                                                                </small>
                                                            </td>
                                                        </tr>
                                                    ))}
                                                </tbody>
                                            </table>
                                        </div>
                                        )}
                                    </div>
                                )}
                            </li>
                        ))}
                    </ul>
                </fieldset>
            );
        },
    };
};
