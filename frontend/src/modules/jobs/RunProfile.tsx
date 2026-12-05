import m from "mithril";
import { utc } from "@modules/jobs/serverTime";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { UserProfile } from "@modules/users/UserProfile";
import { FloatingPopper } from "@elements/FloatingPopper";

interface RunProfile {
    run: VPTypeJobs.JobLight["runs"][0];
    className?: string;
}

export const RunProfile: m.Component<RunProfile> = {
    view: ({ attrs: { run, className } }) =>
        m(FloatingPopper, {
            options: { trigger: "hover", arrow: true },
            anchor: (
                <span data-run-status style={`--color: var(${$A.safe.color("flag", run.status)});`}>
                    <i class={$A.safe.icon("jobs", run.status)} />
                </span>
            ),
            content: (
                <div class={`vp:max-w-68 ${className}`.trim()}>
                    <table data-list-stats class="vp:table vp:table-sm">
                        <tbody>
                            {" "}
                            {/** Name &  Note */}
                            <tr>
                                <th colspan="2">
                                    {run.name}
                                    {run.note && <span class="vp:block vp:font-normal vp:opacity-60">{run.note}</span>}
                                </th>
                            </tr>
                            {/** Status */}
                            <tr>
                                <td>{$L.l040}</td>
                                <td>
                                    <small
                                        class="vp:sh-status-badge"
                                        style={`--color: var(${$A.safe.color("flag", run.status)});`}
                                    >
                                        {$A.safe.label("status", run.status)}
                                    </small>
                                </td>
                            </tr>
                            {/** Run ID */}
                            <tr>
                                <td>{$L.l636}</td>
                                <th>{run.id}</th>
                            </tr>
                            {/** Launch type */}
                            <tr>
                                <td>{$L.l628}</td>
                                <td>{run.launch == "auto" ? $L.l209 : $L.l635}</td>
                            </tr>
                            {/** Started time (if any) */}
                            {run.started && (
                                <tr>
                                    <td>{$L.l647}</td>
                                    <td>{$U.date.local(utc(run.started))}</td>
                                </tr>
                            )}
                            {/** Finished time (if any) */}
                            {run.finished && (
                                <tr>
                                    <td>{$L.l634}</td>
                                    <td>{$U.date.local(utc(run.finished))}</td>
                                </tr>
                            )}
                            {/** Duration */}
                            {run.duration && (
                                <tr>
                                    <td>{$L.l637}</td>
                                    <td>{run.duration && $U.date.duration(run.duration, true)}</td>
                                </tr>
                            )}
                            {/** Tasks */}
                            {!!run.tasks?.length && (
                                <tr>
                                    <td>{$L.l640}</td>
                                    <th>{run.tasks?.length}</th>
                                </tr>
                            )}
                            {/** Owner */}
                            {run.owner && (
                                <tr>
                                    <td>{$L.l088}</td>
                                    <td>{m(UserProfile, { entity: run.owner, profile: { mini: true } })}</td>
                                </tr>
                            )}
                        </tbody>
                    </table>
                </div>
            ),
        }),
};
